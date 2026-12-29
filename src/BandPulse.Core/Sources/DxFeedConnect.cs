using System.Net;
using System.Net.Sockets;

namespace BandPulse.Sources;

/// <summary>
/// Opens a DX telnet session. Some hosts publish an address that accepts TCP
/// and then closes before the login prompt, so each resolved address is tried.
/// </summary>
public static class DxFeedConnect
{
    public static async Task<DxFeedSession> OpenAsync(string host, int port, CancellationToken cancellationToken)
    {
        IPAddress[] addresses = IPAddress.TryParse(host, out var parsed)
            ? [parsed]
            : await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        var endpoints = addresses.Select(address => new IPEndPoint(address, port)).ToList();
        return await OpenAsync(endpoints, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<DxFeedSession> OpenAsync(IReadOnlyList<IPEndPoint> endpoints, CancellationToken cancellationToken)
    {
        Exception? last = null;
        foreach (var endpoint in endpoints)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TcpClient? client = null;
            try
            {
                client = new TcpClient(endpoint.AddressFamily);
                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                connectCts.CancelAfter(TimeSpan.FromSeconds(8));
                await client.ConnectAsync(endpoint.Address, endpoint.Port, connectCts.Token).ConfigureAwait(false);

                var stream = client.GetStream();
                var buffer = new byte[256];
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                readCts.CancelAfter(TimeSpan.FromSeconds(3));
                int read;
                try
                {
                    read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), readCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return new DxFeedSession(client, []);
                }

                if (read == 0)
                {
                    client.Dispose();
                    client = null;
                    last = new IOException("DX feed closed");
                    continue;
                }

                var prefetch = new byte[read];
                Buffer.BlockCopy(buffer, 0, prefetch, 0, read);
                return new DxFeedSession(client, prefetch);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                client?.Dispose();
                throw;
            }
            catch (Exception ex)
            {
                client?.Dispose();
                last = ex is OperationCanceledException ? new TimeoutException("DX feed connect timed out") : ex;
            }
        }

        throw last ?? new IOException("DX feed closed");
    }
}

public sealed class DxFeedSession : IDisposable
{
    public DxFeedSession(TcpClient client, byte[] prefetch)
    {
        Client = client;
        Prefetch = prefetch;
    }

    public TcpClient Client { get; }
    public byte[] Prefetch { get; }

    public void Dispose() => Client.Dispose();
}