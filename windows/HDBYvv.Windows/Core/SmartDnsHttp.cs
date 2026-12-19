using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace HDBYvv.Windows.Core;

public static class SmartDnsHttp
{
    public const string DesktopUa =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36 Edg/126.0.0.0";

    public const string MobileUa =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 16_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/16.6 Mobile/15E148 Safari/604.1";

    private static readonly Regex Ipv4JsonRegex =
        new("\"data\"\\s*:\\s*\"(\\d{1,3}\\.\\d{1,3}\\.\\d{1,3}\\.\\d{1,3})\"", RegexOptions.Compiled);

    private static readonly ConcurrentDictionary<string, (IPAddress[] Addrs, DateTimeOffset Expires)> DnsCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly HttpClient RawDohClient = new(new SocketsHttpHandler
    {
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(3),
        AutomaticDecompression = DecompressionMethods.All
    })
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    public static bool EnableAliDoh { get; set; } = true;

    public static HttpClient SharedClient { get; } = CreateClient(useProxy: true, timeoutSeconds: 15);
    public static HttpClient DirectClient { get; } = CreateClient(useProxy: false, timeoutSeconds: 15);
    public static HttpClient StreamProxyClient { get; } = CreateClient(useProxy: false, timeoutSeconds: 30);

    public static HttpClient CreateClient(bool useProxy = true, int timeoutSeconds = 15)
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = useProxy,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(3),
            ConnectTimeout = TimeSpan.FromSeconds(8),
            ConnectCallback = async (ctx, ct) =>
            {
                var host = ctx.DnsEndPoint.Host;
                var port = ctx.DnsEndPoint.Port;
                var addrs = await ResolveIpv4FirstAsync(host, ct).ConfigureAwait(false);
                Exception? lastEx = null;
                foreach (var ip in addrs)
                {
                    var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                    {
                        NoDelay = true
                    };
                    try
                    {
                        await socket.ConnectAsync(ip, port, ct).ConfigureAwait(false);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex)
                    {
                        socket.Dispose();
                        lastEx = ex;
                    }
                }
                throw lastEx ?? new SocketException((int)SocketError.HostNotFound);
            }
        };
        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(timeoutSeconds)
        };
    }

    public static bool IsFakeIp(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork)
            return false;
        var b = ip.GetAddressBytes();
        return b[0] == 198 && (b[1] & 0xFE) == 18;
    }

    private static bool HasEnvProxy()
    {
        return !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HTTP_PROXY"))
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HTTPS_PROXY"))
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ALL_PROXY"));
    }

    public static async Task<IPAddress[]> ResolveIpv4FirstAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var literal))
            return [literal];

        IPAddress[] sysAddrs = [];
        try
        {
            sysAddrs = (await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false))
                .Where(a => !IPAddress.IsLoopback(a) || host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                .ToArray();
        }
        catch
        {
            // Fall through to DoH fallback.
        }

        bool allFake = sysAddrs.Length > 0 && sysAddrs.All(IsFakeIp);
        if (sysAddrs.Length > 0 && (!allFake || HasEnvProxy() || !EnableAliDoh))
            return sysAddrs;

        if (!EnableAliDoh)
            return sysAddrs.Length > 0 ? sysAddrs : throw new SocketException((int)SocketError.HostNotFound);

        if (DnsCache.TryGetValue(host, out var cached) && cached.Expires > DateTimeOffset.UtcNow && cached.Addrs.Length > 0)
            return cached.Addrs;

        var dohAddrs = await QueryAliDnsAndDnsPodAsync(host, ct).ConfigureAwait(false);
        if (dohAddrs.Length > 0)
        {
            DnsCache[host] = (dohAddrs, DateTimeOffset.UtcNow.AddMinutes(5));
            return dohAddrs;
        }

        if (sysAddrs.Length > 0)
            return sysAddrs;

        throw new SocketException((int)SocketError.HostNotFound);
    }

    private static async Task<IPAddress[]> QueryAliDnsAndDnsPodAsync(string host, CancellationToken ct)
    {
        var result = new List<IPAddress>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string enc = Uri.EscapeDataString(host);

        foreach (var url in new[]
        {
            $"https://223.5.5.5/resolve?name={enc}&type=1",
            $"https://223.6.6.6/resolve?name={enc}&type=1"
        })
        {
            try
            {
                var json = await RawDohClient.GetStringAsync(url, ct).ConfigureAwait(false);
                foreach (Match m in Ipv4JsonRegex.Matches(json))
                {
                    if (IPAddress.TryParse(m.Groups[1].Value, out var ip) && !IsFakeIp(ip) && seen.Add(ip.ToString()))
                        result.Add(ip);
                }
                if (result.Count > 0)
                    return result.ToArray();
            }
            catch
            {
                // Try next resolver.
            }
        }

        try
        {
            var txt = await RawDohClient.GetStringAsync($"http://119.29.29.29/d?dn={enc}", ct).ConfigureAwait(false);
            foreach (var part in txt.Trim().Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                if (IPAddress.TryParse(part.Trim(), out var ip) && !IsFakeIp(ip) && seen.Add(ip.ToString()))
                    result.Add(ip);
            }
        }
        catch
        {
            // Ignore.
        }

        return result.ToArray();
    }
}
