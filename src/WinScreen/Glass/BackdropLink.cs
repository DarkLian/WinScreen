using System.Net;
using System.Net.Sockets;

namespace WinScreen.Glass;

// The one place outside Updates/ that goes online (INV-12): a picture the person gave Glass as a link is fetched from
// that address, and nothing is sent but the request for it. A video link is opened by Windows' own player.
internal static class BackdropLink
{
    private const long Largest = 64L * 1024 * 1024;
    private const int MostRedirects = 5;

    // Redirects are followed here, not by HttpClient, so one can't lead from the internet into this PC or its network.
    // A link that starts at home may go on there; the two never share a connection.
    private static readonly HttpClient Web = Client(home: false), HomeWeb = Client(home: true);

    private static HttpClient Client(bool home) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, ConnectCallback = home ? null : (context, cancel) => Connect(context, cancel),
    }) { Timeout = TimeSpan.FromSeconds(30) };

    internal static async Task<byte[]> Fetch(string link, CancellationToken wanted)
    {
        // HttpClient's own limit ends with the headers; a body that trickles in is limited here.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(wanted);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        CancellationToken cancel = limit.Token;
        var address = new Uri(link);
        bool startedAtHome = await PointsHome(address, cancel);
        HttpClient web = startedAtHome ? HomeWeb : Web;
        HttpResponseMessage answer = await web.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancel);
        for (int hop = 0; IsRedirect(answer.StatusCode) && answer.Headers.Location is { } next; hop++)
        {
            answer.Dispose();
            address = next.IsAbsoluteUri ? next : new Uri(address, next);
            if (hop == MostRedirects || address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp ||
                !startedAtHome && await PointsHome(address, cancel))
                throw new InvalidDataException("The link leads somewhere it can't be followed.");
            answer = await web.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancel);
        }
        using (answer)
        {
            answer.EnsureSuccessStatusCode();
            if (answer.Content.Headers.ContentLength > Largest) throw new InvalidDataException("The picture is too big.");
            var bytes = new MemoryStream((int)(answer.Content.Headers.ContentLength ?? 0));
            await using (Stream body = await answer.Content.ReadAsStreamAsync(cancel))
            {
                var part = new byte[81920];
                for (int read; (read = await body.ReadAsync(part, cancel)) > 0;)
                {
                    bytes.Write(part, 0, read);
                    if (bytes.Length > Largest) throw new InvalidDataException("The picture is too big.");
                }
            }
            // Sized from the header, the buffer is usually the picture exactly: no second copy of up to the limit.
            return bytes.Length == bytes.Capacity ? bytes.GetBuffer() : bytes.ToArray();
        }
    }

    private static readonly byte[] Nat64 = [0x00, 0x64, 0xFF, 0x9B, 0, 0, 0, 0, 0, 0, 0, 0];

    private static bool IsRedirect(HttpStatusCode code) => (int)code is >= 300 and < 400 and not 304;

    private static async Task<bool> PointsHome(Uri address, CancellationToken cancel)
    {
        if (address.IsLoopback) return true;
        if (IPAddress.TryParse(address.DnsSafeHost, out IPAddress? literal)) return IsHome(literal);
        try { return (await Dns.GetHostAddressesAsync(address.DnsSafeHost, cancel)).Any(IsHome); }
        catch (SocketException unknown)
        {
            Diagnostics.Log.Swallowed(unknown);
            return false; // The request itself then fails.
        }
    }

    // The name is looked up again as the connection is made: one that answered with an address on the internet can
    // answer with one at home a moment later. Through a proxy, the proxy looks it up.
    private static ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken cancel)
    {
        string? host = context.InitialRequestMessage.RequestUri?.IdnHost;
        bool direct = string.Equals(host?.Trim('[', ']'), context.DnsEndPoint.Host.Trim('[', ']'), StringComparison.OrdinalIgnoreCase);
        return Connect(context.DnsEndPoint, direct, Dns.GetHostAddressesAsync, cancel);
    }

    internal static async ValueTask<Stream> Connect(DnsEndPoint to, bool awayFromHome, Func<string, CancellationToken, Task<IPAddress[]>> lookUp,
        CancellationToken cancel)
    {
        IPAddress[] addresses = IPAddress.TryParse(to.Host, out IPAddress? literal) ? [literal] : await lookUp(to.Host, cancel);
        if (awayFromHome && addresses.Any(IsHome)) throw new InvalidDataException("The link leads somewhere it can't be followed.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, to.Port, cancel);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    // This PC, its network (0.x.x.x included), or a link-local address, also as an IPv4 address inside IPv6 (NAT64, 6to4).
    internal static bool IsHome(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            byte[] v6 = address.GetAddressBytes();
            if (v6.AsSpan(0, 12).SequenceEqual(Nat64)) return IsHome(new IPAddress(v6.AsSpan(12, 4)));
            if (v6[0] == 0x20 && v6[1] == 0x02) return IsHome(new IPAddress(v6.AsSpan(2, 4)));
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal;
        }
        byte[] b = address.GetAddressBytes();
        return b[0] is 0 or 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 ||
               b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] is >= 64 and <= 127;
    }
}
