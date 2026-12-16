using System.Diagnostics;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orders.Infrastructure.Messaging;
using Orders.Infrastructure.Observability;
using Orders.Infrastructure.Persistence;
using RabbitMQ.Client;

namespace Orders.Worker.Outbox;

/// <summary>
/// Lê as mensagens ainda não publicadas do outbox, publica no RabbitMQ e marca como publicadas.
/// FOR UPDATE SKIP LOCKED permite rodar mais de um worker sem publicarem a mesma linha.
/// Se o processo cair entre publicar e marcar, a mensagem sai de novo; o consumidor é
/// idempotente, então a duplicata não tem efeito (entrega "pelo menos uma vez").
/// </summary>
public sealed class OutboxPublisherService(
    IServiceScopeFactory scopeFactory,
    RabbitMqPublisher publisher,
    TimeProvider clock,
    IOptions<ProcessamentoOptions> options,
    ILogger<OutboxPublisherService> logger) : BackgroundService
{
    private const int TamanhoLote = 50;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.IntervaloOutbox, clock);
        do
        {
            try
            {
                // Lote cheio indica que pode haver mais: continua sem esperar o timer.
                while (await PublicarLoteAsync(stoppingToken) == TamanhoLote)
                {
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Erro ao publicar o outbox; nova tentativa no próximo ciclo.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task<int> PublicarLoteAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var pendentes = await db.Outbox
            .FromSql($"""
                SELECT * FROM outbox
                WHERE publicado_em IS NULL
                ORDER BY criado_em
                LIMIT {TamanhoLote}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        var publicadas = 0;
        foreach (var mensagem in pendentes)
        {
            // Span filho do POST /orders que criou o pedido (traceparent gravado no outbox).
            using var activity = Telemetria.Fonte.StartActivity(
                $"{RabbitMqTopology.Exchange} publish",
                ActivityKind.Producer,
                Telemetria.ContextoPai(mensagem.TraceParent));
            activity?.SetTag("messaging.system", "rabbitmq");
            activity?.SetTag("messaging.operation.type", "publish");
            activity?.SetTag("messaging.destination.name", RabbitMqTopology.Exchange);
            activity?.SetTag("messaging.message.id", mensagem.Id.ToString());
            activity?.SetTag("pedido.id", mensagem.CorrelationId.ToString());

            try
            {
                await publisher.PublishAsync(
                    RabbitMqTopology.Exchange,
                    RabbitMqTopology.RoutingKey,
                    CriarPropriedades(mensagem, activity?.Id ?? mensagem.TraceParent),
                    Encoding.UTF8.GetBytes(mensagem.Payload),
                    cancellationToken);

                mensagem.MarcarPublicada(clock.GetUtcNow());
                publicadas++;
                logger.LogInformation(
                    "Mensagem {EventType} {MessageId} publicada. CorrelationId={CorrelationId}",
                    mensagem.EventType, mensagem.Id, mensagem.CorrelationId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Provavelmente o RabbitMQ está fora do ar: guarda o erro e para o lote.
                activity?.AddException(ex);
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                mensagem.RegistrarFalha(ex.Message);
                logger.LogWarning(ex, "Falha ao publicar a mensagem {MessageId}; fica no outbox.", mensagem.Id);
                break;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return publicadas == pendentes.Count ? publicadas : 0;
    }

    private static BasicProperties CriarPropriedades(OutboxMessage mensagem, string? traceParent) => new()
    {
        MessageId = mensagem.Id.ToString(),
        Type = mensagem.EventType,
        CorrelationId = mensagem.CorrelationId.ToString(),
        ContentType = "application/json",
        ContentEncoding = "utf-8",
        DeliveryMode = DeliveryModes.Persistent,
        Timestamp = new AmqpTimestamp(mensagem.CriadoEm.ToUnixTimeSeconds()),
        Headers = new Dictionary<string, object?>
        {
            [RabbitMqTopology.HeaderTentativa] = 1,
            [Telemetria.HeaderTraceParent] = traceParent,
        },
    };
}
