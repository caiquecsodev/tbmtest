namespace Orders.Infrastructure.Persistence;

/// <summary>
/// Mensagem que o worker já tratou até o fim (pedido Finalizado ou Falhou).
/// A chave é o id da mensagem: se ela chegar de novo, o worker a reconhece e só confirma.
/// </summary>
public sealed class ProcessedMessage
{
    private ProcessedMessage() { } // usado pelo EF Core

    public ProcessedMessage(Guid id, string eventType, Guid correlationId, DateTimeOffset processadoEm)
    {
        Id = id;
        EventType = eventType;
        CorrelationId = correlationId;
        ProcessadoEm = processadoEm;
    }

    public Guid Id { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public Guid CorrelationId { get; private set; }
    public DateTimeOffset ProcessadoEm { get; private set; }
}
