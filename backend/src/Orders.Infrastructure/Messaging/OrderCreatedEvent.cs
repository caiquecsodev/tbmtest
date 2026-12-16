using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Orders.Domain;

namespace Orders.Infrastructure.Messaging;

/// <summary>
/// Mensagem publicada quando um pedido é criado: EventType = "OrderCreated" e CorrelationId = OrderId
/// (os nomes pedidos no desafio). Também vão nas propriedades AMQP (type e correlation_id); no corpo,
/// ficam visíveis no painel do RabbitMQ. O JSON usa os nomes das propriedades como estão (PascalCase).
/// </summary>
public sealed record OrderCreatedEvent(
    Guid EventId,
    string EventType,
    Guid CorrelationId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    string Cliente,
    string Produto,
    decimal Valor)
{
    public const string Type = "OrderCreated";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    /// <summary>CorrelationId = id do pedido: liga tudo que pertence ao mesmo pedido.</summary>
    public static OrderCreatedEvent De(Order order) => new(
        EventId: Guid.CreateVersion7(order.DataCriacao),
        EventType: Type,
        CorrelationId: order.Id,
        OccurredAt: order.DataCriacao,
        OrderId: order.Id,
        Cliente: order.Cliente,
        Produto: order.Produto,
        Valor: order.Valor);

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Lê o corpo de uma mensagem. Retorna null se não for um OrderCreated válido.</summary>
    public static OrderCreatedEvent? TryParse(ReadOnlySpan<byte> body)
    {
        try
        {
            var evento = JsonSerializer.Deserialize<OrderCreatedEvent>(body, JsonOptions);
            return evento is { EventType: Type } && evento.EventId != Guid.Empty && evento.OrderId != Guid.Empty
                ? evento
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
