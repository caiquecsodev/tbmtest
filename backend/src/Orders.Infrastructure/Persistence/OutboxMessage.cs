using Orders.Infrastructure.Messaging;

namespace Orders.Infrastructure.Persistence;

/// <summary>
/// Mensagem à espera de ser publicada no RabbitMQ. É gravada na mesma transação do pedido,
/// então nunca existe pedido sem mensagem (nem mensagem sem pedido). O worker lê as
/// pendentes, publica e preenche <see cref="PublicadoEm"/>.
/// </summary>
public sealed class OutboxMessage
{
    private OutboxMessage() { } // usado pelo EF Core

    public Guid Id { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public Guid CorrelationId { get; private set; }
    public string Payload { get; private set; } = string.Empty;
    public DateTimeOffset CriadoEm { get; private set; }
    public DateTimeOffset? PublicadoEm { get; private set; }
    public int Tentativas { get; private set; }
    public string? UltimoErro { get; private set; }

    /// <summary>
    /// Contexto de tracing (W3C traceparent) do request que criou o pedido. O worker o usa
    /// para que publicar e processar apareçam no mesmo trace do POST /orders.
    /// </summary>
    public string? TraceParent { get; private set; }

    public static OutboxMessage De(OrderCreatedEvent evento, string? traceParent = null) => new()
    {
        TraceParent = traceParent,
        Id = evento.EventId,
        EventType = evento.EventType,
        CorrelationId = evento.CorrelationId,
        Payload = evento.ToJson(),
        CriadoEm = evento.OccurredAt,
    };

    public void MarcarPublicada(DateTimeOffset agora)
    {
        PublicadoEm = agora;
        UltimoErro = null;
    }

    public void RegistrarFalha(string erro)
    {
        Tentativas++;
        UltimoErro = erro.Length > 2000 ? erro[..2000] : erro;
    }
}
