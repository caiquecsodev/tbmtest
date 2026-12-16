using System.Collections.Concurrent;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Orders.Api.RealTime;

/// <summary>
/// Distribui as mudanças de status para todas as telas conectadas em /orders/stream.
/// Cada conexão tem sua própria fila em memória; uma tela lenta perde os eventos mais
/// antigos (e recupera o estado na próxima consulta), sem atrasar as outras.
/// </summary>
public sealed class OrderStatusBroadcaster
{
    public const string EventoStatus = "status";
    public const string EventoResincronizar = "resincronizar";

    // Mantém a conexão viva em proxies que fecham conexões ociosas.
    private static readonly TimeSpan IntervaloHeartbeat = TimeSpan.FromSeconds(15);

    private readonly ConcurrentDictionary<Guid, Channel<SseItem<string>>> _assinantes = new();

    /// <summary>Uma mudança de status, já em JSON (montado pelo trigger do PostgreSQL).</summary>
    public void PublicarStatus(string json) => Publicar(new SseItem<string>(json, EventoStatus));

    /// <summary>Avisa que eventos podem ter se perdido: as telas devem recarregar os dados.</summary>
    public void PedirResincronizacao() => Publicar(new SseItem<string>("{}", EventoResincronizar));

    public async IAsyncEnumerable<SseItem<string>> AssinarAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var canal = Channel.CreateBounded<SseItem<string>>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        var id = Guid.NewGuid();
        _assinantes[id] = canal;

        try
        {
            // Primeiro evento: confirma a conexão e diz ao navegador para reconectar em 3 s se ela cair.
            yield return new SseItem<string>("{}", "conectado") { ReconnectionInterval = TimeSpan.FromSeconds(3) };

            while (!cancellationToken.IsCancellationRequested)
            {
                if (!await EsperarEventoAsync(canal.Reader, cancellationToken))
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        yield break;
                    }

                    yield return new SseItem<string>("{}", "ping");
                    continue;
                }

                while (canal.Reader.TryRead(out var item))
                {
                    yield return item;
                }
            }
        }
        finally
        {
            _assinantes.TryRemove(id, out _);
        }
    }

    private void Publicar(SseItem<string> item)
    {
        foreach (var canal in _assinantes.Values)
        {
            canal.Writer.TryWrite(item);
        }
    }

    private static async Task<bool> EsperarEventoAsync(ChannelReader<SseItem<string>> reader, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(IntervaloHeartbeat);
        try
        {
            return await reader.WaitToReadAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
