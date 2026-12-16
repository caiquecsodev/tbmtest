using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orders.Domain;
using Orders.Infrastructure.Messaging;
using RabbitMQ.Client;

namespace Orders.IntegrationTests;

/// <summary>API + worker + PostgreSQL + RabbitMQ: o caminho completo de um pedido.</summary>
public class ProcessamentoTests(Infraestrutura infra)
{
    private readonly HttpClient _client = infra.Api.CreateClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WorkerParado_PedidoFicaNoOutbox_EEProcessadoQuandoEleSobe()
    {
        var id = await CriarPedidoAsync("Notebook");

        // Sem worker, nada é publicado nem processado, mas também nada se perde.
        await Task.Delay(500, Ct);
        Assert.Equal(OrderStatus.Pendente, await StatusAsync(id));
        Assert.Null(await PublicadoEmAsync(id));

        using var worker = await infra.IniciarWorkerAsync();

        await EsperarStatusAsync(id, OrderStatus.Finalizado);
        Assert.NotNull(await PublicadoEmAsync(id));
        Assert.Equal(
            [OrderStatus.Pendente, OrderStatus.Processando, OrderStatus.Finalizado],
            await HistoricoAsync(id));

        await using var db = infra.CriarDbContext();
        Assert.Equal(1, await db.ProcessedMessages.CountAsync(m => m.CorrelationId == id, Ct));

        await worker.StopAsync(Ct);
    }

    [Fact]
    public async Task FalhaPersistente_TentaDeNovo_MarcaFalhouEEnviaParaDlq()
    {
        using var worker = await infra.IniciarWorkerAsync();

        var id = await CriarPedidoAsync(Infraestrutura.ProdutoQueFalha);

        // MaxRetentativas = 1 nos testes: primeira tentativa + 1 nova tentativa 5 s depois.
        await EsperarStatusAsync(id, OrderStatus.Falhou, TimeSpan.FromSeconds(30));
        Assert.Equal(
            [OrderStatus.Pendente, OrderStatus.Processando, OrderStatus.Falhou],
            await HistoricoAsync(id));

        var naDlq = await LerDaDlqAsync(id);
        Assert.Equal("OrderCreated", naDlq.Type);
        Assert.Equal(2, Convert.ToInt32(naDlq.Headers![RabbitMqTopology.HeaderTentativa]));
        Assert.Contains("Falha simulada", Encoding.UTF8.GetString((byte[])naDlq.Headers[RabbitMqTopology.HeaderErro]!));

        await worker.StopAsync(Ct);
    }

    [Fact]
    public async Task MensagemRepetidaDepoisDeFinalizado_NaoProcessaDeNovo()
    {
        using var worker = await infra.IniciarWorkerAsync();
        var id = await CriarPedidoAsync("Monitor");
        await EsperarStatusAsync(id, OrderStatus.Finalizado);

        await RepublicarAsync(id, copias: 2);
        await Task.Delay(1500, Ct);

        Assert.Equal(OrderStatus.Finalizado, await StatusAsync(id));
        Assert.Equal(3, (await HistoricoAsync(id)).Count);

        await worker.StopAsync(Ct);
    }

    [Fact]
    public async Task CopiasSimultaneasDaMesmaMensagem_ProcessamUmaVezSo()
    {
        // Worker parado: o pedido e duas cópias extras da mensagem ficam na fila juntos e o
        // worker (8 em paralelo) recebe as três ao mesmo tempo.
        var id = await CriarPedidoAsync("Cadeira");
        await RepublicarAsync(id, copias: 2);

        using var worker = await infra.IniciarWorkerAsync();
        await EsperarStatusAsync(id, OrderStatus.Finalizado);
        await Task.Delay(1000, Ct);

        Assert.Equal(
            [OrderStatus.Pendente, OrderStatus.Processando, OrderStatus.Finalizado],
            await HistoricoAsync(id));

        await using var db = infra.CriarDbContext();
        Assert.Equal(1, await db.ProcessedMessages.CountAsync(m => m.CorrelationId == id, Ct));

        await worker.StopAsync(Ct);
    }

