using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orders.Domain;
using Orders.Infrastructure.Persistence;

namespace Orders.Api.Ia;

/// <summary>
/// As funções que a LLM pode chamar para responder perguntas sobre os pedidos.
/// Todas são só de leitura e calculam os números aqui, com EF Core: a LLM escolhe a função
/// e os filtros, mas nunca escreve SQL nem produz números por conta própria.
/// </summary>
public sealed class FerramentasPedidos(OrdersDbContext db)
{
    /// <summary>Nome, descrição e parâmetros (JSON Schema) de cada função, no formato que as APIs de LLM esperam.</summary>
    public static readonly IReadOnlyList<DefinicaoFerramenta> Definicoes =
    [
        new("contar_pedidos",
            "Conta quantos pedidos existem, com filtros opcionais de status, produto e período de criação.",
            FiltrosPadrao()),
        new("somar_valores",
            "Soma o valor (em reais) dos pedidos, com filtros opcionais. Devolve também a quantidade e o valor médio.",
            FiltrosPadrao()),
        new("tempo_medio_processamento",
            "Tempo de processamento dos pedidos Finalizados: média, mínimo e máximo, em segundos, entre entrar em " +
            "Processando e chegar a Finalizado; e a média do tempo total, da criação até Finalizado.",
            FiltrosPadrao(incluirStatus: false)),
        new("resumo_por_status",
            "Quantidade e soma de valor dos pedidos agrupados por status (Pendente, Processando, Finalizado, Falhou).",
            FiltrosPadrao(incluirStatus: false)),
        new("produtos_mais_pedidos",
            "Produtos com mais pedidos, com quantidade e soma de valor de cada um.",
            new Dictionary<string, object>(FiltrosPadrao())
            {
                ["limite"] = new { type = "integer", minimum = 1, maximum = 20, description = "Quantos produtos listar (padrão 5)." },
            }),
        new("clientes_por_nome",
            "Quantas pessoas diferentes com um nome fizeram pedidos (ex.: \"quantas Marias compraram?\"). " +
            "Procura o nome como palavra inteira no nome do cliente, sem diferenciar maiúsculas nem acentos; " +
            "com mais de uma palavra, todas precisam aparecer. Clientes são identificados pelo nome completo. " +
            "Devolve a quantidade de pessoas, de pedidos, a soma de valor e a lista de clientes encontrados.",
            new Dictionary<string, object>(FiltrosPadrao())
            {
                ["nome"] = new { type = "string", description = "Obrigatório. Nome (ou nome e sobrenome) a procurar, ex.: Maria." },
            }),
    ];

    /// <summary>Máximo de clientes listados na resposta de clientes_por_nome (a contagem considera todos).</summary>
    public const int MaxClientesListados = 20;

    /// <summary>Serialização dos resultados enviados à LLM (acentos sem escape).</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Executa a função pedida pela LLM e registra a consulta. Entrada inválida não lança:
    /// volta como texto de erro, para a LLM corrigir e tentar de novo.
    /// </summary>
    public async Task<(string Conteudo, bool Erro)> ExecutarParaLlmAsync(
        string nome,
        IReadOnlyDictionary<string, JsonElement> entrada,
        List<ConsultaFeita> consultas,
        CancellationToken ct)
    {
        try
        {
            var resultado = JsonSerializer.SerializeToElement(await ExecutarAsync(nome, entrada, ct), Json);
            consultas.Add(new ConsultaFeita(nome, JsonSerializer.SerializeToElement(entrada, Json), resultado));
            return (resultado.GetRawText(), false);
        }
        catch (FerramentaInvalidaException ex)
        {
            return (ex.Message, true);
        }
    }

