using System.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Orders.Api.RealTime;
using Orders.Domain;
using Orders.Infrastructure.Messaging;
using Orders.Infrastructure.Persistence;

namespace Orders.Api.Orders;

public static class OrderEndpoints
{
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/orders");

        // As rotas com {id} exigem um GUID, para não colidir com /orders/stream.
        group.MapPost("", CriarAsync);
        group.MapGet("", ListarAsync);
        group.MapGet("/stream", Stream);
        group.MapGet("/{id:guid}", ObterAsync);
        group.MapGet("/{id:guid}/history", HistoricoAsync);

        return endpoints;
    }

    private static async Task<Results<Created<OrderResponse>, ValidationProblem>> CriarAsync(
        CreateOrderRequest request,
        OrdersDbContext db,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var erros = Order.Validar(request.Cliente, request.Produto, request.Valor);
        if (erros.Count > 0)
        {
            return TypedResults.ValidationProblem(erros, title: "Dados do pedido inválidos.");
        }

        var order = Order.Criar(request.Cliente!, request.Produto!, request.Valor!.Value, clock.GetUtcNow());

        // Outbox: o pedido, a primeira entrada do histórico (Pendente) e a mensagem OrderCreated
        // são salvos na mesma transação. O worker publica a mensagem no RabbitMQ depois;
        // se a fila estiver fora do ar, o pedido é criado do mesmo jeito e nada se perde.
        db.Orders.Add(order);
        db.Outbox.Add(OutboxMessage.De(OrderCreatedEvent.De(order), Activity.Current?.Id));
        await db.SaveChangesAsync(cancellationToken);

        return TypedResults.Created($"/orders/{order.Id}", OrderResponse.From(order));
    }

    private static async Task<Ok<List<OrderResponse>>> ListarAsync(
        OrdersDbContext db,
        CancellationToken cancellationToken)
    {
        var orders = await db.Orders
            .AsNoTracking()
            .OrderByDescending(o => o.DataCriacao)
            .Select(o => new OrderResponse(o.Id, o.Cliente, o.Produto, o.Valor, o.Status, o.DataCriacao))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(orders);
    }

    private static async Task<Results<Ok<OrderResponse>, ProblemHttpResult>> ObterAsync(
        Guid id,
        OrdersDbContext db,
        CancellationToken cancellationToken)
    {
        var order = await db.Orders
            .AsNoTracking()
            .Where(o => o.Id == id)
            .Select(o => new OrderResponse(o.Id, o.Cliente, o.Produto, o.Valor, o.Status, o.DataCriacao))
            .FirstOrDefaultAsync(cancellationToken);

        return order is null ? NaoEncontrado(id) : TypedResults.Ok(order);
    }

    private static async Task<Results<Ok<List<StatusHistoryResponse>>, ProblemHttpResult>> HistoricoAsync(
        Guid id,
        OrdersDbContext db,
        CancellationToken cancellationToken)
    {
        if (!await db.Orders.AnyAsync(o => o.Id == id, cancellationToken))
        {
            return NaoEncontrado(id);
        }

        var historico = await db.StatusHistory
            .AsNoTracking()
            .Where(h => h.PedidoId == id)
            .OrderBy(h => h.DataHora)
            .Select(h => new StatusHistoryResponse(h.Status, h.DataHora))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(historico);
    }

    /// <summary>
    /// Server-Sent Events: cada mudança de status de qualquer pedido vira um evento "status"
    /// com o pedido em JSON. SSE em vez de WebSocket porque o fluxo é só servidor → tela,
    /// funciona sobre HTTP comum e o navegador reconecta sozinho.
    /// </summary>
    private static ServerSentEventsResult<string> Stream(
        OrderStatusBroadcaster broadcaster,
        CancellationToken cancellationToken) =>
        TypedResults.ServerSentEvents(broadcaster.AssinarAsync(cancellationToken));

    private static ProblemHttpResult NaoEncontrado(Guid id) =>
        TypedResults.Problem(
            title: "Pedido não encontrado.",
            detail: $"Não existe pedido com id {id}.",
            statusCode: StatusCodes.Status404NotFound);
}
