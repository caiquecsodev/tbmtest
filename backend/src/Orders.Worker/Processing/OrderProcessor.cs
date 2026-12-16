using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Orders.Domain;
using Orders.Infrastructure.Messaging;
using Orders.Infrastructure.Persistence;

namespace Orders.Worker.Processing;

public enum ResultadoProcessamento
{
    /// <summary>O pedido foi processado agora e está Finalizado.</summary>
    Processado,

    /// <summary>Mensagem repetida: o pedido já tinha sido tratado (ou está sendo, por outra cópia).</summary>
    Duplicada,
}

/// <summary>
/// Processa um OrderCreated: Pendente → Processando → (espera) → Finalizado.
///
/// Idempotência, em duas camadas:
/// 1. A tabela mensagens_processadas guarda o id de cada mensagem tratada até o fim;
///    uma cópia que chega depois é só confirmada.
/// 2. O status do pedido diz em que ponto parou: se o worker cair no meio, a reentrega
///    encontra o pedido em Processando e continua dali, sem repetir a entrada no histórico.
/// Duas cópias simultâneas esbarram na concorrência otimista (xmin) e uma delas desiste.
/// </summary>
public sealed class OrderProcessor(
    OrdersDbContext db,
    TimeProvider clock,
    IOptions<ProcessamentoOptions> options,
    ILogger<OrderProcessor> logger)
{
    public async Task<ResultadoProcessamento> ProcessarAsync(OrderCreatedEvent evento, CancellationToken cancellationToken)
    {
        if (await db.ProcessedMessages.AnyAsync(m => m.Id == evento.EventId, cancellationToken))
        {
            return ResultadoProcessamento.Duplicada;
        }

        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == evento.PedidoId, cancellationToken)
            ?? throw new InvalidOperationException($"Pedido {evento.PedidoId} não encontrado.");

        try
        {
            if (order.Status is OrderStatus.Finalizado or OrderStatus.Falhou)
            {
                RegistrarMensagem(evento);
                await db.SaveChangesAsync(cancellationToken);
                return ResultadoProcessamento.Duplicada;
            }

            if (order.Status == OrderStatus.Pendente)
            {
                order.MudarStatus(OrderStatus.Processando, clock.GetUtcNow());
                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Pedido {PedidoId} em Processando.", order.Id);
            }

            SimularFalhaSeConfigurado(order);

            await Task.Delay(options.Value.TempoProcessamento, clock, cancellationToken);

            order.MudarStatus(OrderStatus.Finalizado, clock.GetUtcNow());
            RegistrarMensagem(evento);
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Pedido {PedidoId} Finalizado.", order.Id);
            return ResultadoProcessamento.Processado;
        }
        catch (Exception ex) when (EhConflitoDeConcorrencia(ex))
        {
            logger.LogInformation(
                "Pedido {PedidoId} alterado por outra cópia da mensagem {MessageId}; esta foi descartada.",
                evento.PedidoId, evento.EventId);
            return ResultadoProcessamento.Duplicada;
        }
    }

    /// <summary>
    /// Chamado quando as tentativas se esgotam: o pedido vai para Falhou, em vez de ficar
    /// preso em Processando para sempre.
    /// </summary>
    public async Task MarcarFalhaAsync(OrderCreatedEvent evento, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();

        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == evento.PedidoId, cancellationToken);
        if (order is null || !Order.TransicaoPermitida(order.Status, OrderStatus.Falhou))
        {
            return;
        }

        order.MudarStatus(OrderStatus.Falhou, clock.GetUtcNow());
        if (!await db.ProcessedMessages.AnyAsync(m => m.Id == evento.EventId, cancellationToken))
        {
            RegistrarMensagem(evento);
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogWarning("Pedido {PedidoId} marcado como Falhou.", order.Id);
    }

    private void RegistrarMensagem(OrderCreatedEvent evento) =>
        db.ProcessedMessages.Add(new ProcessedMessage(evento.EventId, evento.EventType, evento.CorrelationId, clock.GetUtcNow()));

    private void SimularFalhaSeConfigurado(Order order)
    {
        var produtoQueFalha = options.Value.ProdutoQueFalha;
        if (!string.IsNullOrWhiteSpace(produtoQueFalha)
            && string.Equals(order.Produto, produtoQueFalha.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Falha simulada no processamento do produto \"{order.Produto}\".");
        }
    }

    private static bool EhConflitoDeConcorrencia(Exception ex) => ex switch
    {
        DbUpdateConcurrencyException => true,
        DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } => true,
        _ => false,
    };
}
