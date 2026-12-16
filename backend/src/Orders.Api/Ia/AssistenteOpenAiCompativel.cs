using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace Orders.Api.Ia;

/// <summary>
/// Assistente pela API de chat no formato da OpenAI (POST /chat/completions com "tools"), que
/// Groq, Gemini, Ollama e outros oferecem. Mesmo fluxo do <see cref="AssistenteClaude"/>: a LLM
/// escolhe as funções, a API as executa com EF Core e a LLM redige a resposta com os resultados.
/// Usa HttpClient direto, sem SDK: o formato é pequeno e estável.
/// </summary>
public sealed class AssistenteOpenAiCompativel(
    HttpClient http,
    FerramentasPedidos ferramentas,
    ProvedorIa provedor,
    TimeProvider clock,
    IOptions<IaOptions> options,
    ILogger<AssistenteOpenAiCompativel> logger) : IAssistentePedidos
{
    /// <summary>Configura endereço, chave e timeout do HttpClient para o provedor.</summary>
    public static void Configurar(HttpClient http, ProvedorIa provedor)
    {
        http.BaseAddress = new Uri(provedor.Url!.TrimEnd('/') + "/");
        // Modelo local sem GPU pode levar dezenas de segundos por resposta.
        http.Timeout = provedor.Nome == "ollama" ? TimeSpan.FromMinutes(3) : TimeSpan.FromSeconds(60);
        if (provedor.ApiKey is not null)
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", provedor.ApiKey);
        }
    }

    public async Task<RespostaIa> ResponderAsync(string pergunta, CancellationToken cancellationToken)
    {
        var maxRodadas = options.Value.MaxRodadas;
        var mensagens = new JsonArray
        {
            new JsonObject { ["role"] = "system", ["content"] = PromptIa.Sistema(clock) },
            new JsonObject { ["role"] = "user", ["content"] = pergunta },
        };
        List<ConsultaFeita> consultas = [];
        var pediuPortugues = false;

        for (var rodada = 0; rodada < maxRodadas; rodada++)
        {
            var corpo = new JsonObject
            {
                ["model"] = provedor.Modelo,
                ["messages"] = mensagens.DeepClone(),
                ["tools"] = Ferramentas(),
                ["tool_choice"] = "auto",
                ["temperature"] = 0,
            };

            var mensagem = await EnviarAsync(corpo, cancellationToken);
            if (mensagem is null)
            {
                continue; // a LLM gerou uma chamada de função malformada; tenta de novo
            }

            var chamadas = mensagem["tool_calls"] as JsonArray;
            if (chamadas is null || chamadas.Count == 0)
            {
                var texto = Texto(mensagem["content"]);
                if (!string.IsNullOrWhiteSpace(texto) && PromptIa.PareceIngles(texto) && !pediuPortugues
                    && rodada < maxRodadas - 1)
                {
                    // Uma única correção: devolve a resposta e pede a mesma coisa em português.
                    logger.LogInformation("Resposta em inglês; pedindo para reescrever em português.");
                    pediuPortugues = true;
                    mensagens.Add(new JsonObject { ["role"] = "assistant", ["content"] = texto });
                    mensagens.Add(new JsonObject { ["role"] = "user", ["content"] = PromptIa.ReescreverEmPortugues });
                    continue;
                }

                return string.IsNullOrWhiteSpace(texto)
                    ? new RespostaIa("Não consegui chegar a uma resposta. Tente reformular a pergunta.", consultas)
                    : new RespostaIa(texto.Trim(), consultas);
            }

            mensagens.Add(new JsonObject
            {
                ["role"] = "assistant",
                ["content"] = Texto(mensagem["content"]) ?? "",
                ["tool_calls"] = chamadas.DeepClone(),
            });

            foreach (var chamada in chamadas)
            {
                var id = Texto(chamada?["id"]) ?? "";
                var nome = Texto(chamada?["function"]?["name"]) ?? "";
                var entrada = LerArgumentos(chamada?["function"]?["arguments"]);

                var (conteudo, erro) = entrada is null
                    ? ("Os argumentos não são um objeto JSON válido.", true)
                    : await ferramentas.ExecutarParaLlmAsync(nome, entrada, consultas, cancellationToken);
                if (erro) logger.LogInformation("Chamada inválida de {Ferramenta}: {Erro}", nome, conteudo);

                mensagens.Add(new JsonObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = id,
                    ["name"] = nome,
                    ["content"] = erro ? $"Erro: {conteudo}" : conteudo,
                });
            }
        }

        logger.LogWarning("Pergunta sem resposta final depois de {Rodadas} rodadas: {Pergunta}", maxRodadas, pergunta);
        return new RespostaIa("Não consegui chegar a uma resposta. Tente reformular a pergunta.", consultas);
    }

    /// <summary>Espera máxima, por tentativa, quando o provedor pede para aguardar o limite de uso.</summary>
    public static TimeSpan EsperaMaximaPorLimite { get; set; } = TimeSpan.FromSeconds(15);

    private const int TentativasPorLimite = 2;

    /// <summary>
    /// Faz uma chamada e devolve a mensagem da LLM, ou null se ela errou o formato da chamada de função.
    /// Planos gratuitos limitam tokens por minuto: se o provedor pedir para esperar pouco
    /// (cabeçalho retry-after), espera e tenta de novo, em vez de devolver erro na hora.
    /// </summary>
    private async Task<JsonNode?> EnviarAsync(JsonObject corpo, CancellationToken cancellationToken)
    {
        for (var tentativa = 0; ; tentativa++)
        {
            try
            {
                return await EnviarUmaVezAsync(corpo, cancellationToken);
            }
            catch (LimiteDeUsoException limite)
                when (tentativa < TentativasPorLimite && limite.Espera <= EsperaMaximaPorLimite)
            {
                logger.LogInformation("{Provedor}: limite de uso; tentando de novo em {Espera:0.0} s.",
                    provedor.Nome, limite.Espera.TotalSeconds);
                await Task.Delay(limite.Espera, cancellationToken);
            }
            catch (LimiteDeUsoException limite)
            {
                throw new IaIndisponivelException(limite.Message, limiteAtingido: true, limite);
            }
        }
    }

    private sealed class LimiteDeUsoException(string message, TimeSpan espera) : Exception(message)
    {
        public TimeSpan Espera { get; } = espera;
    }

    private async Task<JsonNode?> EnviarUmaVezAsync(JsonObject corpo, CancellationToken cancellationToken)
    {
        HttpResponseMessage resposta;
        try
        {
            using var conteudo = new StringContent(corpo.ToJsonString(), Encoding.UTF8, "application/json");
            resposta = await http.PostAsync("chat/completions", conteudo, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new IaIndisponivelException($"Não foi possível falar com {provedor.Nome} em {provedor.Url}.", false, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IaIndisponivelException($"{provedor.Nome} demorou demais para responder.", false, ex);
        }

        using (resposta)
        {
            var texto = await resposta.Content.ReadAsStringAsync(cancellationToken);
            if (resposta.IsSuccessStatusCode)
            {
                return JsonNode.Parse(texto)?["choices"]?[0]?["message"]
                    ?? throw new IaIndisponivelException($"Resposta inesperada de {provedor.Nome}.", false);
            }

            // Groq devolve 400 "tool_use_failed" quando o modelo gera uma chamada de função inválida.
            if (resposta.StatusCode == HttpStatusCode.BadRequest && texto.Contains("tool_use_failed"))
            {
                logger.LogWarning("{Provedor}: chamada de função malformada; tentando de novo. {Corpo}",
                    provedor.Nome, texto.Length > 800 ? texto[..800] : texto);
                return null;
            }

            if (resposta.StatusCode == HttpStatusCode.TooManyRequests)
            {
                // retry-after vem em segundos (às vezes fracionários); sem ele, 5 s.
                var espera = resposta.Headers.TryGetValues("retry-after", out var valores)
                    && double.TryParse(valores.First(), System.Globalization.CultureInfo.InvariantCulture, out var segundos)
                        ? TimeSpan.FromSeconds(Math.Ceiling(segundos))
                        : resposta.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(5);
                throw new LimiteDeUsoException($"{provedor.Nome}: limite de uso atingido.", espera);
            }

            logger.LogError("{Provedor} respondeu {Status}: {Corpo}",
                provedor.Nome, (int)resposta.StatusCode, texto.Length > 500 ? texto[..500] : texto);
            throw new IaIndisponivelException($"{provedor.Nome} respondeu {(int)resposta.StatusCode}.", limiteAtingido: false);
        }
    }

    private JsonArray Ferramentas() =>
    [
        .. FerramentasPedidos.Definicoes.Select(d => (JsonNode)new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = d.Nome,
                ["description"] = d.Descricao,
                ["parameters"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = Propriedades(d),
                },
            },
        }),
    ];

    /// <summary>
    /// Modelos abertos costumam mandar null nos filtros que não querem usar, e o Groq rejeita a
    /// chamada se o schema não permitir. As funções já tratam null como "sem filtro", então os
    /// parâmetros são declarados como anuláveis. O Gemini não aceita lista em "type" e fica de fora.
    /// </summary>
    private JsonNode Propriedades(DefinicaoFerramenta definicao)
    {
        var propriedades = JsonSerializer.SerializeToNode(definicao.Parametros, FerramentasPedidos.Json)!.AsObject();
        if (provedor.Nome == "gemini")
        {
            return propriedades;
        }

        foreach (var (_, schema) in propriedades)
        {
            if (schema is not JsonObject campo || campo["type"] is not JsonValue tipo) continue;
            campo["type"] = new JsonArray(tipo.GetValue<string>(), "null");
            if (campo["enum"] is JsonArray valores) valores.Add(null);
        }

        return propriedades;
    }

    /// <summary>Argumentos vêm como texto JSON (OpenAI, Groq) ou como objeto (algumas versões do Ollama).</summary>
    private static Dictionary<string, JsonElement>? LerArgumentos(JsonNode? argumentos)
    {
        var json = argumentos switch
        {
            null => "{}",
            JsonValue v when v.TryGetValue<string>(out var s) => string.IsNullOrWhiteSpace(s) ? "{}" : s,
            _ => argumentos.ToJsonString(),
        };

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Texto(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
