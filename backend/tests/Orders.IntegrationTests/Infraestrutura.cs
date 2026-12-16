extern alias worker;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orders.Infrastructure;
using Orders.Infrastructure.Messaging;
using Orders.Infrastructure.Persistence;
using worker::Orders.Worker;
using RabbitMQ.Client;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

[assembly: AssemblyFixture(typeof(Orders.IntegrationTests.Infraestrutura))]

namespace Orders.IntegrationTests;

/// <summary>
/// PostgreSQL e RabbitMQ reais em containers descartáveis, criados uma vez para todos os
/// testes e apagados no fim. A API roda em memória (WebApplicationFactory); o worker sobe
/// sob demanda em cada teste, com <see cref="IniciarWorkerAsync"/>.
/// Os testes rodam um de cada vez (xunit.runner.json): um worker de um teste não deve
/// consumir as mensagens de outro.
/// </summary>
public sealed class Infraestrutura : IAsyncLifetime
{
    public const string ProdutoQueFalha = "Produto quebrado";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .Build();

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4-management-alpine")
        .WithUsername("pedidos")
        .WithPassword("pedidos")
        .Build();

    private WebApplicationFactory<Program>? _api;

    public WebApplicationFactory<Program> Api => _api ?? throw new InvalidOperationException("Infraestrutura não iniciada.");

    public string ConnectionString => _postgres.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _rabbitMq.StartAsync());

        // A API lê a configuração no Program, antes de a factory aplicar sobrescritas;
        // variáveis de ambiente chegam a tempo.
        foreach (var (chave, valor) in Configuracao())
        {
            Environment.SetEnvironmentVariable(chave.Replace(":", "__"), valor);
        }

        _api = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Warning)));

        // Sob a WebApplicationFactory, o Program para logo depois do Build(), então as
        // migrations (que a API aplica ao iniciar) rodam aqui.
        await _api.Services.AplicarMigrationsAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _rabbitMq.DisposeAsync().AsTask());
    }

    /// <summary>Sobe o worker (publicador do outbox + consumidor) com processamento rápido.</summary>
    public async Task<IHost> IniciarWorkerAsync()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = "Testing",
            DisableDefaults = true,
        });

        builder.Configuration.AddInMemoryCollection(Configuracao());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Processamento:TempoProcessamento"] = "00:00:00.300",
            ["Processamento:MaxRetentativas"] = "1",
            ["Processamento:IntervaloOutbox"] = "00:00:00.100",
            ["Processamento:ProdutoQueFalha"] = ProdutoQueFalha,
        });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddOrderProcessing(builder.Configuration);

        var host = builder.Build();
        await host.StartAsync();
        return host;
    }

    public OrdersDbContext CriarDbContext() =>
        new(new DbContextOptionsBuilder<OrdersDbContext>().UseNpgsql(ConnectionString).Options);

    public async Task<IConnection> ConectarRabbitMqAsync()
    {
        var factory = new ConnectionFactory
        {
            HostName = _rabbitMq.Hostname,
            Port = _rabbitMq.GetMappedPublicPort(5672),
            UserName = "pedidos",
            Password = "pedidos",
        };
        return await factory.CreateConnectionAsync();
    }

    private Dictionary<string, string?> Configuracao() => new()
    {
        ["ConnectionStrings:Default"] = ConnectionString,
        [$"{RabbitMqOptions.SectionName}:Host"] = _rabbitMq.Hostname,
        [$"{RabbitMqOptions.SectionName}:Port"] = _rabbitMq.GetMappedPublicPort(5672).ToString(),
        [$"{RabbitMqOptions.SectionName}:Username"] = "pedidos",
        [$"{RabbitMqOptions.SectionName}:Password"] = "pedidos",
    };
}