    [Fact]
    public async Task Stream_EnviaCadaMudancaDeStatusEmTempoReal()
    {
        using var worker = await infra.IniciarWorkerAsync();

        using var stream = await _client.GetAsync("/orders/stream", HttpCompletionOption.ResponseHeadersRead, Ct);
        Assert.Equal("text/event-stream", stream.Content.Headers.ContentType?.MediaType);
        using var leitor = new StreamReader(await stream.Content.ReadAsStreamAsync(Ct));
        await LerEventoAsync(leitor, "conectado", Ct);

        var id = await CriarPedidoAsync("Webcam");

        var recebidos = new List<string>();
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        prazo.CancelAfter(TimeSpan.FromSeconds(20));
        while (!recebidos.Contains("Finalizado"))
        {
            var dados = await LerEventoAsync(leitor, "status", prazo.Token);
            var evento = JsonSerializer.Deserialize<JsonElement>(dados);
            if (evento.GetProperty("pedidoId").GetGuid() == id)
            {
                Assert.Equal("Webcam", evento.GetProperty("produto").GetString());
                recebidos.Add(evento.GetProperty("status").GetString()!);
            }
        }

        Assert.Equal(["Pendente", "Processando", "Finalizado"], recebidos);
        await worker.StopAsync(Ct);
    }

    private async Task<Guid> CriarPedidoAsync(string produto)
    {
        var resposta = await _client.PostAsJsonAsync("/orders", new { cliente = "Cliente Teste", produto, valor = 10m }, Ct);
        resposta.EnsureSuccessStatusCode();
        return (await resposta.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<OrderStatus> StatusAsync(Guid id)
    {
        await using var db = infra.CriarDbContext();
        return await db.Orders.Where(o => o.Id == id).Select(o => o.Status).SingleAsync(Ct);
    }

    private Task EsperarStatusAsync(Guid id, OrderStatus status, TimeSpan? limite = null) =>
        Esperar.AteQueAsync(() => StatusAsync(id), s => s == status, limite, $"pedido {id} em {status}");

    private async Task<List<OrderStatus>> HistoricoAsync(Guid id)
    {
        await using var db = infra.CriarDbContext();
        return await db.StatusHistory.Where(h => h.PedidoId == id).OrderBy(h => h.DataHora)
            .Select(h => h.Status).ToListAsync(Ct);
    }

    private async Task<DateTimeOffset?> PublicadoEmAsync(Guid id)
    {
        await using var db = infra.CriarDbContext();
        return await db.Outbox.Where(m => m.CorrelationId == id).Select(m => m.PublicadoEm).SingleAsync(Ct);
    }

    /// <summary>Publica de novo, na exchange principal, a mesma mensagem que está no outbox.</summary>
    private async Task RepublicarAsync(Guid id, int copias)
    {
        await using var db = infra.CriarDbContext();
        var mensagem = await db.Outbox.SingleAsync(m => m.CorrelationId == id, Ct);

        await using var conexao = await infra.ConectarRabbitMqAsync();
        await using var canal = await conexao.CreateChannelAsync(cancellationToken: Ct);
        await RabbitMqTopology.DeclararAsync(canal, Ct);

        for (var i = 0; i < copias; i++)
        {
            await canal.BasicPublishAsync(
                RabbitMqTopology.Exchange,
                RabbitMqTopology.RoutingKey,
                mandatory: false,
                new BasicProperties { MessageId = mensagem.Id.ToString(), Type = mensagem.EventType },
                Encoding.UTF8.GetBytes(mensagem.Payload),
                Ct);
        }
    }

    private async Task<IReadOnlyBasicProperties> LerDaDlqAsync(Guid id)
    {
        await using var conexao = await infra.ConectarRabbitMqAsync();
        await using var canal = await conexao.CreateChannelAsync(cancellationToken: Ct);

        return await Esperar.AteQueAsync<IReadOnlyBasicProperties?>(
            async () =>
            {
                // Lê sem confirmar; as mensagens voltam para a fila quando o canal fecha.
                while (await canal.BasicGetAsync(RabbitMqTopology.DeadLetterQueue, autoAck: false, Ct) is { } msg)
                {
                    if (msg.BasicProperties.CorrelationId == id.ToString())
                    {
                        return msg.BasicProperties;
                    }
                }

                return null;
            },
            props => props is not null,
            TimeSpan.FromSeconds(10),
            $"mensagem do pedido {id} na DLQ") ?? throw new InvalidOperationException();
    }

    /// <summary>Lê o stream SSE até o próximo evento do tipo pedido e devolve o campo data.</summary>
    private static async Task<string> LerEventoAsync(StreamReader leitor, string tipo, CancellationToken cancellationToken = default)
    {
        string? evento = null;
        string? dados = null;
        while (await leitor.ReadLineAsync(cancellationToken) is { } linha)
        {
            if (linha.StartsWith("event: ", StringComparison.Ordinal))
            {
                evento = linha["event: ".Length..];
            }
            else if (linha.StartsWith("data: ", StringComparison.Ordinal))
            {
                dados = linha["data: ".Length..];
            }
            else if (linha.Length == 0 && evento is not null)
            {
                if (evento == tipo)
                {
                    return dados ?? string.Empty;
                }

                evento = dados = null;
            }
        }

        throw new EndOfStreamException("O stream terminou antes do evento esperado.");
    }
}
