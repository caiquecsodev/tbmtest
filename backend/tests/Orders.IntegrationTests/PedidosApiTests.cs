using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Orders.Domain;

namespace Orders.IntegrationTests;

/// <summary>A API sozinha (sem worker): criação, consultas, validação e outbox.</summary>
public class PedidosApiTests(Infraestrutura infra)
{
    private readonly HttpClient _client = infra.Api.CreateClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Criar_GravaPedidoHistoricoEOutboxNaMesmaTransacao()
    {
        var resposta = await _client.PostAsJsonAsync("/orders",
            new { cliente = "Maria Silva", produto = "Notebook", valor = 3499.90m }, Ct);

        Assert.Equal(HttpStatusCode.Created, resposta.StatusCode);
        var corpo = await resposta.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = corpo.GetProperty("id").GetGuid();
        Assert.Equal($"/orders/{id}", resposta.Headers.Location?.OriginalString);
        Assert.Equal("Pendente", corpo.GetProperty("status").GetString());

        await using var db = infra.CriarDbContext();
        var pedido = await db.Orders.SingleAsync(o => o.Id == id, Ct);
        Assert.Equal(OrderStatus.Pendente, pedido.Status);
        Assert.Equal(3499.90m, pedido.Valor);

        var historico = await db.StatusHistory.Where(h => h.PedidoId == id).ToListAsync(Ct);
        Assert.Equal(OrderStatus.Pendente, Assert.Single(historico).Status);

        // Outbox: a mensagem foi gravada junto com o pedido e espera o worker publicar.
        var mensagem = await db.Outbox.SingleAsync(m => m.CorrelationId == id, Ct);
        Assert.Equal("OrderCreated", mensagem.EventType);
        Assert.Null(mensagem.PublicadoEm);
        Assert.Contains($"\"OrderId\": \"{id}\"", mensagem.Payload);
    }

    [Fact]
    public async Task Criar_DadosInvalidos_Retorna400ComErroPorCampoENaoGravaNada()
    {
        await using var db = infra.CriarDbContext();
        var antes = await db.Orders.CountAsync(Ct);

        var resposta = await _client.PostAsJsonAsync("/orders", new { cliente = " ", valor = -1 }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        var erros = (await resposta.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.True(erros.TryGetProperty("cliente", out _));
        Assert.True(erros.TryGetProperty("produto", out _));
        Assert.True(erros.TryGetProperty("valor", out _));
        Assert.Equal(antes, await db.Orders.CountAsync(Ct));
    }

    [Fact]
    public async Task Criar_JsonMalformado_Retorna400()
    {
        var resposta = await _client.PostAsync("/orders",
            new StringContent("{\"cliente\":", System.Text.Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
    }

    [Fact]
    public async Task ObterEHistorico_PedidoExistente_RetornamOsDados()
    {
        var criado = await (await _client.PostAsJsonAsync("/orders",
            new { cliente = "joão da silva", produto = "Mouse", valor = 89.50m }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = criado.GetProperty("id").GetGuid();

        var pedido = await _client.GetFromJsonAsync<JsonElement>($"/orders/{id}", Ct);
        Assert.Equal("João da Silva", pedido.GetProperty("cliente").GetString());

        var historico = await _client.GetFromJsonAsync<JsonElement[]>($"/orders/{id}/history", Ct);
        Assert.Equal("Pendente", Assert.Single(historico!).GetProperty("status").GetString());

        var lista = await _client.GetFromJsonAsync<JsonElement[]>("/orders", Ct);
        Assert.Contains(lista!, p => p.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task Listar_MaisRecentesPrimeiro()
    {
        for (var i = 0; i < 2; i++)
        {
            await _client.PostAsJsonAsync("/orders", new { cliente = i == 0 ? "Ana Souza" : "Bruno Lima", produto = "Teclado", valor = 1m }, Ct);
        }

        var lista = await _client.GetFromJsonAsync<JsonElement[]>("/orders", Ct);
        var datas = lista!.Select(p => p.GetProperty("data_criacao").GetDateTimeOffset()).ToList();

        Assert.Equal(datas.OrderByDescending(d => d), datas);
    }

    [Theory]
    [InlineData("/orders/00000000-0000-0000-0000-000000000001")]
    [InlineData("/orders/00000000-0000-0000-0000-000000000001/history")]
    [InlineData("/orders/nao-e-um-guid")]
    public async Task PedidoInexistente_Retorna404(string rota)
    {
        var resposta = await _client.GetAsync(rota, Ct);

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
    }

    [Fact]
    public async Task HealthReady_ComBancoEFilaNoAr_RetornaHealthy()
    {
        var resposta = await _client.GetAsync("/health/ready", Ct);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var corpo = await resposta.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Healthy", corpo.GetProperty("status").GetString());
    }
}