    public async Task<object> ExecutarAsync(string nome, IReadOnlyDictionary<string, JsonElement> entrada, CancellationToken ct)
    {
        var filtros = Filtros.Ler(entrada);
        var pedidos = filtros.Aplicar(db.Orders.AsNoTracking());

        switch (nome)
        {
            case "contar_pedidos":
                return new { total = await pedidos.CountAsync(ct), filtros = filtros.Descrever() };

            case "somar_valores":
            {
                var quantidade = await pedidos.CountAsync(ct);
                var soma = await pedidos.SumAsync(p => (decimal?)p.Valor, ct) ?? 0m;
                return new
                {
                    quantidade,
                    soma_reais = soma,
                    media_reais = quantidade > 0 ? Math.Round(soma / quantidade, 2) : 0m,
                    filtros = filtros.Descrever(),
                };
            }

            case "tempo_medio_processamento":
                return await TempoDeProcessamentoAsync(pedidos, filtros, ct);

            case "resumo_por_status":
            {
                var grupos = await pedidos
                    .GroupBy(p => p.Status)
                    .Select(g => new { status = g.Key, quantidade = g.Count(), soma_reais = g.Sum(p => p.Valor) })
                    .ToListAsync(ct);
                return new
                {
                    por_status = Enum.GetValues<OrderStatus>().Select(s => new
                    {
                        status = s.ToString(),
                        quantidade = grupos.FirstOrDefault(g => g.status == s)?.quantidade ?? 0,
                        soma_reais = grupos.FirstOrDefault(g => g.status == s)?.soma_reais ?? 0m,
                    }),
                    filtros = filtros.Descrever(),
                };
            }

            case "produtos_mais_pedidos":
            {
                var limite = entrada.TryGetValue("limite", out var l) && l.ValueKind == JsonValueKind.Number
                    ? Math.Clamp(l.GetInt32(), 1, 20)
                    : 5;
                var produtos = await pedidos
                    .GroupBy(p => p.Produto)
                    .Select(g => new { produto = g.Key, quantidade = g.Count(), soma_reais = g.Sum(p => p.Valor) })
                    .OrderByDescending(g => g.quantidade).ThenByDescending(g => g.soma_reais)
                    .Take(limite)
                    .ToListAsync(ct);
                return new { produtos, filtros = filtros.Descrever() };
            }

            case "clientes_por_nome":
                return await ClientesPorNomeAsync(pedidos, filtros, entrada, ct);

            default:
                throw new FerramentaInvalidaException($"Função desconhecida: {nome}.");
        }
    }

