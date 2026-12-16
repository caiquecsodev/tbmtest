using Orders.Infrastructure.Messaging;
using Orders.Worker.Outbox;
using Orders.Worker.Processing;

namespace Orders.Worker;

public static class WorkerServiceCollectionExtensions
{
    /// <summary>
    /// Tudo o que o worker faz: publicar o outbox no RabbitMQ e consumir os pedidos criados.
    /// Usado pelo Program e pelos testes de integração, que sobem o worker de verdade.
    /// </summary>
    public static IServiceCollection AddOrderProcessing(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddRabbitMqMessaging();

        services.AddOptions<ProcessamentoOptions>()
            .Bind(configuration.GetSection(ProcessamentoOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<OrderProcessor>();
        services.AddHostedService<OutboxPublisherService>();
        services.AddHostedService<OrderCreatedConsumer>();

        return services;
    }
}
