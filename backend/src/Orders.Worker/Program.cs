using Orders.Infrastructure;
using Orders.Infrastructure.HealthChecks;
using Orders.Infrastructure.Observability;
using Orders.Worker;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddObservabilidade(builder.Configuration, "orders-worker");

// Dois trabalhos em segundo plano: publicar o outbox no RabbitMQ e consumir os pedidos criados.
builder.Services.AddOrderProcessing(builder.Configuration);

var app = builder.Build();

app.MapHealthEndpoints();

app.Run();
