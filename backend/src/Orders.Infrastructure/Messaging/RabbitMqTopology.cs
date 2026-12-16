using RabbitMQ.Client;

namespace Orders.Infrastructure.Messaging;

/// <summary>
/// Exchange e fila do sistema. Declarar é idempotente: quem publica e quem consome
/// chamam <see cref="DeclararAsync"/> ao abrir o canal, sem depender da ordem de subida.
///
///   pedidos (direct) ──OrderCreated──► pedidos.criados ──► worker
/// </summary>
public static class RabbitMqTopology
{
    public const string Exchange = "pedidos";
    public const string Queue = "pedidos.criados";
    public const string RoutingKey = OrderCreatedEvent.Type;

    public static async Task DeclararAsync(IChannel channel, CancellationToken cancellationToken = default)
    {
        await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Direct, durable: true, cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: cancellationToken);
        await channel.QueueBindAsync(Queue, Exchange, RoutingKey, cancellationToken: cancellationToken);
    }
}
