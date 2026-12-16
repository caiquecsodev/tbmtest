using System.Text;
using Orders.Domain;
using Orders.Infrastructure.Messaging;
using Orders.Infrastructure.Persistence;

namespace Orders.UnitTests;

public class OrderCreatedEventTests
{
    private static readonly Order Pedido =
        Order.Criar("Maria Silva", "Notebook", 3499.90m, new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));

    [Fact]
    public void De_UsaOIdDoPedidoComoCorrelationId()
    {
        var evento = OrderCreatedEvent.De(Pedido);

        Assert.Equal("OrderCreated", evento.EventType);
        Assert.Equal(Pedido.Id, evento.CorrelationId);
        Assert.Equal(Pedido.Id, evento.PedidoId);
        Assert.NotEqual(Pedido.Id, evento.EventId);
    }

    [Fact]
    public void ToJson_ETryParse_PreservamOsDados()
    {
        var evento = OrderCreatedEvent.De(Pedido);

        var lido = OrderCreatedEvent.TryParse(Encoding.UTF8.GetBytes(evento.ToJson()));

        Assert.Equal(evento, lido);
    }

    [Fact]
    public void ToJson_TemEventTypeECorrelationIdNoCorpo()
    {
        var json = OrderCreatedEvent.De(Pedido).ToJson();

        Assert.Contains("\"eventType\":\"OrderCreated\"", json);
        Assert.Contains($"\"correlationId\":\"{Pedido.Id}\"", json);
    }

    [Theory]
    [InlineData("")]
    [InlineData("não é json")]
    [InlineData("{}")]
    [InlineData("""{"eventType":"OutroEvento","eventId":"01a277aa-17c6-7cad-ba61-8416d0f23325","pedidoId":"01a277aa-17c6-7cad-ba61-8416d0f23325"}""")]
    public void TryParse_MensagemInvalida_RetornaNull(string corpo)
    {
        Assert.Null(OrderCreatedEvent.TryParse(Encoding.UTF8.GetBytes(corpo)));
    }

    [Fact]
    public void OutboxMessage_GuardaOEventoComoPendente()
    {
        var evento = OrderCreatedEvent.De(Pedido);

        var mensagem = OutboxMessage.De(evento);

        Assert.Equal(evento.EventId, mensagem.Id);
        Assert.Equal(evento.CorrelationId, mensagem.CorrelationId);
        Assert.Null(mensagem.PublicadoEm);
        Assert.Equal(evento, OrderCreatedEvent.TryParse(Encoding.UTF8.GetBytes(mensagem.Payload)));
    }
}
