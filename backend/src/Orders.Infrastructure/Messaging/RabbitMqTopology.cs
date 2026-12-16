using RabbitMQ.Client;

namespace Orders.Infrastructure.Messaging;

/// <summary>
/// Exchanges e filas do sistema. Declarar é idempotente: quem publica e quem consome
/// chamam <see cref="DeclararAsync"/> ao abrir o canal, sem depender da ordem de subida.
///
///   pedidos (direct) ──OrderCreated──► pedidos.criados ──► worker
///                                          │ falhou e ainda há tentativas
///                                          ▼
///   pedidos.retry ──► pedidos.criados.retry (espera 5 s) ──► volta para "pedidos"
///                                          │ tentativas esgotadas ou mensagem inválida
///                                          ▼
///   pedidos.dlx ──► pedidos.criados.dlq (fila de erros, para análise manual)
/// </summary>
public static class RabbitMqTopology
{
    public const string Exchange = "pedidos";
    public const string RetryExchange = "pedidos.retry";
    public const string DeadLetterExchange = "pedidos.dlx";

    public const string Queue = "pedidos.criados";
    public const string RetryQueue = "pedidos.criados.retry";
    public const string DeadLetterQueue = "pedidos.criados.dlq";

    public const string RoutingKey = OrderCreatedEvent.Type;

    /// <summary>Número da tentativa de processamento (1 na primeira entrega).</summary>
    public const string HeaderTentativa = "x-tentativa";

    /// <summary>Mensagem do último erro, para quem olhar a fila de retry ou a DLQ.</summary>
    public const string HeaderErro = "x-erro";

    /// <summary>
    /// Espera entre tentativas. Fica fixa na fila (x-message-ttl); mudar este valor exige
    /// apagar a fila pedidos.criados.retry, porque o RabbitMQ não altera argumentos de filas existentes.
    /// </summary>
    public static readonly TimeSpan AtrasoRetentativa = TimeSpan.FromSeconds(5);

    public static async Task DeclararAsync(IChannel channel, CancellationToken cancellationToken = default)
    {
        await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Direct, durable: true, cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(RetryExchange, ExchangeType.Direct, durable: true, cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(DeadLetterExchange, ExchangeType.Direct, durable: true, cancellationToken: cancellationToken);

        // Fila principal. Mensagem rejeitada (nack sem requeue) cai na DLQ.
        await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = DeadLetterExchange,
                ["x-dead-letter-routing-key"] = RoutingKey,
            },
            cancellationToken: cancellationToken);
        await channel.QueueBindAsync(Queue, Exchange, RoutingKey, cancellationToken: cancellationToken);

        // Fila de espera: ninguém consome; a mensagem expira e volta para a exchange principal.
        await channel.QueueDeclareAsync(RetryQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-message-ttl"] = (int)AtrasoRetentativa.TotalMilliseconds,
                ["x-dead-letter-exchange"] = Exchange,
                ["x-dead-letter-routing-key"] = RoutingKey,
            },
            cancellationToken: cancellationToken);
        await channel.QueueBindAsync(RetryQueue, RetryExchange, RoutingKey, cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(DeadLetterQueue, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: cancellationToken);
        await channel.QueueBindAsync(DeadLetterQueue, DeadLetterExchange, RoutingKey, cancellationToken: cancellationToken);
    }
}
