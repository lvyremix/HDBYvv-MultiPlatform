using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HDBYvv.Windows.Core;
using HDBYvv.Windows.Models;
using HDBYvv.Windows.Platforms;
using HDBYvv.Windows.WebUI;

namespace HDBYvv.Windows.Server;

public sealed class LocalWebServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex M3uUriAttrRegex = new("URI=\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly HttpListener _listener = new();
    private readonly AppStore _store = new();
    private readonly DouyinLiveProvider _douyin = new();
    private readonly BilibiliLiveProvider _bilibili = new();
    private readonly HuyaLiveProvider _huya = new();
    private readonly DouyuLiveProvider _douyu = new();
    private readonly IptvProvider _iptv = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<string, byte[]> _vendorAssets = new();
    private readonly object _sessionLock = new();
    private readonly HashSet<long> _douyinSeenIds = new();
    private CancellationTokenSource? _wsDanmakuCts;

    public int Port { get; }
    public string BaseUrl => $"http://127.0.0.1:{Port}/";

    public LocalWebServer(int port = 0)
    {
        if (port <= 0)
        {
            using var tmp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            tmp.Start();
            port = ((IPEndPoint)tmp.LocalEndpoint).Port;
        }
        Port = port;
        _listener.Prefixes.Add(BaseUrl);
        LoadVendorAssets();
    }

    private void LoadVendorAssets()
    {
        var asm = Assembly.GetExecutingAssembly();
        foreach (var name in new[] { "vendor.hls.min.js", "vendor.mpegts.js" })
        {
            using var s = asm.GetManifestResourceStream(name);
            if (s != null)
            {
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                _vendorAssets[name] = ms.ToArray();
            }
        }
    }

    public void Start()
    {
        _listener.Start();
        _ = Task.Run(AcceptLoopAsync);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested && _listener.IsListening)
        {
            HttpListenerContext? ctx = null;
            try
            {
                ctx = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch
            {
                if (_cts.IsCancellationRequested) break;
                continue;
            }
            _ = Task.Run(() => HandleRequestAsync(ctx));
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx)
    {
        var req = ctx.Request;
        var resp = ctx.Response;
        string path = req.Url?.AbsolutePath ?? "/";

        try
        {
            if (path == "/" || path == "/index.html")
            {
                await WriteTextAsync(resp, AppHtml.Html, "text/html; charset=utf-8").ConfigureAwait(false);
                return;
            }
            if (path == "/vendor/hls.min.js" && _vendorAssets.TryGetValue("vendor.hls.min.js", out var hlsBytes))
            {
                await WriteBytesAsync(resp, hlsBytes, "application/javascript; charset=utf-8").ConfigureAwait(false);
                return;
            }
            if (path == "/vendor/mpegts.js" && _vendorAssets.TryGetValue("vendor.mpegts.js", out var mpegtsBytes))
            {
                await WriteBytesAsync(resp, mpegtsBytes, "application/javascript; charset=utf-8").ConfigureAwait(false);
                return;
            }

            if (path == "/api/health")
            {
                await WriteJsonAsync(resp, new
                {
                    ok = true,
                    app = "HDBYvv-Windows",
                    version = "1.0.4-fix1",
                    platforms = new[] { "douyin", "bilibili", "huya", "douyu", "iptv" }
                }).ConfigureAwait(false);
                return;
            }

            if (path == "/api/categories")
            {
                string platform = (req.QueryString["platform"] ?? "douyin").ToLowerInvariant();
                var cats = platform switch
                {
                    "douyin" => DouyinLiveProvider.GetCategories(),
                    "bilibili" => BilibiliLiveProvider.GetCategories(),
                    "huya" => HuyaLiveProvider.GetCategories(),
                    "douyu" => DouyuLiveProvider.GetCategories(),
                    _ => [new LiveCategory("all", "全部", platform, "")]
                };
                await WriteJsonAsync(resp, cats).ConfigureAwait(false);
                return;
            }

            if (path == "/api/rooms")
            {
                string platform = (req.QueryString["platform"] ?? "douyin").ToLowerInvariant();
                string param = req.QueryString["param"] ?? "";
                int page = int.TryParse(req.QueryString["page"], out var pVal) ? Math.Max(1, pVal) : 1;
                var settings = _store.GetSettings();

                List<LiveRoom> rooms = platform switch
                {
                    "douyin" => await _douyin.GetRoomsAsync(param, page, settings.DouyinCookie, _cts.Token).ConfigureAwait(false),
                    "bilibili" => await _bilibili.GetRoomsAsync(param, page, _cts.Token).ConfigureAwait(false),
                    "huya" => await _huya.GetRoomsAsync(param, page, _cts.Token).ConfigureAwait(false),
                    "douyu" => await _douyu.GetRoomsAsync(param, page, _cts.Token).ConfigureAwait(false),
                    "iptv" => await _iptv.LoadPlaylistAsync(string.IsNullOrEmpty(param) ? settings.CustomIptvUrl : param, _cts.Token).ConfigureAwait(false),
                    "favorites" => _store.GetFavorites(),
                    "history" => _store.GetHistory(),
                    _ => []
                };
                await WriteJsonAsync(resp, rooms).ConfigureAwait(false);
                return;
            }

            if (path == "/api/room/open")
            {
                string platform = (req.QueryString["platform"] ?? "douyin").ToLowerInvariant();
                string target = req.QueryString["target"] ?? "";
                var settings = _store.GetSettings();

                if (string.IsNullOrWhiteSpace(target))
                {
                    resp.StatusCode = 400;
                    await WriteJsonAsync(resp, new { error = "Missing target" }).ConfigureAwait(false);
                    return;
                }

                ResolvedRoom resolved = platform switch
                {
                    "douyin" => await _douyin.OpenRoomAsync(target, settings.DouyinCookie, _cts.Token).ConfigureAwait(false),
                    "bilibili" => await _bilibili.OpenRoomAsync(target, _cts.Token).ConfigureAwait(false),
                    "huya" => await _huya.OpenRoomAsync(target, _cts.Token).ConfigureAwait(false),
                    "douyu" => await _douyu.OpenRoomAsync(target, _cts.Token).ConfigureAwait(false),
                    "iptv" => IptvProvider.OpenDirect(target),
                    _ => new ResolvedRoom(new LiveRoom(platform, target, target, target, target, "", "", "", platform), target, false, "", "hls", [], "", "", "", "不支持的平台")
                };

                if (resolved.IsLive)
                    _store.AddHistory(resolved.Room);

                await WriteJsonAsync(resp, resolved).ConfigureAwait(false);
                return;
            }

            if (path == "/api/danmaku/poll")
            {
                string roomId = req.QueryString["roomId"] ?? "";
                string cursor = req.QueryString["cursor"] ?? "";
                string ext = req.QueryString["ext"] ?? "";
                string referer = req.QueryString["referer"] ?? "https://live.douyin.com/";
                bool reset = req.QueryString["reset"] == "1";

                if (reset)
                {
                    lock (_sessionLock) _douyinSeenIds.Clear();
                }

                HashSet<long> seenCopy;
                lock (_sessionLock) seenCopy = new HashSet<long>(_douyinSeenIds);

                var res = await _douyin.PollDanmakuAsync(
                    roomId, cursor, ext, referer, _store.GetSettings().DouyinCookie, seenCopy, _cts.Token).ConfigureAwait(false);

                lock (_sessionLock)
                {
                    foreach (var id in seenCopy) _douyinSeenIds.Add(id);
                    while (_douyinSeenIds.Count > 2048) _douyinSeenIds.Remove(_douyinSeenIds.First());
                }

                await WriteJsonAsync(resp, res).ConfigureAwait(false);
                return;
            }

            if (path == "/api/danmaku/events")
            {
                string platform = (req.QueryString["platform"] ?? "douyin").ToLowerInvariant();
                string roomId = req.QueryString["roomId"] ?? "";
                string referer = req.QueryString["referer"] ?? "https://live.douyin.com/";
                await HandleDanmakuSseAsync(resp, platform, roomId, referer).ConfigureAwait(false);
                return;
            }

            if (path == "/api/proxy/stream")
            {
                string targetUrl = req.QueryString["url"] ?? "";
                string platform = (req.QueryString["platform"] ?? "douyin").ToLowerInvariant();
                await HandleStreamProxyAsync(resp, targetUrl, platform).ConfigureAwait(false);
                return;
            }

            if (path == "/api/settings")
            {
                if (req.HttpMethod == "POST")
                {
                    using var sr = new StreamReader(req.InputStream, Encoding.UTF8);
                    var body = await sr.ReadToEndAsync().ConfigureAwait(false);
                    var updated = JsonSerializer.Deserialize<AppSettings>(body, JsonOpts);
                    if (updated != null) _store.UpdateSettings(updated);
                }
                await WriteJsonAsync(resp, _store.GetSettings()).ConfigureAwait(false);
                return;
            }

            if (path == "/api/favorites")
            {
                if (req.HttpMethod == "POST")
                {
                    using var sr = new StreamReader(req.InputStream, Encoding.UTF8);
                    var body = await sr.ReadToEndAsync().ConfigureAwait(false);
                    var room = JsonSerializer.Deserialize<LiveRoom>(body, JsonOpts);
                    if (room != null)
                    {
                        bool added = _store.ToggleFavorite(room);
                        await WriteJsonAsync(resp, new { added, favorites = _store.GetFavorites() }).ConfigureAwait(false);
                        return;
                    }
                }
                await WriteJsonAsync(resp, _store.GetFavorites()).ConfigureAwait(false);
                return;
            }

            if (path == "/api/history")
            {
                await WriteJsonAsync(resp, _store.GetHistory()).ConfigureAwait(false);
                return;
            }

            resp.StatusCode = 404;
            await WriteJsonAsync(resp, new { error = "Not found" }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try
            {
                resp.StatusCode = 500;
                await WriteJsonAsync(resp, new { error = ex.Message }).ConfigureAwait(false);
            }
            catch { }
        }
        finally
        {
            try { resp.Close(); } catch { }
        }
    }

    private async Task HandleDanmakuSseAsync(HttpListenerResponse resp, string platform, string roomId, string referer)
    {
        resp.ContentType = "text/event-stream; charset=utf-8";
        resp.Headers["Cache-Control"] = "no-cache";
        resp.Headers["Connection"] = "keep-alive";
        resp.SendChunked = true;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        CancellationTokenSource? prev;
        lock (_sessionLock)
        {
            prev = _wsDanmakuCts;
            _wsDanmakuCts = linked;
        }
        try { prev?.Cancel(); } catch { }

        async Task EmitAsync(object payload)
        {
            string line = $"data: {JsonSerializer.Serialize(payload, JsonOpts)}\n\n";
            byte[] bytes = Encoding.UTF8.GetBytes(line);
            await resp.OutputStream.WriteAsync(bytes, linked.Token).ConfigureAwait(false);
            await resp.OutputStream.FlushAsync(linked.Token).ConfigureAwait(false);
        }

        try
        {
            if (platform == "douyin")
            {
                string cursor = "";
                string ext = "";
                var seen = new HashSet<long>();
                bool announced = false;
                while (!linked.Token.IsCancellationRequested)
                {
                    try
                    {
                        var r = await _douyin.PollDanmakuAsync(roomId, cursor, ext, referer, _store.GetSettings().DouyinCookie, seen, linked.Token).ConfigureAwait(false);
                        cursor = r.Cursor;
                        ext = r.InternalExt;
                        if (!announced)
                        {
                            announced = true;
                            await EmitAsync(new DanmakuMessage("dy-conn", "status", "", r.Status ?? "抖音弹幕已连接")).ConfigureAwait(false);
                        }
                        if (!string.IsNullOrEmpty(r.Viewers))
                            await EmitAsync(new DanmakuMessage("dy-view", "viewers", "", r.Viewers)).ConfigureAwait(false);
                        foreach (var m in r.Messages)
                            await EmitAsync(m).ConfigureAwait(false);
                        await Task.Delay(Math.Clamp(r.FetchIntervalMs, 800, 4000), linked.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex)
                    {
                        await EmitAsync(new DanmakuMessage("dy-err", "status", "", $"弹幕重连中: {ex.Message}")).ConfigureAwait(false);
                        await Task.Delay(2500, linked.Token).ConfigureAwait(false);
                    }
                }
            }
            else if (platform == "bilibili")
            {
                await _bilibili.RunDanmakuStreamAsync(roomId, m => EmitAsync(m), linked.Token).ConfigureAwait(false);
            }
            else if (platform == "douyu")
            {
                await _douyu.RunDanmakuStreamAsync(roomId, m => EmitAsync(m), linked.Token).ConfigureAwait(false);
            }
            else
            {
                await EmitAsync(new DanmakuMessage("status", "status", "", $"{platform} 当前模式仅提供视频播放")).ConfigureAwait(false);
                await Task.Delay(Timeout.Infinite, linked.Token).ConfigureAwait(false);
            }
        }
        catch { }
    }

    private async Task HandleStreamProxyAsync(HttpListenerResponse resp, string targetUrl, string platform)
    {
        if (string.IsNullOrWhiteSpace(targetUrl) || !Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri))
        {
            resp.StatusCode = 400;
            return;
        }
        if (uri.Scheme != "http" && uri.Scheme != "https")
        {
            resp.StatusCode = 400;
            return;
        }

        string referer = platform switch
        {
            "douyin" => "https://live.douyin.com/",
            "bilibili" => "https://live.bilibili.com/",
            "huya" => "https://www.huya.com/",
            "douyu" => "https://www.douyu.com/",
            _ => ""
        };

        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        req.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.DesktopUa);
        if (!string.IsNullOrEmpty(referer))
            req.Headers.TryAddWithoutValidation("Referer", referer);

        using var upResp = await SmartDnsHttp.StreamProxyClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, _cts.Token).ConfigureAwait(false);
        resp.StatusCode = (int)upResp.StatusCode;
        resp.Headers["Access-Control-Allow-Origin"] = "*";

        string contentType = upResp.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
        bool isM3u8 = uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)
                      || contentType.Contains("mpegurl", StringComparison.OrdinalIgnoreCase);

        if (isM3u8)
        {
            string body = await upResp.Content.ReadAsStringAsync(_cts.Token).ConfigureAwait(false);
            string rewritten = RewriteM3u8Playlist(body, upResp.RequestMessage?.RequestUri ?? uri, platform);
            await WriteTextAsync(resp, rewritten, "application/vnd.apple.mpegurl; charset=utf-8").ConfigureAwait(false);
            return;
        }

        resp.ContentType = contentType;
        resp.SendChunked = true;
        await using var stream = await upResp.Content.ReadAsStreamAsync(_cts.Token).ConfigureAwait(false);
        byte[] buf = new byte[32768];
        int n;
        while ((n = await stream.ReadAsync(buf, _cts.Token).ConfigureAwait(false)) > 0)
        {
            await resp.OutputStream.WriteAsync(buf.AsMemory(0, n), _cts.Token).ConfigureAwait(false);
            await resp.OutputStream.FlushAsync(_cts.Token).ConfigureAwait(false);
        }
    }

    public static string RewriteM3u8Playlist(string playlistContent, Uri baseUri, string platform)
    {
        string Wrap(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return raw;
            var abs = Uri.TryCreate(baseUri, raw.Trim(), out var resolved) ? resolved.ToString() : raw.Trim();
            return $"/api/proxy/stream?platform={Uri.EscapeDataString(platform)}&url={Uri.EscapeDataString(abs)}";
        }

        var lines = playlistContent.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder();
        foreach (var raw in lines)
        {
            string line = raw.Trim();
            if (string.IsNullOrEmpty(line))
            {
                sb.Append('\n');
                continue;
            }
            if (line.StartsWith('#'))
            {
                line = M3uUriAttrRegex.Replace(line, m => $"URI=\"{Wrap(m.Groups[1].Value)}\"");
                sb.Append(line).Append('\n');
            }
            else
            {
                sb.Append(Wrap(line)).Append('\n');
            }
        }
        return sb.ToString();
    }

    private static async Task WriteJsonAsync(HttpListenerResponse resp, object payload)
    {
        string json = JsonSerializer.Serialize(payload, JsonOpts);
        await WriteTextAsync(resp, json, "application/json; charset=utf-8").ConfigureAwait(false);
    }

    private static async Task WriteTextAsync(HttpListenerResponse resp, string text, string contentType)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        await WriteBytesAsync(resp, bytes, contentType).ConfigureAwait(false);
    }

    private static async Task WriteBytesAsync(HttpListenerResponse resp, byte[] bytes, string contentType)
    {
        resp.ContentType = contentType;
        resp.ContentLength64 = bytes.Length;
        await resp.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _wsDanmakuCts?.Cancel(); } catch { }
        try { _listener.Stop(); _listener.Close(); } catch { }
        _cts.Dispose();
    }
}
