using System.Text.Json;
using System.Text.RegularExpressions;
using HDBYvv.Windows.Core;
using HDBYvv.Windows.Models;

namespace HDBYvv.Windows.Platforms;

public sealed class DouyinLiveProvider
{
    private const string ExpiredMarker = "-iarZDVk8_0yxzazJgJFLbFWyhMwSSenzGlHKjVJK7g";
    private const string PartitionUa =
        "Mozilla/5.0 (Windows NT 6.1; WOW64) AppleWebKit/535.1 (KHTML, like Gecko) Chrome/14.0.835.163 Safari/535.1";

    private static readonly Regex TtwidRegex = new("(ttwid=[^;\\s]+)", RegexOptions.Compiled);
    private static readonly Regex ReflowIdRegex = new("/reflow/(\\d{15,22})", RegexOptions.Compiled);
    private static readonly Regex RoomAttrRegex = new("roomId[\"\\\\\\s:=]+(\\d{15,22})", RegexOptions.Compiled);
    private static readonly Regex Digits19Regex = new("^\\d{15,22}$", RegexOptions.Compiled);

    private readonly SemaphoreSlim _cookieLock = new(1, 1);
    private string _cachedCookie = "";
    private DateTimeOffset _cookieExpires = DateTimeOffset.MinValue;
    private readonly string _userUniqueId;

    public DouyinLiveProvider()
    {
        var rng = new Random();
        var chars = new char[19];
        chars[0] = '7';
        for (int i = 1; i < 19; i++)
            chars[i] = (char)('0' + rng.Next(10));
        _userUniqueId = new string(chars);
    }

    public static List<LiveCategory> GetCategories() =>
    [
        new("hot", "热门", "douyin", "partition=720&partition_type=1"),
        new("game", "游戏", "douyin", "partition=101&partition_type=4"),
        new("ent", "娱乐", "douyin", "partition=102&partition_type=4"),
        new("know", "知识", "douyin", "partition=105&partition_type=4"),
        new("talk", "才艺", "douyin", "partition=721&partition_type=1"),
        new("sport", "体育", "douyin", "partition=103&partition_type=4")
    ];

    public async Task<string> EnsureCookieAsync(string? userCookie, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(userCookie) && !userCookie.Contains(ExpiredMarker, StringComparison.Ordinal))
            return userCookie.Trim();

        if (!string.IsNullOrEmpty(_cachedCookie) && _cookieExpires > DateTimeOffset.UtcNow)
            return _cachedCookie;

