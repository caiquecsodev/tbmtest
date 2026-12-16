namespace Orders.Api.Ia;

/// <summary>Configuração do módulo de IA (seção "Ia", preenchida pelo .env via IA_*).</summary>
public sealed class IaOptions
{
    public const string SectionName = "Ia";

    /// <summary>groq, gemini, ollama, anthropic ou openai (qualquer API compatível com OpenAI).</summary>
    public string? Provedor { get; set; }

    public string? ApiKey { get; set; }

    /// <summary>Vazio usa o modelo padrão do provedor.</summary>
    public string? Modelo { get; set; }

    /// <summary>Vazio usa o endereço padrão do provedor. Obrigatório para "openai".</summary>
    public string? Url { get; set; }

    /// <summary>Limite de idas e voltas com a LLM por pergunta (cada rodada pode chamar várias funções).</summary>
    public int MaxRodadas { get; set; } = 6;
}

/// <summary>
/// Provedor de LLM já resolvido: nome, modelo, endereço e se o módulo está ligado.
/// Groq, Gemini e Ollama falam o formato de chat da OpenAI; o Claude usa o SDK da Anthropic.
/// </summary>
public sealed record ProvedorIa(string Nome, string Modelo, string? Url, string? ApiKey, bool Habilitado)
{
    public const string Padrao = "groq";

    public bool EhAnthropic => Nome == "anthropic";

    public static ProvedorIa Resolver(IaOptions opcoes)
    {
        var nome = Limpar(opcoes.Provedor)?.ToLowerInvariant() ?? Padrao;
        var (urlPadrao, modeloPadrao, precisaChave) = nome switch
        {
            "groq" => ("https://api.groq.com/openai/v1", "openai/gpt-oss-120b", true),
            "gemini" => ("https://generativelanguage.googleapis.com/v1beta/openai", "gemini-2.5-flash", true),
            "ollama" => ("http://host.docker.internal:11434/v1", "qwen2.5:3b", false),
            "anthropic" => (null, "claude-opus-5-5", true),
            "openai" => ((string?)null, (string?)null, false),
            _ => throw new InvalidOperationException(
                $"IA_PROVEDOR desconhecido: '{nome}'. Use groq, gemini, ollama, anthropic ou openai."),
        };

        var chave = Limpar(opcoes.ApiKey);
        var url = Limpar(opcoes.Url) ?? urlPadrao;
        var modelo = Limpar(opcoes.Modelo) ?? modeloPadrao;

        var habilitado = (!precisaChave || chave is not null)
            && modelo is not null
            && (nome == "anthropic" || url is not null);

        return new ProvedorIa(nome, modelo ?? "", url, chave, habilitado);
    }

    private static string? Limpar(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

    // A chave nunca aparece em logs nem em ToString().
    public override string ToString() => $"{Nome} ({Modelo})";
}

/// <summary>Responde uma pergunta sobre os pedidos usando as funções de <see cref="FerramentasPedidos"/>.</summary>
public interface IAssistentePedidos
{
    Task<RespostaIa> ResponderAsync(string pergunta, CancellationToken cancellationToken);
}

/// <summary>O serviço de IA falhou (rede, chave inválida, limite de uso): vira 502/503 no /ask.</summary>
public sealed class IaIndisponivelException(string message, bool limiteAtingido, Exception? inner = null)
    : Exception(message, inner)
{
    public bool LimiteAtingido { get; } = limiteAtingido;
}

public sealed record RespostaIa(string Resposta, IReadOnlyList<ConsultaFeita> Consultas);

/// <summary>Uma função chamada para chegar à resposta: mostrada na tela, para dar transparência.</summary>
public sealed record ConsultaFeita(string Ferramenta, System.Text.Json.JsonElement Entrada, System.Text.Json.JsonElement Resultado);

/// <summary>Instruções de sistema, iguais para todos os provedores.</summary>
public static class PromptIa
{
    public static readonly TimeZoneInfo FusoBrasilia = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    /// <summary>Pedido de correção quando a resposta sai em inglês (modelos abertos às vezes trocam de idioma).</summary>
    public const string ReescreverEmPortugues =
        "Sua resposta saiu em inglês. Reescreva-a inteiramente em português do Brasil, com os mesmos números, " +
        "sem nenhuma palavra em inglês.";

    private static readonly HashSet<string> PalavrasEmIngles =
    [
        "the", "and", "of", "were", "was", "there", "orders", "order", "placed", "between", "today",
        "yesterday", "have", "has", "with", "from", "during", "which", "processing", "average", "total of",
    ];

    /// <summary>Heurística simples: duas ou mais palavras comuns do inglês indicam resposta (ou trecho) em inglês.</summary>
    public static bool PareceIngles(string texto)
    {
        var palavras = System.Text.RegularExpressions.Regex.Matches(texto.ToLowerInvariant(), @"[a-z]+")
            .Select(m => m.Value);
        return palavras.Where(PalavrasEmIngles.Contains).Distinct().Count() >= 2;
    }

    public static string Sistema(TimeProvider clock)
    {
        var agora = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), FusoBrasilia);
        return $"""
            Você responde perguntas sobre os pedidos da PokeShop, uma loja virtual.

            Idioma: responda SEMPRE e SOMENTE em português do Brasil, mesmo que a pergunta, os nomes
            dos campos ou os resultados das funções estejam em inglês. Nenhuma palavra em inglês na resposta.

            Todo número da resposta tem que vir das funções disponíveis: chame a função adequada antes
            de responder e não estime nem invente valores.
            Se nenhuma função responde à pergunta, diga isso e sugira o que dá para perguntar
            (quantidade de pedidos, soma de valores, tempo de processamento, resumo por status,
            produtos mais pedidos, quantas pessoas com um nome fizeram pedidos). Se a pergunta não for sobre os pedidos, explique que só responde sobre eles.

            Sobre os dados:
            - Status possíveis: Pendente (aguardando), Processando, Finalizado e Falhou (as tentativas se esgotaram).
            - Clientes são identificados só pelo nome completo: nomes iguais contam como a mesma pessoa.
            - Valores em reais. Escreva-os como R$ 1.234,56.
            - Tempos em segundos; acima de 90 s, converta para minutos.
            - Agora são {agora:yyyy-MM-dd'T'HH:mm:sszzz} (horário de Brasília). Para "hoje", "ontem" ou
              "esta semana", passe criado_desde e criado_ate em ISO 8601 com o fuso -03:00.

            Responda em uma a três frases, direto ao ponto, sem markdown.
            """;
    }
}
