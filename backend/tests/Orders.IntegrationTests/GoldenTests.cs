using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Orders.Api.Ia;
using Orders.Domain;
using Orders.Infrastructure.Persistence;

namespace Orders.IntegrationTests;

/// <summary>
/// Golden tests do módulo de IA: perguntas, pedidos e respostas esperadas ficam em Golden/*.json.
/// Cada teste usa um banco só dele, então os números são exatos, e um relógio parado, para "hoje"
/// ser sempre o mesmo dia.
///
/// Por padrão a LLM é simulada: o teste confere o que sai do código (requisição enviada e
/// resultado das funções). Com GOLDEN_IA_API_KEY definida, as mesmas perguntas vão para a LLM
/// real, que precisa escolher a função certa e chegar aos mesmos números.
/// </summary>
public class GoldenTests(Infraestrutura infra) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset Agora = new(2026, 12, 10, 15, 0, 0, TimeSpan.FromHours(-3));

    private string _conexao = "";

    public static TheoryData<string> Casos => [.. LerCasos().Select(c => c.Nome)];

    public async ValueTask InitializeAsync()
    {
        var banco = $"golden_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(infra.ConnectionString))
        {
            await admin.OpenAsync();
            await using var criar = new NpgsqlCommand($"CREATE DATABASE {banco}", admin);
            await criar.ExecuteNonQueryAsync();
        }

        _conexao = new NpgsqlConnectionStringBuilder(infra.ConnectionString) { Database = banco }.ConnectionString;

        await using var db = CriarDbContext();
        await db.Database.MigrateAsync();
        foreach (var p in Ler<List<PedidoGolden>>("pedidos.json"))
        {
            var pedido = Order.Criar(p.Cliente, p.Produto, p.Valor, p.Criado);
            if (p.ProcessandoAposS is { } inicio) pedido.MudarStatus(OrderStatus.Processando, p.Criado.AddSeconds(inicio));
            if (p.FinalizadoAposS is { } fim) pedido.MudarStatus(OrderStatus.Finalizado, p.Criado.AddSeconds(fim));
            db.Orders.Add(pedido);
        }

        await db.SaveChangesAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask; // o banco some junto com o container

    [Theory]
    [MemberData(nameof(Casos))]
    public async Task Funcao_DevolveOResultadoEsperado(string nome)
    {
        var caso = LerCasos().Single(c => c.Nome == nome);
        var llm = new LlmGravada(Chamada(caso), Texto("Pronto."));
        await using var db = CriarDbContext();

        var resposta = await CriarAssistente(llm, db, "chave-de-teste").ResponderAsync(caso.Pergunta, Ct);

        var consulta = Assert.Single(resposta.Consultas);
        Assert.Equal(caso.Funcao, consulta.Ferramenta);
        Assert.True(
            JsonElement.DeepEquals(caso.Resultado, consulta.Resultado),
            $"Esperado: {caso.Resultado.GetRawText()}\nObtido: {consulta.Resultado.GetRawText()}");
    }

    /// <summary>
    /// Instruções de sistema, modelo e definição das funções, exatamente como vão para a LLM.
    /// Mudou de propósito? Rode com ATUALIZAR_GOLDEN=1 e revise o diff do arquivo.
    /// </summary>
    [Fact]
    public async Task RequisicaoParaALlm_NaoMudouSemQuerer()
    {
        var llm = new LlmGravada(Texto("Pronto."));
        await using var db = CriarDbContext();

        await CriarAssistente(llm, db, "chave-de-teste").ResponderAsync("Quantos pedidos?", Ct);

        var obtido = llm.Requisicoes[0];
        if (Environment.GetEnvironmentVariable("ATUALIZAR_GOLDEN") == "1")
        {
            var opcoes = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            await File.WriteAllTextAsync(ArquivoNoCodigo("requisicao.json"), obtido.ToJsonString(opcoes) + "\n", Ct);
            return;
        }

        var esperado = Ler<JsonNode>("requisicao.json");
        Assert.True(JsonNode.DeepEquals(esperado, obtido), $"A requisição mudou. Obtido: {obtido.ToJsonString()}");
    }

    [Theory]
    [MemberData(nameof(Casos))]
    public async Task LlmReal_EscolheAFuncaoEChegaAosMesmosNumeros(string nome)
    {
        var chave = Environment.GetEnvironmentVariable("GOLDEN_IA_API_KEY");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(chave), "Defina GOLDEN_IA_API_KEY (chave do Groq) para testar com a LLM real.");

        var caso = LerCasos().Single(c => c.Nome == nome);
        await using var db = CriarDbContext();
        var esperaAnterior = AssistenteOpenAiCompativel.EsperaMaximaPorLimite;
        AssistenteOpenAiCompativel.EsperaMaximaPorLimite = TimeSpan.FromMinutes(1); // o plano gratuito limita por minuto
        try
        {
            var resposta = await CriarAssistente(null, db, chave!).ResponderAsync(caso.Pergunta, Ct);

            // Os filtros ficam de fora: a LLM pode escrever o mesmo período de outra forma.
            var esperado = SemFiltros(caso.Resultado);
            Assert.True(
                resposta.Consultas.Any(c => c.Ferramenta == caso.Funcao && JsonNode.DeepEquals(esperado, SemFiltros(c.Resultado))),
                $"Resposta: {resposta.Resposta}\nConsultas: {JsonSerializer.Serialize(resposta.Consultas)}");
        }
        finally
        {
            AssistenteOpenAiCompativel.EsperaMaximaPorLimite = esperaAnterior;
        }
    }

    private OrdersDbContext CriarDbContext() =>
        new(new DbContextOptionsBuilder<OrdersDbContext>().UseNpgsql(_conexao).Options);

    private static AssistenteOpenAiCompativel CriarAssistente(HttpMessageHandler? llm, OrdersDbContext db, string chave)
    {
        var provedor = ProvedorIa.Resolver(new IaOptions { ApiKey = chave });
        var http = llm is null ? new HttpClient() : new HttpClient(llm);
        AssistenteOpenAiCompativel.Configurar(http, provedor);
        return new AssistenteOpenAiCompativel(
            http,
            new FerramentasPedidos(db),
            provedor,
            new RelogioParado(),
            Options.Create(new IaOptions()),
            NullLogger<AssistenteOpenAiCompativel>.Instance);
    }

    private static JsonNode SemFiltros(JsonElement resultado)
    {
        var copia = JsonNode.Parse(resultado.GetRawText())!.AsObject();
        copia.Remove("filtros");
        return copia;
    }

    private static string Chamada(CasoGolden caso) => Mensagem(new JsonObject
    {
        ["role"] = "assistant",
        ["content"] = null,
        ["tool_calls"] = new JsonArray(new JsonObject
        {
            ["id"] = "call_1",
            ["type"] = "function",
            ["function"] = new JsonObject { ["name"] = caso.Funcao, ["arguments"] = caso.Argumentos.GetRawText() },
        }),
    });

    private static string Texto(string texto) => Mensagem(new JsonObject { ["role"] = "assistant", ["content"] = texto });

    private static string Mensagem(JsonObject mensagem) =>
        new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = mensagem }) }.ToJsonString();

    private static List<CasoGolden> LerCasos() => Ler<List<CasoGolden>>("casos.json");

    private static T Ler<T>(string arquivo) => JsonSerializer.Deserialize<T>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Golden", arquivo)),
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;

    private static string ArquivoNoCodigo(string arquivo, [CallerFilePath] string esteArquivo = "") =>
        Path.Combine(Path.GetDirectoryName(esteArquivo)!, "Golden", arquivo);

    private sealed record PedidoGolden(
        string Cliente, string Produto, decimal Valor, DateTimeOffset Criado, int? ProcessandoAposS, int? FinalizadoAposS);

    private sealed record CasoGolden(string Nome, string Pergunta, string Funcao, JsonElement Argumentos, JsonElement Resultado);

    private sealed class RelogioParado : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Agora.ToUniversalTime();
    }

    private sealed class LlmGravada(params string[] respostas) : HttpMessageHandler
    {
        private int _proxima;

        public List<JsonNode> Requisicoes { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requisicoes.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(respostas[_proxima++], Encoding.UTF8, "application/json"),
            };
        }
    }
}
