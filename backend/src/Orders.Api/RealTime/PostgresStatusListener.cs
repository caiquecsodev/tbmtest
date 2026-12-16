using Npgsql;

namespace Orders.Api.RealTime;

/// <summary>
/// Escuta o canal pedidos_status do PostgreSQL (LISTEN). Um trigger na tabela historico_status
/// faz NOTIFY a cada mudança de status, seja ela feita pela API ou pelo worker, e o aviso só
/// sai quando a transação é confirmada. Assim a API fica sabendo do que o worker fez sem
/// falar com ele nem com o RabbitMQ.
/// </summary>
public sealed class PostgresStatusListener(
    NpgsqlDataSource dataSource,
    OrderStatusBroadcaster broadcaster,
    ILogger<PostgresStatusListener> logger) : BackgroundService
{
    public const string Canal = "pedidos_status";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var primeiraConexao = true;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await dataSource.OpenConnectionAsync(stoppingToken);
                connection.Notification += (_, e) => broadcaster.PublicarStatus(e.Payload);

                await using (var listen = new NpgsqlCommand($"LISTEN {Canal}", connection))
                {
                    await listen.ExecuteNonQueryAsync(stoppingToken);
                }

                logger.LogInformation("Escutando mudanças de status no canal {Canal}.", Canal);

                // Enquanto a conexão esteve caída, avisos podem ter se perdido.
                if (!primeiraConexao)
                {
                    broadcaster.PedirResincronizacao();
                }

                primeiraConexao = false;

                while (!stoppingToken.IsCancellationRequested)
                {
                    // Sem aviso em 30 s, confere se a conexão continua viva.
                    if (!await connection.WaitAsync(TimeSpan.FromSeconds(30), stoppingToken))
                    {
                        await using var ping = new NpgsqlCommand("SELECT 1", connection);
                        await ping.ExecuteNonQueryAsync(stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Conexão de escuta com o PostgreSQL caiu; nova tentativa em 3 s.");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
