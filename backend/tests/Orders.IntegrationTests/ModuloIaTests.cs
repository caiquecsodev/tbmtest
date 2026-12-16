using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Orders.Api.Ia;
using Orders.Domain;

namespace Orders.IntegrationTests;

/// <summary>
/// Módulo de IA sem chamar a LLM: as funções que ela usa, contra o PostgreSQL real, e o
/// endpoint /ask sem IA_API_KEY (módulo desligado).
/// </summary>
public class ModuloIaTests(Infraestrutura infra)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    // Produtos com sufixo único: os filtros por produto isolam os dados deste teste.
    private readonly string _sufixo = Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public async Task ContarESomar_RespeitamOsFiltros()
    {
        await SemearAsync();

        var contagem = await ExecutarAsync("contar_pedidos", new { produto = $"Teclado {_sufixo}" });
        Assert.Equal(2, contagem.GetProperty("total").GetInt32());

        var finalizados = await ExecutarAsync("contar_pedidos", new { produto = _sufixo, status = "Finalizado" });
        Assert.Equal(2, finalizados.GetProperty("total").GetInt32());

        var soma = await ExecutarAsync("somar_valores", new { produto = _sufixo });
        Assert.Equal(4, soma.GetProperty("quantidade").GetInt32());
        Assert.Equal(1100m, soma.GetProperty("soma_reais").GetDecimal());
        Assert.Equal(275m, soma.GetProperty("media_reais").GetDecimal());
    }

    [Fact]
    public async Task Periodo_FiltraPelaDataDeCriacao()
    {
        await SemearAsync();

        var resultado = await ExecutarAsync("contar_pedidos", new
        {
            produto = _sufixo,
            criado_desde = T0.AddHours(1).ToString("o"),
            criado_ate = T0.AddDays(1).ToString("o"),
        });

        Assert.Equal(1, resultado.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task TempoMedio_CalculaAPartirDoHistorico()
    {
        await SemearAsync();

        var resultado = await ExecutarAsync("tempo_medio_processamento", new { produto = _sufixo });

        // Finalizados: 5 s e 7 s de processamento; 6 s e 9 s da criação até Finalizado.
        Assert.Equal(2, resultado.GetProperty("pedidos_finalizados").GetInt32());
        Assert.Equal(6.0, resultado.GetProperty("processamento_medio_segundos").GetDouble());
        Assert.Equal(5.0, resultado.GetProperty("processamento_minimo_segundos").GetDouble());
        Assert.Equal(7.0, resultado.GetProperty("processamento_maximo_segundos").GetDouble());
        Assert.Equal(7.5, resultado.GetProperty("criacao_ate_finalizado_medio_segundos").GetDouble());
    }

    [Fact]
    public async Task ResumoPorStatus_TrazTodosOsStatus()
    {
        await SemearAsync();

        var resultado = await ExecutarAsync("resumo_por_status", new { produto = _sufixo });
        var porStatus = resultado.GetProperty("por_status").EnumerateArray()
            .ToDictionary(s => s.GetProperty("status").GetString()!, s => s.GetProperty("quantidade").GetInt32());

        Assert.Equal(new Dictionary<string, int>
        {
            ["Pendente"] = 1,
            ["Processando"] = 0,
            ["Finalizado"] = 2,
            ["Falhou"] = 1,
        }, porStatus);
    }

    [Fact]
    public async Task ProdutosMaisPedidos_OrdenaPorQuantidade()
    {
        await SemearAsync();

        var resultado = await ExecutarAsync("produtos_mais_pedidos", new { produto = _sufixo, limite = 1 });
        var produto = Assert.Single(resultado.GetProperty("produtos").EnumerateArray());

        Assert.Equal($"Teclado {_sufixo}", produto.GetProperty("produto").GetString());
        Assert.Equal(2, produto.GetProperty("quantidade").GetInt32());
    }

    [Fact]
    public async Task ClientesPorNome_ContaPessoasDiferentesIgnorandoAcentoEMaiusculas()
    {
        var produto = $"Cadeira {_sufixo}";
        await using (var db = infra.CriarDbContext())
        {
            db.Orders.AddRange(
                Order.Criar("José Almeida", produto, 100m, T0),
                Order.Criar("Jose Almeida", produto, 50m, T0),      // mesmo nome sem acento: outra grafia, outra pessoa
                Order.Criar("Maria José Lima", produto, 200m, T0),
                Order.Criar("Joséfa Ramos", produto, 300m, T0),     // não é a palavra "José"
                Order.Criar("José Almeida", produto, 25m, T0));     // mesmo cliente, segundo pedido
            await db.SaveChangesAsync(Ct);
        }

        var resultado = await ExecutarAsync("clientes_por_nome", new { nome = "jose", produto });

        Assert.Equal(3, resultado.GetProperty("pessoas").GetInt32());
        Assert.Equal(4, resultado.GetProperty("pedidos").GetInt32());
        Assert.Equal(375m, resultado.GetProperty("soma_reais").GetDecimal());
        var primeiro = resultado.GetProperty("clientes")[0];
        Assert.Equal("José Almeida", primeiro.GetProperty("cliente").GetString());
        Assert.Equal(2, primeiro.GetProperty("pedidos").GetInt32());

        var nomeESobrenome = await ExecutarAsync("clientes_por_nome", new { nome = "José Lima", produto });
        Assert.Equal(1, nomeESobrenome.GetProperty("pessoas").GetInt32());

        var ninguem = await ExecutarAsync("clientes_por_nome", new { nome = "Zuleica", produto });
        Assert.Equal(0, ninguem.GetProperty("pessoas").GetInt32());
    }

    [Theory]
    [InlineData("clientes_por_nome", "{}")]
    [InlineData("clientes_por_nome", """{"nome":"  "}""")]
    [InlineData("contar_pedidos", """{"status":"Cancelado"}""")]
    [InlineData("contar_pedidos", """{"criado_desde":"ontem"}""")]
    [InlineData("apagar_pedidos", "{}")]
    public async Task EntradaInvalida_ViraErroParaALlmCorrigir(string funcao, string entrada)
    {
        await using var db = infra.CriarDbContext();
        var ferramentas = new FerramentasPedidos(db);

        await Assert.ThrowsAsync<FerramentaInvalidaException>(() => ferramentas.ExecutarAsync(
            funcao, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(entrada)!, Ct));
    }

    [Fact]
    public async Task Status_SemChave_InformaQueEstaDesligado()
    {
        var status = await infra.Api.CreateClient().GetFromJsonAsync<JsonElement>("/ask/status", Ct);

        Assert.False(status.GetProperty("habilitado").GetBoolean());
        Assert.Equal("groq", status.GetProperty("provedor").GetString());
        Assert.Equal("openai/gpt-oss-120b", status.GetProperty("modelo").GetString());
    }

    [Fact]
    public async Task Perguntar_SemChave_Retorna503ExplicandoComoLigar()
    {
        var resposta = await infra.Api.CreateClient().PostAsJsonAsync("/ask", new { pergunta = "Quantos pedidos?" }, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, resposta.StatusCode);
        var corpo = await resposta.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Contains("IA_API_KEY", corpo.GetProperty("detail").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Perguntar_SemPergunta_Retorna400(string pergunta)
    {
        var resposta = await infra.Api.CreateClient().PostAsJsonAsync("/ask", new { pergunta }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
    }

    [Fact]
    public void Definicoes_TemDescricaoEParametrosParaTodasAsFuncoes()
    {
        Assert.Equal(6, FerramentasPedidos.Definicoes.Count);
        Assert.All(FerramentasPedidos.Definicoes, d =>
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Descricao));
            Assert.Contains("produto", d.Parametros.Keys);
        });
    }

    /// <summary>
    /// Quatro pedidos deste teste: 2 Teclados (Finalizados, 5 s e 7 s de processamento),
    /// 1 Monitor Pendente e 1 Mouse que Falhou. Soma: 100 + 200 + 500 + 300 = 1.100.
    /// </summary>
    private async Task SemearAsync()
    {
        var teclado1 = Order.Criar("Ana Souza", $"Teclado {_sufixo}", 100m, T0);
        teclado1.MudarStatus(OrderStatus.Processando, T0.AddSeconds(1));
        teclado1.MudarStatus(OrderStatus.Finalizado, T0.AddSeconds(6));

        var teclado2 = Order.Criar("Bia Lima", $"Teclado {_sufixo}", 200m, T0.AddHours(2));
        teclado2.MudarStatus(OrderStatus.Processando, T0.AddHours(2).AddSeconds(2));
        teclado2.MudarStatus(OrderStatus.Finalizado, T0.AddHours(2).AddSeconds(9));

        var monitor = Order.Criar("Caio Reis", $"Monitor {_sufixo}", 500m, T0.AddDays(2));

        var mouse = Order.Criar("Duda Melo", $"Mouse {_sufixo}", 300m, T0.AddDays(3));
        mouse.MudarStatus(OrderStatus.Processando, T0.AddDays(3).AddSeconds(1));
        mouse.MudarStatus(OrderStatus.Falhou, T0.AddDays(3).AddSeconds(20));

        await using var db = infra.CriarDbContext();
        db.Orders.AddRange(teclado1, teclado2, monitor, mouse);
        await db.SaveChangesAsync(Ct);
    }

    private async Task<JsonElement> ExecutarAsync(string funcao, object entrada)
    {
        await using var db = infra.CriarDbContext();
        var ferramentas = new FerramentasPedidos(db);
        var resultado = await ferramentas.ExecutarAsync(
            funcao, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(entrada))!, Ct);
        return JsonSerializer.SerializeToElement(resultado);
    }
}
