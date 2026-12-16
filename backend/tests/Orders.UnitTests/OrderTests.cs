using Orders.Domain;

namespace Orders.UnitTests;

public class OrderTests
{
    private static readonly DateTimeOffset Agora = new(2026, 12, 15, 10, 30, 0, TimeSpan.Zero);

    private static Order NovoPedido() => Order.Criar("Maria Silva", "Notebook", 3499.90m, Agora);

    [Fact]
    public void Criar_PedidoValido_NasceComoPendenteComUmaEntradaNoHistorico()
    {
        var order = NovoPedido();

        Assert.Equal(OrderStatus.Pendente, order.Status);
        Assert.Equal(Agora, order.DataCriacao);
        var entrada = Assert.Single(order.Historico);
        Assert.Equal(OrderStatus.Pendente, entrada.Status);
        Assert.Equal(order.Id, entrada.PedidoId);
        Assert.Equal(Agora, entrada.DataHora);
    }

    [Fact]
    public void Criar_RemoveEspacosDoClienteEDoProduto()
    {
        var order = Order.Criar("  Maria   Silva ", "\tNotebook ", 10m, Agora);

        Assert.Equal("Maria Silva", order.Cliente);
        Assert.Equal("Notebook", order.Produto);
    }

    [Fact]
    public void Criar_GeraIdUuidV7()
    {
        Assert.Equal(7, NovoPedido().Id.Version);
    }

    [Fact]
    public void Criar_GuardaHorarioEmUtcComPrecisaoDeMicrossegundos()
    {
        // 10:30:00.1234567 em -03:00: o PostgreSQL guarda só até microssegundos.
        var local = new DateTimeOffset(2026, 12, 15, 7, 30, 0, TimeSpan.FromHours(-3)).AddTicks(1_234_567);

        var order = Order.Criar("Maria Silva", "Notebook", 10m, local);

        Assert.Equal(TimeSpan.Zero, order.DataCriacao.Offset);
        Assert.Equal(local.UtcTicks - 7, order.DataCriacao.UtcTicks);
    }

    [Theory]
    [InlineData(null, "Notebook", 10.0, "cliente")]
    [InlineData("", "Notebook", 10.0, "cliente")]
    [InlineData("   ", "Notebook", 10.0, "cliente")]
    [InlineData("Maria Silva", null, 10.0, "produto")]
    [InlineData("Maria Silva", " ", 10.0, "produto")]
    [InlineData("Maria Silva", "Notebook", 0.0, "valor")]
    [InlineData("Maria Silva", "Notebook", -5.0, "valor")]
    [InlineData("Maria Silva", "Notebook", 1.234, "valor")]
    public void Validar_DadoInvalido_RetornaErroNoCampo(string? cliente, string? produto, double valor, string campo)
    {
        var erros = Order.Validar(cliente, produto, (decimal)valor);

        Assert.Equal([campo], erros.Keys);
    }

    [Fact]
    public void Validar_ValorAusente_RetornaErro()
    {
        var erros = Order.Validar("Maria Silva", "Notebook", null);

        Assert.Equal("O valor é obrigatório.", Assert.Single(erros["valor"]));
    }

    [Fact]
    public void Validar_TextoMaiorQueOLimite_RetornaErro()
    {
        var longo = new string('a', Order.TamanhoMaximoTexto + 1);

        var erros = Order.Validar(longo, longo, 10m);

        Assert.Equal(["cliente", "produto"], erros.Keys.Order());
    }

    [Fact]
    public void Validar_ValorAcimaDoMaximo_RetornaErro()
    {
        var erros = Order.Validar("Maria Silva", "Notebook", Order.ValorMaximo + 0.01m);

        Assert.True(erros.ContainsKey("valor"));
    }

    [Fact]
    public void Validar_DadosValidos_NaoRetornaErros()
    {
        Assert.Empty(Order.Validar("Maria Silva", "Notebook", Order.ValorMaximo));
    }

    [Fact]
    public void Criar_DadosInvalidos_LancaExcecao()
    {
        Assert.Throws<ArgumentException>(() => Order.Criar("", "Notebook", 10m, Agora));
    }

    public static TheoryData<OrderStatus, OrderStatus, bool> Transicoes()
    {
        // Permitidas: Pendente → Processando → Finalizado; Falhou a partir de Pendente ou Processando.
        var permitidas = new HashSet<(OrderStatus, OrderStatus)>
        {
            (OrderStatus.Pendente, OrderStatus.Processando),
            (OrderStatus.Processando, OrderStatus.Finalizado),
            (OrderStatus.Pendente, OrderStatus.Falhou),
            (OrderStatus.Processando, OrderStatus.Falhou),
        };

        var dados = new TheoryData<OrderStatus, OrderStatus, bool>();
        foreach (var de in Enum.GetValues<OrderStatus>())
        {
            foreach (var para in Enum.GetValues<OrderStatus>())
            {
                dados.Add(de, para, permitidas.Contains((de, para)));
            }
        }

        return dados;
    }

    [Theory]
    [MemberData(nameof(Transicoes))]
    public void TransicaoPermitida_SegueOFluxoDoPedido(OrderStatus de, OrderStatus para, bool esperado)
    {
        Assert.Equal(esperado, Order.TransicaoPermitida(de, para));
    }

    [Fact]
    public void MudarStatus_FluxoCompleto_RegistraCadaMudancaNoHistorico()
    {
        var order = NovoPedido();

        order.MudarStatus(OrderStatus.Processando, Agora.AddSeconds(1));
        order.MudarStatus(OrderStatus.Finalizado, Agora.AddSeconds(6));

        Assert.Equal(OrderStatus.Finalizado, order.Status);
        Assert.Equal(
            [OrderStatus.Pendente, OrderStatus.Processando, OrderStatus.Finalizado],
            order.Historico.Select(h => h.Status));
        Assert.Equal(Agora.AddSeconds(6), order.Historico[^1].DataHora);
    }

    [Fact]
    public void MudarStatus_PularProcessando_LancaExcecaoENaoAltera()
    {
        var order = NovoPedido();

        Assert.Throws<InvalidOperationException>(() => order.MudarStatus(OrderStatus.Finalizado, Agora));

        Assert.Equal(OrderStatus.Pendente, order.Status);
        Assert.Single(order.Historico);
    }

    [Theory]
    [InlineData(OrderStatus.Finalizado)]
    [InlineData(OrderStatus.Falhou)]
    public void MudarStatus_PedidoEncerrado_NaoMudaMais(OrderStatus final)
    {
        var order = NovoPedido();
        order.MudarStatus(OrderStatus.Processando, Agora);
        order.MudarStatus(final, Agora);

        foreach (var status in Enum.GetValues<OrderStatus>())
        {
            Assert.Throws<InvalidOperationException>(() => order.MudarStatus(status, Agora));
        }

        Assert.Equal(final, order.Status);
    }

    [Fact]
    public void MudarStatus_MesmoStatusDeNovo_LancaExcecao()
    {
        // Garante que reprocessar não duplica entradas no histórico.
        var order = NovoPedido();
        order.MudarStatus(OrderStatus.Processando, Agora);

        Assert.Throws<InvalidOperationException>(() => order.MudarStatus(OrderStatus.Processando, Agora));
        Assert.Equal(2, order.Historico.Count);
    }
}
