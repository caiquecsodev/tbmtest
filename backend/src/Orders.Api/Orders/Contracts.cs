using Orders.Domain;

namespace Orders.Api.Orders;

/// <summary>Corpo do POST /orders. Campos anuláveis para a validação dizer o que faltou.</summary>
public sealed record CreateOrderRequest(string? Cliente, string? Produto, decimal? Valor);

public sealed record OrderResponse(
    Guid Id,
    string Cliente,
    string Produto,
    decimal Valor,
    OrderStatus Status,
    DateTimeOffset DataCriacao)
{
    public static OrderResponse From(Order order) =>
        new(order.Id, order.Cliente, order.Produto, order.Valor, order.Status, order.DataCriacao);
}

public sealed record StatusHistoryResponse(OrderStatus Status, DateTimeOffset DataHora);

