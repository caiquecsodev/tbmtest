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
/// Falhas: a mensagem vai para a fila de retry com o número da tentativa no cabeçalho, espera
/// 5 s e volta. Depois de <see cref="ProcessamentoOptions.MaxRetentativas"/> novas tentativas,
/// o pedido vai para Falhou e a mensagem segue para a DLQ com o último erro.
/// Mensagem ilegível vai direto para a DLQ: tentar de novo não adiantaria.
/// </summary>
public sealed class OrderCreatedConsumer(
    RabbitMqConnection connection,
    RabbitMqPublisher publisher,
    IServiceScopeFactory scopeFactory,
    IOptions<ProcessamentoOptions> options,
    ILogger<OrderCreatedConsumer> logger) : BackgroundService
{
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
        var tentativa = LerTentativa(delivery.BasicProperties);
        var evento = OrderCreatedEvent.TryParse(delivery.Body.Span);

        // Continua o trace que veio na mensagem: POST /orders → publish → process (e retries).
        using var activity = Telemetria.Fonte.StartActivity(
            $"{RabbitMqTopology.Queue} process",
            ActivityKind.Consumer,
            Telemetria.ContextoPai(LerTexto(delivery.BasicProperties, Telemetria.HeaderTraceParent)));
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.operation.type", "process");
        activity?.SetTag("messaging.destination.name", RabbitMqTopology.Queue);
        activity?.SetTag("messaging.message.id", delivery.BasicProperties.MessageId);
        activity?.SetTag("pedido.id", evento?.PedidoId.ToString());
        activity?.SetTag("pedido.tentativa", tentativa);

        if (evento is null)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Mensagem inválida");
            logger.LogError("Mensagem {MessageId} inválida; enviada para a DLQ.", delivery.BasicProperties.MessageId);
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
                logger.LogInformation("Mensagem {MessageId} já tratada (pedido {PedidoId}); apenas confirmada.",
                    evento.EventId, evento.PedidoId);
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
            await TratarFalhaAsync(channel, delivery, evento, tentativa, ex, stoppingToken);
        }
    }

    private async Task TratarFalhaAsync(
        IChannel channel,
        BasicDeliverEventArgs delivery,
        OrderCreatedEvent evento,
        int tentativa,
        Exception erro,
        CancellationToken stoppingToken)
    {
        var maxRetentativas = options.Value.MaxRetentativas;
        var body = delivery.Body.ToArray();

        try
        {
            if (tentativa <= maxRetentativas)
            {
                logger.LogWarning(erro,
                    "Tentativa {Tentativa} do pedido {PedidoId} falhou; nova tentativa em {Atraso} s ({Restantes} restantes).",
                    tentativa, evento.PedidoId, RabbitMqTopology.AtrasoRetentativa.TotalSeconds,
                    maxRetentativas - tentativa + 1);

                Activity.Current?.AddEvent(new ActivityEvent("nova tentativa agendada"));
                await publisher.PublishAsync(
                    RabbitMqTopology.RetryExchange, RabbitMqTopology.RoutingKey,
                    CopiarPropriedades(delivery.BasicProperties, tentativa + 1, erro.Message),
                    body, stoppingToken);
            }
            else
            {
                logger.LogError(erro,
                    "Pedido {PedidoId} falhou {Tentativas} vezes; marcado como Falhou e mensagem enviada para a DLQ.",
                    evento.PedidoId, tentativa);

                Activity.Current?.AddEvent(new ActivityEvent("tentativas esgotadas: Falhou e DLQ"));
                await MarcarFalhaAsync(evento, stoppingToken);

                await publisher.PublishAsync(
                    RabbitMqTopology.DeadLetterExchange, RabbitMqTopology.RoutingKey,
                    CopiarPropriedades(delivery.BasicProperties, tentativa, erro.Message),
                    body, stoppingToken);
            }

            // Só confirma depois que a cópia (retry ou DLQ) foi aceita pelo broker.
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Não deu para encaminhar: devolve à fila para tentar de novo em seguida.
            logger.LogError(ex, "Não foi possível encaminhar a mensagem {MessageId}; devolvida à fila.", evento.EventId);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, CancellationToken.None);
        }
    }

    private async Task MarcarFalhaAsync(OrderCreatedEvent evento, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var processor = scope.ServiceProvider.GetRequiredService<OrderProcessor>();
            await processor.MarcarFalhaAsync(evento, stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A mensagem vai para a DLQ mesmo assim; o erro fica no log para análise.
            logger.LogError(ex, "Não foi possível marcar o pedido {PedidoId} como Falhou.", evento.PedidoId);
        }
    }

    private static int LerTentativa(IReadOnlyBasicProperties properties) =>
        properties.Headers?.TryGetValue(RabbitMqTopology.HeaderTentativa, out var valor) == true && valor is not null
            ? Convert.ToInt32(valor)
            : 1;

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

    private static BasicProperties CopiarPropriedades(IReadOnlyBasicProperties original, int tentativa, string erro)
    {
        var copia = new BasicProperties(original)
        {
            DeliveryMode = DeliveryModes.Persistent,
            Headers = new Dictionary<string, object?>
            {
                // Mantém o traceparent original: as novas tentativas entram no mesmo trace.
                [Telemetria.HeaderTraceParent] = LerTexto(original, Telemetria.HeaderTraceParent),
                [RabbitMqTopology.HeaderTentativa] = tentativa,
                [RabbitMqTopology.HeaderErro] = Encoding.UTF8.GetBytes(erro.Length > 500 ? erro[..500] : erro),
            },
        };
        return copia;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
        }
    }
}
