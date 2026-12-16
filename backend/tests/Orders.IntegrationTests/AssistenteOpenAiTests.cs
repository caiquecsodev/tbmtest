using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Orders.Api.Ia;
using Orders.Domain;

namespace Orders.IntegrationTests;

/// <summary>
/// O loop de tool use no formato da OpenAI (Groq, Gemini, Ollama), com a LLM simulada por um
/// HttpMessageHandler e as funções rodando contra o PostgreSQL real.
/// </summary>
public class AssistenteOpenAiTests(Infraestrutura infra)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly ProvedorIa Groq = ProvedorIa.Resolver(new IaOptions { ApiKey = "chave-de-teste" });

    [Fact]
    public async Task ChamaAFuncaoEDevolveOResultadoParaALlm()
    {
        var produto = $"Cadeira {Guid.NewGuid():N}";
        await using (var db = infra.CriarDbContext())
        {
            db.Orders.AddRange(
                Order.Criar("Ana Souza", produto, 100m, DateTimeOffset.UtcNow),
                Order.Criar("Bia Lima", produto, 50m, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync(Ct);
        }

        var llm = new LlmFalsa(
            ChamadaDeFuncao("call_1", "somar_valores", $$"""{"produto":"{{produto}}"}"""),
            TextoFinal("Os 2 pedidos somam R$ 150,00."));

        var resposta = await CriarAssistente(llm).ResponderAsync("Quanto somam as cadeiras?", Ct);

        Assert.Equal("Os 2 pedidos somam R$ 150,00.", resposta.Resposta);
        var consulta = Assert.Single(resposta.Consultas);
        Assert.Equal("somar_valores", consulta.Ferramenta);
        Assert.Equal(150m, consulta.Resultado.GetProperty("soma_reais").GetDecimal());

        // 1ª chamada: chave, modelo e as 6 funções.
        var primeira = llm.Requisicoes[0];
        Assert.Equal("Bearer chave-de-teste", llm.Autorizacao);
        Assert.Equal("openai/gpt-oss-120b", primeira["model"]!.GetValue<string>());
        Assert.Equal(FerramentasPedidos.Definicoes.Count, primeira["tools"]!.AsArray().Count);

        // Filtros aceitam null: modelos abertos mandam null no que não querem filtrar.
        var status = primeira["tools"]![0]!["function"]!["parameters"]!["properties"]!["status"]!;
        Assert.Equal("""["string","null"]""", status["type"]!.ToJsonString());
        Assert.Contains(null, status["enum"]!.AsArray());

        // 2ª chamada: a chamada da LLM e o resultado do banco, ligado pelo id.
        var mensagens = llm.Requisicoes[1]["messages"]!.AsArray();
        Assert.Equal("assistant", mensagens[2]!["role"]!.GetValue<string>());
        var resultado = mensagens[3]!;
        Assert.Equal("tool", resultado["role"]!.GetValue<string>());
        Assert.Equal("call_1", resultado["tool_call_id"]!.GetValue<string>());
        Assert.Contains("\"quantidade\":2", resultado["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task FiltrosNulos_SaoIgnorados()
    {
        var llm = new LlmFalsa(
            ChamadaDeFuncao("call_1", "contar_pedidos", """{"status":null,"produto":null,"criado_desde":null}"""),
            TextoFinal("Pronto."));

        var resposta = await CriarAssistente(llm).ResponderAsync("Quantos pedidos?", Ct);

        var consulta = Assert.Single(resposta.Consultas);
        Assert.True(consulta.Resultado.GetProperty("total").GetInt32() >= 0);
    }

    [Fact]
    public async Task EntradaInvalida_VoltaComoErroParaALlmCorrigir()
    {
        var llm = new LlmFalsa(
            ChamadaDeFuncao("call_1", "contar_pedidos", """{"status":"Cancelado"}"""),
            TextoFinal("Não existe o status Cancelado."));

        var resposta = await CriarAssistente(llm).ResponderAsync("Quantos cancelados?", Ct);

        Assert.Empty(resposta.Consultas);
        var resultado = llm.Requisicoes[1]["messages"]!.AsArray()[3]!;
        Assert.StartsWith("Erro: Status inválido", resultado["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task ChamadaMalformada_TentaDeNovo()
    {
        var llm = new LlmFalsa(
            (HttpStatusCode.BadRequest, """{"error":{"code":"tool_use_failed","message":"Failed to call a function"}}"""),
            TextoFinal("Pronto."));

        var resposta = await CriarAssistente(llm).ResponderAsync("Quantos pedidos?", Ct);

        Assert.Equal("Pronto.", resposta.Resposta);
        Assert.Equal(2, llm.Requisicoes.Count);
    }

    [Fact]
    public async Task LimiteDeUso_EsperaOPedidoDoProvedorETentaDeNovo()
    {
        var llm = new LlmFalsa(
            (HttpStatusCode.TooManyRequests, """{"error":{"code":"rate_limit_exceeded"}}""", "0.01"),
            TextoFinal("Pronto."));

        var resposta = await CriarAssistente(llm).ResponderAsync("Quantos pedidos?", Ct);

        Assert.Equal("Pronto.", resposta.Resposta);
        Assert.Equal(2, llm.Requisicoes.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "60", true)]   // espera longa demais: desiste na hora
    [InlineData(HttpStatusCode.Unauthorized, null, false)]
    public async Task ErroDoProvedor_ViraIaIndisponivel(HttpStatusCode status, string? retryAfter, bool limite)
    {
        var llm = new LlmFalsa((status, """{"error":{"message":"falhou"}}""", retryAfter));

        var erro = await Assert.ThrowsAsync<IaIndisponivelException>(
            () => CriarAssistente(llm).ResponderAsync("Quantos pedidos?", Ct));

        Assert.Equal(limite, erro.LimiteAtingido);
        Assert.Single(llm.Requisicoes);
    }

    [Theory]
    [InlineData(null, null, "groq", "openai/gpt-oss-120b", false)]
    [InlineData("groq", "gsk_x", "groq", "openai/gpt-oss-120b", true)]
    [InlineData("GEMINI", "abc", "gemini", "gemini-2.5-flash", true)]
    [InlineData("ollama", null, "ollama", "qwen2.5:3b", true)]
    [InlineData("anthropic", null, "anthropic", "claude-opus-5-5", false)]
    [InlineData("openai", null, "openai", "", false)]
    public void Provedor_ResolvePadroesEDizSeEstaLigado(
        string? nome, string? chave, string esperado, string modelo, bool habilitado)
    {
        var provedor = ProvedorIa.Resolver(new IaOptions { Provedor = nome, ApiKey = chave });

        Assert.Equal(esperado, provedor.Nome);
        Assert.Equal(modelo, provedor.Modelo);
        Assert.Equal(habilitado, provedor.Habilitado);
        Assert.DoesNotContain(chave ?? "sem-chave", provedor.ToString());
    }

    [Fact]
    public void Provedor_Desconhecido_FalhaNaSubida()
    {
        Assert.Throws<InvalidOperationException>(() => ProvedorIa.Resolver(new IaOptions { Provedor = "chatgpt" }));
    }

    [Fact]
    public async Task RespostaEmIngles_PedeParaReescreverEmPortugues()
    {
        var llm = new LlmFalsa(
            TextoFinal("There were 11 orders placed between 21h and 00h today."),
            TextoFinal("Foram feitos 11 pedidos entre 21h e 00h de hoje."));

        var resposta = await CriarAssistente(llm).ResponderAsync("Quantos pedidos entre 21h e 00h?", Ct);

        Assert.Equal("Foram feitos 11 pedidos entre 21h e 00h de hoje.", resposta.Resposta);
        var ultima = llm.Requisicoes[1]["messages"]!.AsArray().Last()!;
        Assert.Equal("user", ultima["role"]!.GetValue<string>());
        Assert.Contains("português", ultima["content"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("There were 11 orders placed today.", true)]
    [InlineData("Foram feitos 11 pedidos (orders placed between 21h and 00h).", true)]
    [InlineData("Foram feitos 11 pedidos entre 21h e 00h de hoje.", false)]
    [InlineData("O pedido de Ana Souza está com status Finalizado; total de R$ 150,00.", false)]
    public void PareceIngles_DetectaRespostaEmIngles(string texto, bool esperado)
    {
        Assert.Equal(esperado, PromptIa.PareceIngles(texto));
    }

    private AssistenteOpenAiCompativel CriarAssistente(LlmFalsa llm)
    {
        var http = new HttpClient(llm);
        AssistenteOpenAiCompativel.Configurar(http, Groq);
        return new AssistenteOpenAiCompativel(
            http,
            new FerramentasPedidos(infra.CriarDbContext()),
            Groq,
            TimeProvider.System,
            Options.Create(new IaOptions()),
            NullLogger<AssistenteOpenAiCompativel>.Instance);
    }

    private static Resposta ChamadaDeFuncao(string id, string nome, string argumentos) =>
        new(HttpStatusCode.OK, new JsonObject
        {
            ["choices"] = new JsonArray(new JsonObject
            {
                ["finish_reason"] = "tool_calls",
                ["message"] = new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = null,
                    ["tool_calls"] = new JsonArray(new JsonObject
                    {
                        ["id"] = id,
                        ["type"] = "function",
                        ["function"] = new JsonObject { ["name"] = nome, ["arguments"] = argumentos },
                    }),
                },
            }),
        }.ToJsonString());

    private static Resposta TextoFinal(string texto) =>
        new(HttpStatusCode.OK, new JsonObject
        {
            ["choices"] = new JsonArray(new JsonObject
            {
                ["finish_reason"] = "stop",
                ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = texto },
            }),
        }.ToJsonString());

    /// <summary>Responde em ordem com as respostas dadas e guarda o corpo de cada requisição.</summary>
    private sealed record Resposta(HttpStatusCode Status, string Corpo, string? RetryAfter = null)
    {
        public static implicit operator Resposta((HttpStatusCode, string) r) => new(r.Item1, r.Item2);

        public static implicit operator Resposta((HttpStatusCode, string, string?) r) => new(r.Item1, r.Item2, r.Item3);
    }

    private sealed class LlmFalsa(params Resposta[] respostas) : HttpMessageHandler
    {
        private int _proxima;

        public List<JsonNode> Requisicoes { get; } = [];

        public string? Autorizacao { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://api.groq.com/openai/v1/chat/completions", request.RequestUri!.ToString());
            Autorizacao = request.Headers.Authorization?.ToString();
            Requisicoes.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!);

            var r = respostas[_proxima++];
            var resposta = new HttpResponseMessage(r.Status)
            {
                Content = new StringContent(r.Corpo, System.Text.Encoding.UTF8, "application/json"),
            };
            if (r.RetryAfter is not null) resposta.Headers.TryAddWithoutValidation("retry-after", r.RetryAfter);
            return resposta;
        }
    }
}