    private static async Task<object> ClientesPorNomeAsync(
        IQueryable<Order> pedidos, Filtros filtros, IReadOnlyDictionary<string, JsonElement> entrada, CancellationToken ct)
    {
        var procurado = entrada.TryGetValue("nome", out var n) && n.ValueKind == JsonValueKind.String
            ? n.GetString()?.Trim()
            : null;
        var palavras = Palavras(procurado ?? "");
        if (palavras.Length == 0)
        {
            throw new FerramentaInvalidaException("Informe o parâmetro nome, por exemplo: {\"nome\": \"Maria\"}.");
        }

        // Agrupa por cliente no banco e compara no C#: o PostgreSQL não ignora acentos sem a extensão unaccent.
        var porCliente = await pedidos
            .GroupBy(p => p.Cliente)
            .Select(g => new { cliente = g.Key, pedidos = g.Count(), soma_reais = g.Sum(p => p.Valor) })
            .ToListAsync(ct);

        var encontrados = porCliente
            .Where(c => Palavras(c.cliente) is var doCliente && palavras.All(doCliente.Contains))
            .OrderByDescending(c => c.pedidos).ThenBy(c => c.cliente, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new
        {
            nome_procurado = procurado,
            pessoas = encontrados.Count,
            pedidos = encontrados.Sum(c => c.pedidos),
            soma_reais = encontrados.Sum(c => c.soma_reais),
            clientes = encontrados.Take(MaxClientesListados),
            filtros = filtros.Descrever(),
        };
    }

    /// <summary>Palavras do nome em minúsculas e sem acento: "João da Silva" → [joao, da, silva].</summary>
    private static string[] Palavras(string texto) =>
        Acentos.Remover(texto.ToLowerInvariant()).Split([' ', '-', '\'', '’'], StringSplitOptions.RemoveEmptyEntries);

    private async Task<object> TempoDeProcessamentoAsync(IQueryable<Order> pedidos, Filtros filtros, CancellationToken ct)
    {
        var tempos = await pedidos
            .Where(p => p.Status == OrderStatus.Finalizado)
            .Select(p => new
            {
                p.DataCriacao,
                Inicio = db.StatusHistory.Where(h => h.PedidoId == p.Id && h.Status == OrderStatus.Processando)
                    .Select(h => (DateTimeOffset?)h.DataHora).Min(),
                Fim = db.StatusHistory.Where(h => h.PedidoId == p.Id && h.Status == OrderStatus.Finalizado)
                    .Select(h => (DateTimeOffset?)h.DataHora).Min(),
            })
            .ToListAsync(ct);

        var validos = tempos.Where(t => t.Inicio is not null && t.Fim is not null).ToList();
        if (validos.Count == 0)
        {
            return new { pedidos_finalizados = 0, mensagem = "Nenhum pedido finalizado com esses filtros.", filtros = filtros.Descrever() };
        }

        var processamento = validos.Select(t => (t.Fim!.Value - t.Inicio!.Value).TotalSeconds).ToList();
        var total = validos.Select(t => (t.Fim!.Value - t.DataCriacao).TotalSeconds).ToList();

        return new
        {
            pedidos_finalizados = validos.Count,
            processamento_medio_segundos = Math.Round(processamento.Average(), 2),
            processamento_minimo_segundos = Math.Round(processamento.Min(), 2),
            processamento_maximo_segundos = Math.Round(processamento.Max(), 2),
            criacao_ate_finalizado_medio_segundos = Math.Round(total.Average(), 2),
            filtros = filtros.Descrever(),
        };
    }

    private static Dictionary<string, object> FiltrosPadrao(bool incluirStatus = true)
    {
        var propriedades = new Dictionary<string, object>
        {
            ["produto"] = new { type = "string", description = "Parte do nome do produto (sem diferenciar maiúsculas)." },
            ["criado_desde"] = new { type = "string", format = "date-time", description = "Só pedidos criados a partir deste instante (ISO 8601 com fuso, ex.: 2026-12-15T00:00:00-03:00)." },
            ["criado_ate"] = new { type = "string", format = "date-time", description = "Só pedidos criados antes deste instante (ISO 8601 com fuso)." },
        };
        if (incluirStatus)
        {
            propriedades["status"] = new
            {
                type = "string",
                @enum = Enum.GetNames<OrderStatus>(),
                description = "Só pedidos neste status.",
            };
        }

        return propriedades;
    }

    /// <summary>Filtros comuns, lidos e validados a partir da entrada que a LLM mandou.</summary>
    private sealed record Filtros(OrderStatus? Status, string? Produto, DateTimeOffset? Desde, DateTimeOffset? Ate)
    {
        public static Filtros Ler(IReadOnlyDictionary<string, JsonElement> entrada)
        {
            OrderStatus? status = null;
            if (Texto(entrada, "status") is { } s)
            {
                status = Enum.TryParse<OrderStatus>(s, ignoreCase: true, out var v)
                    ? v
                    : throw new FerramentaInvalidaException($"Status inválido: {s}. Use Pendente, Processando, Finalizado ou Falhou.");
            }

            return new Filtros(status, Texto(entrada, "produto"), Data(entrada, "criado_desde"), Data(entrada, "criado_ate"));
        }

        public IQueryable<Order> Aplicar(IQueryable<Order> consulta)
        {
            if (Status is { } status) consulta = consulta.Where(p => p.Status == status);
            if (Produto is { } produto) consulta = consulta.Where(p => EF.Functions.ILike(p.Produto, $"%{produto}%"));
            if (Desde is { } desde) consulta = consulta.Where(p => p.DataCriacao >= desde);
            if (Ate is { } ate) consulta = consulta.Where(p => p.DataCriacao < ate);
            return consulta;
        }

        /// <summary>Repete os filtros na resposta, para a LLM (e a tela) saberem o que foi contado.</summary>
        public object Descrever() => new
        {
            status = Status?.ToString(),
            produto = Produto,
            criado_desde = Brasilia(Desde),
            criado_ate = Brasilia(Ate),
        };

        /// <summary>Datas devolvidas no horário de Brasília, o mesmo da pergunta, para a LLM não confundir com UTC.</summary>
        private static string? Brasilia(DateTimeOffset? data) => data is { } d
            ? TimeZoneInfo.ConvertTime(d, PromptIa.FusoBrasilia).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)
            : null;

        private static string? Texto(IReadOnlyDictionary<string, JsonElement> entrada, string chave) =>
            entrada.TryGetValue(chave, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
                ? v.GetString()!.Trim()
                : null;

        private static DateTimeOffset? Data(IReadOnlyDictionary<string, JsonElement> entrada, string chave) =>
            Texto(entrada, chave) is not { } texto
                ? null
                : DateTimeOffset.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var data)
                    ? data.ToUniversalTime()
                    : throw new FerramentaInvalidaException($"Data inválida em {chave}: {texto}. Use ISO 8601.");
    }
}

public sealed record DefinicaoFerramenta(string Nome, string Descricao, IReadOnlyDictionary<string, object> Parametros);

/// <summary>Entrada inválida vinda da LLM: vira um tool_result de erro para ela corrigir.</summary>
public sealed class FerramentaInvalidaException(string message) : Exception(message);
