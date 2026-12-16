using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Orders.Infrastructure.Persistence;

public static class MigrationExtensions
{
    /// <summary>
    /// Aplica as migrations pendentes. Só a API chama isto, ao iniciar; o worker
    /// sobe depois dela no Docker Compose e já encontra o banco atualizado.
    /// </summary>
    public static async Task AplicarMigrationsAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
