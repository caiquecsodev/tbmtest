using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Options;
using Orders.Infrastructure.Messaging;
using Orders.Infrastructure.Observability;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Orders.Worker.Processing;

/// <summary>
/// Consome OrderCreated da fila pedidos.criados, com confirmação manual (ack só depois de gravar).
///
/// Se o processamento falhar, a mensagem volta para a fila depois de alguns segundos (nack com
/// requeue) e o processamento idempotente retoma de onde parou. Mensagem ilegível é descartada:
/// tentar de novo não adiantaria. Retry com limite, DLQ e um status de falha não fazem parte do
/// escopo do desafio e estão listados como melhoria no README.
/// </summary>
public sealed class OrderCreatedConsumer(
    RabbitMqConnection connection,
    IServiceScopeFactory scopeFactory,
    IOptions<ProcessamentoOptions> options,
    ILogger<OrderCreatedConsumer> logger) : BackgroundService
{
    /// <summary>Espera antes de devolver à fila uma mensagem que falhou, para não girar em falso.</summary>
    private static readonly TimeSpan AtrasoReentrega = TimeSpan.FromSeconds(5);

    private IChannel? _channel;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var concorrencia = options.Value.Concorrencia;
        var conn = await connection.GetAsync(stoppingToken);

        _channel = await conn.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: false,
                publisherConfirmationTrackingEnabled: false,
                consumerDispatchConcurrency: concorrencia),
            stoppingToken);
        await RabbitMqTopology.DeclararAsync(_channel, stoppingToken);

        // Cada worker recebe no máximo "concorrencia" mensagens sem ack por vez.
        await _channel.BasicQosAsync(prefetchSize: 0, prefetchCount: concorrencia, global: false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += (_, delivery) => TratarAsync(delivery, stoppingToken);
        await _channel.BasicConsumeAsync(RabbitMqTopology.Queue, autoAck: false, consumer, stoppingToken);

        logger.LogInformation("Consumindo a fila {Queue} ({Concorrencia} pedidos em paralelo).",
            RabbitMqTopology.Queue, concorrencia);

        await Task.Delay(Timeout.Infinite, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    private async Task TratarAsync(BasicDeliverEventArgs delivery, CancellationToken stoppingToken)
    {
        var channel = _channel!;
        var evento = OrderCreatedEvent.TryParse(delivery.Body.Span);

        // Continua o trace que veio na mensagem: POST /orders → publish → process.
        using var activity = Telemetria.Fonte.StartActivity(
            $"{RabbitMqTopology.Queue} process",
            ActivityKind.Consumer,
            Telemetria.ContextoPai(LerTexto(delivery.BasicProperties, Telemetria.HeaderTraceParent)));
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.operation.type", "process");
        activity?.SetTag("messaging.destination.name", RabbitMqTopology.Queue);
        activity?.SetTag("messaging.message.id", delivery.BasicProperties.MessageId);
        activity?.SetTag("pedido.id", evento?.OrderId.ToString());

        if (evento is null)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Mensagem inválida");
            logger.LogError("Mensagem {MessageId} inválida; descartada.", delivery.BasicProperties.MessageId);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, stoppingToken);
            return;
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var processor = scope.ServiceProvider.GetRequiredService<OrderProcessor>();

            var resultado = await processor.ProcessarAsync(evento, stoppingToken);
            activity?.SetTag("pedido.resultado", resultado.ToString());
            if (resultado == ResultadoProcessamento.Duplicada)
            {
                logger.LogInformation("Mensagem {MessageId} já tratada (pedido {OrderId}); apenas confirmada.",
                    evento.EventId, evento.OrderId);
            }

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Worker desligando: sem ack, o RabbitMQ reentrega a mensagem quando ele voltar.
        }
        catch (Exception ex)
        {
            activity?.AddException(ex);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            logger.LogError(ex, "Falha ao processar o pedido {OrderId}; a mensagem volta para a fila em {Atraso} s.",
                evento.OrderId, AtrasoReentrega.TotalSeconds);

            try
            {
                await Task.Delay(AtrasoReentrega, stoppingToken);
                await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Desligando durante a espera: a mensagem segue sem ack e será reentregue.
            }
        }
    }

    /// <summary>Cabeçalho de texto: o RabbitMQ entrega strings AMQP como byte[].</summary>
    private static string? LerTexto(IReadOnlyBasicProperties properties, string nome) =>
        properties.Headers?.TryGetValue(nome, out var valor) == true
            ? valor switch
            {
                byte[] bytes => Encoding.UTF8.GetString(bytes),
                string texto => texto,
                _ => null,
            }
            : null;

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
        }
    }
}
