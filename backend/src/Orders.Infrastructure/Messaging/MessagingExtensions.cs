using Microsoft.Extensions.DependencyInjection;

namespace Orders.Infrastructure.Messaging;

public static class MessagingExtensions
{
    /// <summary>
    /// Conexão e publicador do RabbitMQ. Só o worker usa: a API não fala com a fila,
    /// ela grava a mensagem no outbox e o worker publica.
    /// </summary>
    public static IServiceCollection AddRabbitMqMessaging(this IServiceCollection services)
    {
        services.AddSingleton<RabbitMqConnection>();
        services.AddSingleton<RabbitMqPublisher>();
        return services;
    }
}