        await _cookieLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!string.IsNullOrEmpty(_cachedCookie) && _cookieExpires > DateTimeOffset.UtcNow)
                return _cachedCookie;

            string? ttwid = await TryFetchTtwidFromHomeAsync(ct).ConfigureAwait(false)
                            ?? await TryFetchTtwidFromRegisterAsync(ct).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(ttwid))
            {
                _cachedCookie = ttwid.Contains("__ac_nonce=", StringComparison.Ordinal)
                    ? ttwid
                    : $"{ttwid}; __ac_nonce=067000000000000000001";
                _cookieExpires = DateTimeOffset.UtcNow.AddMinutes(30);
                return _cachedCookie;
            }
        }
        finally
        {
            _cookieLock.Release();
        }

        return "";
    }

    private static async Task<string?> TryFetchTtwidFromHomeAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://live.douyin.com/");
            req.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.DesktopUa);
            req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,*/*");
            using var resp = await SmartDnsHttp.DirectClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (var v in values)
                {
                    var m = TtwidRegex.Match(v);
                    if (m.Success) return m.Groups[1].Value;
                }
            }
        }
        catch
        {
            // Fallback below.
        }
        return null;
    }

    private static async Task<string?> TryFetchTtwidFromRegisterAsync(CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://ttwid.bytedance.com/ttwid/union/register/");
            req.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.DesktopUa);
            req.Content = new StringContent(
                "{\"region\":\"cn\",\"aid\":1768,\"needFid\":false,\"service\":\"www.ixigua.com\",\"migrate_info\":{\"ticket\":\"\",\"source\":\"node\"},\"cbUrlProtocol\":\"https\",\"union\":true}",
                System.Text.Encoding.UTF8,
                "application/json");
            using var resp = await SmartDnsHttp.DirectClient.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (var v in values)
                {
                    var m = TtwidRegex.Match(v);
                    if (m.Success) return m.Groups[1].Value;
                }
            }
        }
        catch
        {
            // Ignore.
        }
        return null;
    }

    public async Task<List<LiveRoom>> GetRoomsAsync(string categoryParam, int page, string? userCookie, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(categoryParam))
            categoryParam = "partition=720&partition_type=1";

        int offset = Math.Max(0, page - 1) * 15;
        string cookie = await EnsureCookieAsync(userCookie, ct).ConfigureAwait(false);
        string url = $"https://live.douyin.com/webcast/web/partition/detail/room/v2/?aid=6383&app_name=douyin_web&live_id=1&count=15&offset={offset}&{categoryParam}&a_bogus=";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", PartitionUa);
        req.Headers.TryAddWithoutValidation("Accept", "application/json,text/plain,*/*");
        req.Headers.TryAddWithoutValidation("Referer", "https://live.douyin.com/");
        if (!string.IsNullOrEmpty(cookie))
            req.Headers.TryAddWithoutValidation("Cookie", cookie);

        using var resp = await SmartDnsHttp.DirectClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        var rooms = new List<LiveRoom>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var d1) || !d1.TryGetProperty("data", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return rooms;

        foreach (var item in arr.EnumerateArray())
        {
            var roomEl = item.TryGetProperty("room", out var rSub) && rSub.ValueKind == JsonValueKind.Object ? rSub : item;
            string uniqId = GetStr(item, "uniq_id");
            string webRid = GetStr(item, "web_rid");
            string idStr = GetStr(roomEl, "id_str");
            if (string.IsNullOrEmpty(webRid) && roomEl.TryGetProperty("owner", out var ownEl))
                webRid = GetStr(ownEl, "web_rid");

            string slug = !string.IsNullOrEmpty(uniqId) ? uniqId : (!string.IsNullOrEmpty(webRid) ? webRid : idStr);
            if (string.IsNullOrEmpty(slug)) continue;

            string title = GetStr(roomEl, "title");
            string anchor = roomEl.TryGetProperty("owner", out var ownerObj) ? GetStr(ownerObj, "nickname") : "";
            string cover = "";
            if (roomEl.TryGetProperty("cover", out var covObj) && covObj.TryGetProperty("url_list", out var uList) && uList.ValueKind == JsonValueKind.Array)
            {
                foreach (var u in uList.EnumerateArray())
                {
                    var s = u.GetString();
                    if (!string.IsNullOrEmpty(s)) { cover = s; break; }
                }
            }
            string viewers = "";
            if (roomEl.TryGetProperty("room_view_stats", out var rvs))
                viewers = GetStr(rvs, "display_short");
            if (string.IsNullOrEmpty(viewers) && roomEl.TryGetProperty("user_count", out var uc))
                viewers = uc.ToString();

            string gameTag = GetStr(item, "game_tag");
            rooms.Add(new LiveRoom(
                Platform: "douyin",
                RoomId: !string.IsNullOrEmpty(idStr) ? idStr : slug,
                WebId: slug,
                Url: $"https://live.douyin.com/{slug}",
                Title: string.IsNullOrEmpty(title) ? $"{anchor} 的直播间" : title,
                Anchor: anchor,
                Cover: cover,
                Viewers: viewers,
                Category: string.IsNullOrEmpty(gameTag) ? "抖音直播" : gameTag));
        }

        return rooms;
    }

    public async Task<ResolvedRoom> OpenRoomAsync(string input, string? userCookie, CancellationToken ct)
    {
        string cookie = await EnsureCookieAsync(userCookie, ct).ConfigureAwait(false);
        string raw = input.Trim();
        string roomId = "";
        string referer = "https://live.douyin.com/";

        if (Digits19Regex.IsMatch(raw))
        {
            roomId = raw;
            referer = $"https://live.douyin.com/{raw}";
        }
        else
        {
            string targetUrl = raw.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? raw
                : $"https://live.douyin.com/{raw.TrimStart('/')}";
            referer = targetUrl;

            var mReflow = ReflowIdRegex.Match(targetUrl);
            if (mReflow.Success)
            {
                roomId = mReflow.Groups[1].Value;
            }
            else
            {
                using var pageReq = new HttpRequestMessage(HttpMethod.Get, targetUrl);
                pageReq.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.MobileUa);
                pageReq.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,*/*");
                pageReq.Headers.TryAddWithoutValidation("Referer", "https://live.douyin.com/");
                if (!string.IsNullOrEmpty(cookie))
                    pageReq.Headers.TryAddWithoutValidation("Cookie", $"{cookie}; _tea_utm_cache_1128={{\"utm_source\":\"copy\",\"utm_medium\":\"android\",\"utm_campaign\":\"client_share\"}}");

                using var pageResp = await SmartDnsHttp.DirectClient.SendAsync(pageReq, ct).ConfigureAwait(false);
                string finalUrl = pageResp.RequestMessage?.RequestUri?.ToString() ?? targetUrl;
                string html = await pageResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                var fm = ReflowIdRegex.Match(finalUrl);
                if (fm.Success) roomId = fm.Groups[1].Value;
                if (string.IsNullOrEmpty(roomId))
                {
                    var am = RoomAttrRegex.Match(html);
                    if (am.Success) roomId = am.Groups[1].Value;
                }
            }
        }

        if (string.IsNullOrEmpty(roomId))
        {
            return new ResolvedRoom(
                new LiveRoom("douyin", raw, raw, referer, "抖音直播间", "", "", "", "抖音"),
                "", false, "", "hls", [], "", referer, cookie, "未能解析出 19 位抖音房间 ID，请确认直播间地址或重试");
        }

        string reflowUrl = $"https://webcast.amemv.com/webcast/room/reflow/info/?type_id=0&live_id=1&room_id={roomId}&sec_user_id=&app_id=1128";
        using var rfReq = new HttpRequestMessage(HttpMethod.Get, reflowUrl);
        rfReq.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.MobileUa);
        rfReq.Headers.TryAddWithoutValidation("Referer", "https://live.douyin.com/");
        if (!string.IsNullOrEmpty(cookie))
            rfReq.Headers.TryAddWithoutValidation("Cookie", cookie);

        using var rfResp = await SmartDnsHttp.DirectClient.SendAsync(rfReq, ct).ConfigureAwait(false);
        string rfJson = await rfResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        using var doc = JsonDocument.Parse(rfJson);
        int statusCode = doc.RootElement.TryGetProperty("status_code", out var scEl) ? scEl.GetInt32() : -1;
        if (statusCode != 0 || !doc.RootElement.TryGetProperty("data", out var dataEl) || !dataEl.TryGetProperty("room", out var roomEl))
        {
            return new ResolvedRoom(
                new LiveRoom("douyin", roomId, roomId, referer, "抖音直播间", "", "", "", "抖音"),
                roomId, false, "", "hls", [], roomId, referer, cookie, $"抖音 reflow 接口返回异常 (status_code={statusCode})");
        }

        int liveStatus = roomEl.TryGetProperty("status", out var stEl) ? stEl.GetInt32() : 0;
        string title = GetStr(roomEl, "title");
        string anchor = roomEl.TryGetProperty("owner", out var own) ? GetStr(own, "nickname") : "";
        string viewers = roomEl.TryGetProperty("user_count", out var uc) ? uc.ToString() : "";
        string cover = "";
        if (roomEl.TryGetProperty("cover", out var cov) && cov.TryGetProperty("url_list", out var ul) && ul.ValueKind == JsonValueKind.Array)
        {
            foreach (var u in ul.EnumerateArray())
            {
                var s = u.GetString();
                if (!string.IsNullOrEmpty(s)) { cover = s; break; }
            }
        }

        var variants = new List<StreamVariant>();
        if (roomEl.TryGetProperty("stream_url", out var su) && su.ValueKind == JsonValueKind.Object)
        {
            var labelMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["FULL_HD1"] = "原画",
                ["HD1"] = "高清",
                ["SD1"] = "标清",
                ["SD2"] = "流畅"
            };

            if (su.TryGetProperty("hls_pull_url_map", out var hlsMap) && hlsMap.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in hlsMap.EnumerateObject())
                {
                    var u = NormalizeUrl(prop.Value.GetString());
                    if (!string.IsNullOrEmpty(u))
                    {
                        string lbl = labelMap.TryGetValue(prop.Name, out var cn) ? cn : prop.Name;
                        variants.Add(new StreamVariant($"hls_{prop.Name}", $"{lbl} (HLS)", "hls", u));
                    }
                }
            }
            var defaultHls = NormalizeUrl(GetStr(su, "hls_pull_url"));
            if (!string.IsNullOrEmpty(defaultHls) && variants.All(v => v.Url != defaultHls))
                variants.Add(new StreamVariant("hls_default", "默认 (HLS)", "hls", defaultHls));

            if (su.TryGetProperty("flv_pull_url", out var flvMap) && flvMap.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in flvMap.EnumerateObject())
                {
                    var u = NormalizeUrl(prop.Value.GetString());
                    if (!string.IsNullOrEmpty(u))
                    {
                        string lbl = labelMap.TryGetValue(prop.Name, out var cn) ? cn : prop.Name;
                        variants.Add(new StreamVariant($"flv_{prop.Name}", $"{lbl} (FLV)", "flv", u));
                    }
                }
            }
        }

        var primary = variants.FirstOrDefault(v => v.Id == "hls_FULL_HD1")
                      ?? variants.FirstOrDefault(v => v.Format == "hls")
                      ?? variants.FirstOrDefault();

        var resolvedRoom = new LiveRoom("douyin", roomId, roomId, referer, title, anchor, cover, viewers, "抖音");
        if (liveStatus != 2 || primary == null)
        {
            return new ResolvedRoom(resolvedRoom, roomId, liveStatus == 2, "", "hls", variants, roomId, referer, cookie,
                liveStatus != 2 ? "主播当前未开播" : "未获取到可用播放地址");
        }

        return new ResolvedRoom(resolvedRoom, roomId, true, primary.Url, primary.Format, variants, roomId, referer, cookie);
    }

    public async Task<DanmakuPollResult> PollDanmakuAsync(
        string roomId,
        string cursor,
        string internalExt,
        string referer,
        string? userCookie,
        HashSet<long>? seenMsgIds,
        CancellationToken ct)
    {
        string cookie = await EnsureCookieAsync(userCookie, ct).ConfigureAwait(false);
        string refUrl = string.IsNullOrWhiteSpace(referer) ? "https://live.douyin.com/" : referer;

        // Uses the fixed Douyin parameters: fetch_rule=2, need_persist_msg_count=20, Win32/Mozilla, Referer + fresh ttwid
        var query = string.Join("&", new[]
        {
            $"room_id={Uri.EscapeDataString(roomId)}",
            "identity=audience",
            "need_persist_msg_count=20",
            "version_code=180800",
            "last_rtt=100",
            "live_id=1",
            "aid=6383",
            "fetch_rule=2",
            $"cursor={Uri.EscapeDataString(cursor ?? "")}",
            $"internal_ext={Uri.EscapeDataString(internalExt ?? "")}",
            "resp_content_type=protobuf",
            "did_rule=3",
            "app_name=douyin_web",
            "endpoint=live_pc",
            "support_wrds=1",
            $"user_unique_id={_userUniqueId}",
            "device_platform=web",
            "cookie_enabled=true",
            "screen_width=1920",
            "screen_height=1080",
            "browser_language=zh-CN",
            "browser_platform=Win32",
            "browser_name=Mozilla",
            "browser_version=5.0",
            "browser_online=true",
            "tz_name=Asia/Shanghai"
        });

        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://live.douyin.com/webcast/im/fetch/?{query}");
        req.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.DesktopUa);
        req.Headers.TryAddWithoutValidation("Accept", "application/x-protobuf,*/*");
        req.Headers.TryAddWithoutValidation("Origin", "https://live.douyin.com");
        req.Headers.TryAddWithoutValidation("Referer", refUrl);
        if (!string.IsNullOrEmpty(cookie))
            req.Headers.TryAddWithoutValidation("Cookie", cookie);

        using var resp = await SmartDnsHttp.DirectClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        byte[] bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);

        var (msgs, nextCursor, nextExt, interval, viewers) = DouyinProtobuf.DecodeImResponse(bytes, seenMsgIds);
        return new DanmakuPollResult(
            msgs,
            string.IsNullOrEmpty(nextCursor) ? (cursor ?? "") : nextCursor,
            string.IsNullOrEmpty(nextExt) ? (internalExt ?? "") : nextExt,
            interval,
            viewers,
            "抖音弹幕已连接 (HTTP fetch_rule=2)");
    }

    private static string GetStr(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var el))
            return "";
        return el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : (el.ValueKind == JsonValueKind.Number ? el.ToString() : "");
    }

    private static string NormalizeUrl(string? u)
    {
        if (string.IsNullOrWhiteSpace(u)) return "";
        u = u.Trim();
        return u.StartsWith("//", StringComparison.Ordinal) ? "https:" + u : u;
    }
}
