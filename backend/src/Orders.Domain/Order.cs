namespace Orders.Domain;

/// <summary>
/// Pedido feito na loja. Nasce Pendente e só muda de status pelas transições
/// permitidas em <see cref="MudarStatus"/>; cada mudança vira uma entrada no histórico.
/// </summary>
public sealed class Order
{
    public const int TamanhoMaximoTexto = 200;

    // numeric(12,2) no banco: até 9.999.999.999,99.
    public const decimal ValorMaximo = 9_999_999_999.99m;

    private readonly List<StatusHistoryEntry> _historico = [];

    private Order() { } // usado pelo EF Core

    public Guid Id { get; private set; }
    public string Cliente { get; private set; } = string.Empty;
    public string Produto { get; private set; } = string.Empty;
    public decimal Valor { get; private set; }
    public OrderStatus Status { get; private set; }
    public DateTimeOffset DataCriacao { get; private set; }
    public IReadOnlyList<StatusHistoryEntry> Historico => _historico;

    /// <summary>
    /// Valida os dados de um novo pedido. Retorna os erros por campo (vazio quando está tudo certo),
    /// no formato que a API devolve ao cliente.
    /// </summary>
    public static Dictionary<string, string[]> Validar(string? cliente, string? produto, decimal? valor)
    {
        var erros = new Dictionary<string, string[]>();

        if (NomeCliente.Validar(cliente) is { } erroCliente)
        {
            erros["cliente"] = [erroCliente];
        }

        ValidarTexto(erros, "produto", "O produto", produto);

        if (valor is null)
        {
            erros["valor"] = ["O valor é obrigatório."];
        }
        else if (valor <= 0)
        {
            erros["valor"] = ["O valor deve ser maior que zero."];
        }
        else if (valor > ValorMaximo)
        {
            erros["valor"] = ["O valor deve ser no máximo 9.999.999.999,99."];
        }
        else if (decimal.Round(valor.Value, 2) != valor)
        {
            erros["valor"] = ["O valor deve ter no máximo duas casas decimais."];
        }

        return erros;
    }

    public static Order Criar(string cliente, string produto, decimal valor, DateTimeOffset agora)
    {
        var erros = Validar(cliente, produto, valor);
        if (erros.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", erros.Values.SelectMany(e => e)));
        }

        agora = ParaUtcEmMicrossegundos(agora);
        var order = new Order
        {
            Id = Guid.CreateVersion7(agora),
            Cliente = NomeCliente.Normalizar(cliente),
            Produto = produto.Trim(),
            Valor = valor,
            Status = OrderStatus.Pendente,
            DataCriacao = agora,
        };
        order._historico.Add(new StatusHistoryEntry(order.Id, OrderStatus.Pendente, agora));
        return order;
    }

    /// <summary>
    /// Muda o status e registra a mudança no histórico.
    /// Transições permitidas: Pendente → Processando → Finalizado; Falhou a partir de
    /// Pendente ou Processando, quando as tentativas de processamento se esgotam.
    /// </summary>
    public void MudarStatus(OrderStatus novoStatus, DateTimeOffset agora)
    {
        if (!TransicaoPermitida(Status, novoStatus))
        {
            throw new InvalidOperationException($"Transição de status inválida: {Status} → {novoStatus}.");
        }

        Status = novoStatus;
        _historico.Add(new StatusHistoryEntry(Id, novoStatus, ParaUtcEmMicrossegundos(agora)));
    }

    public static bool TransicaoPermitida(OrderStatus de, OrderStatus para) => (de, para) switch
    {
        (OrderStatus.Pendente, OrderStatus.Processando) => true,
        (OrderStatus.Processando, OrderStatus.Finalizado) => true,
        (OrderStatus.Pendente, OrderStatus.Falhou) => true,
        (OrderStatus.Processando, OrderStatus.Falhou) => true,
        _ => false,
    };

    // O PostgreSQL guarda microssegundos; o .NET tem décimos de microssegundo.
    // Cortar aqui faz a resposta do POST bater com o que o GET lê do banco.
    private static DateTimeOffset ParaUtcEmMicrossegundos(DateTimeOffset data)
    {
        var ticks = data.UtcTicks;
        return new DateTimeOffset(ticks - ticks % 10, TimeSpan.Zero);
    }

    private static void ValidarTexto(Dictionary<string, string[]> erros, string campo, string nome, string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
        {
            erros[campo] = [$"{nome} é obrigatório."];
        }
        else if (valor.Trim().Length > TamanhoMaximoTexto)
        {
            erros[campo] = [$"{nome} deve ter no máximo {TamanhoMaximoTexto} caracteres."];
        }
    }
}
