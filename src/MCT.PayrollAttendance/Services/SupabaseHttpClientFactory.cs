using System.Net;
using System.Net.Sockets;

namespace MCT.PayrollAttendance.Services;

/// <summary>
/// Provides HttpClient instances backed by a shared SocketsHttpHandler that prefers IPv4
/// before IPv6 to avoid long connection hangs on networks with broken IPv6 routing.
/// </summary>
internal static class SupabaseHttpClientFactory
{
    private static readonly SocketsHttpHandler SharedHandler = new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = ConnectPreferringIpv4Async
    };

    public static HttpClient CreateClient(int timeoutMs)
    {
        return new HttpClient(SharedHandler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromMilliseconds(timeoutMs)
        };
    }

    internal static IReadOnlyList<IPAddress> OrderAddressesPreferringIpv4(IReadOnlyList<IPAddress> addresses)
    {
        if (addresses.Count <= 1)
        {
            return addresses;
        }

        var ordered = new List<IPAddress>(addresses.Count);
        foreach (IPAddress address in addresses)
        {
            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                ordered.Add(address);
            }
        }

        foreach (IPAddress address in addresses)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork)
            {
                ordered.Add(address);
            }
        }

        return ordered;
    }

    private static async ValueTask<Stream> ConnectPreferringIpv4Async(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        string host = context.DnsEndPoint.Host;
        int port = context.DnsEndPoint.Port;

        IReadOnlyList<IPAddress> addresses = IPAddress.TryParse(host, out IPAddress? literal)
            ? [literal]
            : OrderAddressesPreferringIpv4(await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false));

        if (addresses.Count == 0)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        Exception? lastException = null;
        foreach (IPAddress address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true
            };

            try
            {
                await socket.ConnectAsync(address, port, cancellationToken).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                socket.Dispose();
                lastException = ex;
            }
        }

        throw lastException ?? new SocketException((int)SocketError.NotConnected);
    }
}
