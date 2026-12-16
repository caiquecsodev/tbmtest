using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Orders.Infrastructure.Messaging;

/// <summary>
/// Uma conexão por processo, aberta na primeira vez que alguém precisa dela.
/// Se o RabbitMQ cair depois, o próprio cliente reconecta (automatic recovery)
/// e recria canais e consumidores.
/// </summary>
public sealed class RabbitMqConnection(IOptions<RabbitMqOptions> options, ILogger<RabbitMqConnection> logger)
    : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public async Task<IConnection> GetAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true })
        {
            return _connection;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            while (_connection is not { IsOpen: true })
            {
                try
                {
                    var factory = options.Value.CreateConnectionFactory("orders-worker");
                    factory.AutomaticRecoveryEnabled = true;
                    factory.TopologyRecoveryEnabled = true;
                    _connection = await factory.CreateConnectionAsync(cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Não foi possível conectar ao RabbitMQ; nova tentativa em 5 s.");
                    await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
                }
            }

            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _lock.Dispose();
    }
}
