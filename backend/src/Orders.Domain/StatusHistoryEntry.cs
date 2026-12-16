namespace Orders.Domain;

/// <summary>Uma mudança de status de um pedido, com o horário em que aconteceu (UTC).</summary>
public sealed class StatusHistoryEntry
{
    private StatusHistoryEntry() { } // usado pelo EF Core

    internal StatusHistoryEntry(Guid pedidoId, OrderStatus status, DateTimeOffset dataHora)
    {
        Id = Guid.CreateVersion7(dataHora);
        PedidoId = pedidoId;
        Status = status;
        DataHora = dataHora;
    }

    public Guid Id { get; private set; }
    public Guid PedidoId { get; private set; }
    public OrderStatus Status { get; private set; }
    public DateTimeOffset DataHora { get; private set; }
}
