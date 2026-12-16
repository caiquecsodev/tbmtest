using RabbitMQ.Client;

namespace Orders.Infrastructure.Messaging;

/// <summary>
/// Publica com confirmação do broker (publisher confirms): o método só retorna depois que
/// o RabbitMQ gravou a mensagem, e lança exceção se ela foi recusada ou não tinha fila de destino.
/// Um único canal, usado por uma publicação de cada vez.
/// </summary>
public sealed class RabbitMqPublisher(RabbitMqConnection connection) : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IChannel? _channel;

    public async Task PublishAsync(
        string exchange,
        string routingKey,
        BasicProperties properties,
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var channel = await GetChannelAsync(cancellationToken);
            try
            {
                await channel.BasicPublishAsync(exchange, routingKey, mandatory: true, properties, body, cancellationToken);
            }
            catch
            {
                // Canal com erro não é reaproveitado: a próxima publicação abre outro.
                await DescartarCanalAsync();
                throw;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<IChannel> GetChannelAsync(CancellationToken cancellationToken)
    {
        if (_channel is { IsOpen: true })
        {
            return _channel;
        }

        await DescartarCanalAsync();
        var conn = await connection.GetAsync(cancellationToken);
        var channel = await conn.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        await RabbitMqTopology.DeclararAsync(channel, cancellationToken);
        return _channel = channel;
    }

    private async Task DescartarCanalAsync()
    {
        if (_channel is null)
        {
            return;
        }

        try
        {
            await _channel.DisposeAsync();
        }
        catch
        {
            // O canal já estava quebrado; nada a fazer.
        }

        _channel = null;
    }

    public async ValueTask DisposeAsync()
    {
        await DescartarCanalAsync();
        _lock.Dispose();
    }
}
