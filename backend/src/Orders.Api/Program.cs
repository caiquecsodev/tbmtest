using System.Text.Json;
using System.Text.Json.Serialization;
using Orders.Api.Ia;
using Orders.Api.Orders;
using Orders.Api.RealTime;
using Orders.Infrastructure;
using Orders.Infrastructure.HealthChecks;
using Orders.Infrastructure.Observability;
using Orders.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddObservabilidade(builder.Configuration, "orders-api");

// Módulo de IA: perguntas em linguagem natural (POST /ask). Desligado sem ANTHROPIC_API_KEY.
builder.Services.AddModuloIa(builder.Configuration);

// Tempo real: escuta as mudanças de status no PostgreSQL e repassa para /orders/stream.
builder.Services.AddSingleton<OrderStatusBroadcaster>();
builder.Services.AddHostedService<PostgresStatusListener>();

// O frontend roda em outra origem (outra porta) e chama a API direto do navegador.
var origens = builder.Configuration.GetSection("Cors:Origens").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.WithOrigins(origens).AllowAnyHeader().AllowAnyMethod()));

// Erros (JSON inválido, exceções, 404 de rota) respondem no formato Problem Details.
builder.Services.AddProblemDetails();

// JSON no padrão do desafio: campos em snake_case (data_criacao) e status como texto ("Pendente").
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var app = builder.Build();

app.UseExceptionHandler(new ExceptionHandlerOptions
{
    // Em Development, JSON malformado chega aqui como exceção; continua sendo 400, não 500.
    StatusCodeSelector = ex => ex is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError,
});
app.UseStatusCodePages();
app.UseCors();

app.MapHealthEndpoints();
app.MapOrderEndpoints();
app.MapIaEndpoints();

// As migrations rodam antes de a API aceitar requisições, então /health/ready
// só responde depois que o banco está no esquema certo.
await app.Services.AplicarMigrationsAsync();

await app.RunAsync();

// Exposto para os testes de integração (WebApplicationFactory<Program>).
public partial class Program;
