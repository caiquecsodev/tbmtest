namespace Orders.Domain;

/// <summary>Status possíveis de um pedido. Sequência obrigatória: Pendente → Processando → Finalizado.</summary>
public enum OrderStatus
{
    Pendente,
    Processando,
    Finalizado,
}
