using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Orders.Infrastructure.Messaging;

namespace Orders.Infrastructure.HealthChecks;

/// <summary>
/// Saudável quando é possível abrir uma conexão com o RabbitMQ.
/// Abre e fecha uma conexão curta a cada verificação: simples e suficiente
/// para o intervalo de alguns segundos usado pelo Docker Compose.
/// </summary>
public sealed class RabbitMqHealthCheck(IOptions<RabbitMqOptions> options) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var factory = options.Value.CreateConnectionFactory("orders-healthcheck");
            using var connection = await factory.CreateConnectionAsync(cancellationToken);

            return connection.IsOpen
                ? HealthCheckResult.Healthy("RabbitMQ respondendo.")
                : new HealthCheckResult(context.Registration.FailureStatus, "Conexão com o RabbitMQ não abriu.");
        }
        catch (Exception ex)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "RabbitMQ indisponível.", ex);
        }
    }
}
