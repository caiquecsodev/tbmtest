using Anthropic;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Orders.Api.Ia;

public sealed record AskRequest(string? Pergunta);

public static class IaEndpoints
{
    public const int TamanhoMaximoPergunta = 500;

    /// <summary>
    /// Escolhe o provedor de LLM pelo IA_PROVEDOR (padrão: groq) e liga o módulo se houver chave
    /// (o Ollama, local, não precisa). Desligado, /ask responde 503 explicando como ligar e o resto
    /// do sistema funciona normalmente.
    /// </summary>
    public static IServiceCollection AddModuloIa(this IServiceCollection services, IConfiguration configuration)
    {
        var secao = configuration.GetSection(IaOptions.SectionName);
        services.Configure<IaOptions>(secao);

        var provedor = ProvedorIa.Resolver(secao.Get<IaOptions>() ?? new IaOptions());
        services.AddSingleton(provedor);
        if (!provedor.Habilitado)
        {
            return services;
        }

        services.AddScoped<FerramentasPedidos>();
        if (provedor.EhAnthropic)
        {
            services.AddSingleton(new AnthropicClient { ApiKey = provedor.ApiKey });
            services.AddScoped<IAssistentePedidos, AssistenteClaude>();
        }
        else
        {
            services.AddHttpClient<IAssistentePedidos, AssistenteOpenAiCompativel>(
                http => AssistenteOpenAiCompativel.Configurar(http, provedor));
        }

        return services;
    }

    public static IEndpointRouteBuilder MapIaEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/ask/status", (ProvedorIa provedor) => TypedResults.Ok(new
        {
            habilitado = provedor.Habilitado,
            provedor = provedor.Nome,
            modelo = provedor.Modelo,
        }));

        endpoints.MapPost("/ask", PerguntarAsync);
        return endpoints;
    }

    private static async Task<Results<Ok<RespostaIa>, ValidationProblem, ProblemHttpResult>> PerguntarAsync(
        AskRequest request,
        IServiceProvider services,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var pergunta = request.Pergunta?.Trim();
        if (string.IsNullOrEmpty(pergunta) || pergunta.Length > TamanhoMaximoPergunta)
        {
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    ["pergunta"] = [string.IsNullOrEmpty(pergunta)
                        ? "Escreva uma pergunta."
                        : $"A pergunta deve ter no máximo {TamanhoMaximoPergunta} caracteres."],
                },
                title: "Pergunta inválida.");
        }

        var assistente = services.GetService<IAssistentePedidos>();
        if (assistente is null)
        {
            return TypedResults.Problem(
                title: "Módulo de IA desligado.",
                detail: "Defina IA_API_KEY no .env (chave gratuita do Groq em https://console.groq.com/keys) " +
                        "e reinicie a API com docker compose up -d api.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var logger = loggerFactory.CreateLogger(typeof(IaEndpoints));
        try
        {
            return TypedResults.Ok(await assistente.ResponderAsync(pergunta, cancellationToken));
        }
        catch (IaIndisponivelException ex) when (ex.LimiteAtingido)
        {
            logger.LogWarning(ex, "Limite de uso do serviço de IA atingido.");
            return TypedResults.Problem(
                title: "Muitas perguntas ao mesmo tempo.",
                detail: "O serviço de IA atingiu o limite de uso. Tente de novo em alguns segundos.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (IaIndisponivelException ex)
        {
            logger.LogError(ex, "Erro do serviço de IA.");
            return TypedResults.Problem(
                title: "Serviço de IA indisponível.",
                detail: "Não foi possível consultar o serviço de IA agora. Tente de novo em instantes.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
