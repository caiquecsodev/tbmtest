namespace Orders.Domain;

/// <summary>
/// Status possíveis de um pedido. Sequência obrigatória:
/// Pendente → Processando → Finalizado. Falhou ocorre a partir de Pendente ou Processando,
/// quando as tentativas de processamento se esgotam (a falha pode vir antes de o pedido
/// chegar a Processando, por exemplo com o banco fora do ar).
/// </summary>
public enum OrderStatus
{
    Pendente,
    Processando,
    Finalizado,
    Falhou,
}
