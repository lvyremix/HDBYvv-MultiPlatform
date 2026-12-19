using System.Text.Json;
using HDBYvv.Windows.Core;
using HDBYvv.Windows.Models;

namespace HDBYvv.Windows.Platforms;

public sealed class HuyaLiveProvider
{
    public static List<LiveCategory> GetCategories() =>
    [
        new("all", "热门", "huya", "0"),
        new("lol", "英雄联盟", "huya", "1"),
        new("wzry", "王者荣耀", "huya", "2336"),
        new("ent", "娱乐", "huya", "8"),
        new("yqk", "一起看", "huya", "2135")
    ];

    public async Task<List<LiveRoom>> GetRoomsAsync(string gid, int page, CancellationToken ct)
    {
        string url = $"https://www.huya.com/cache.php?m=LiveList&do=getLiveListByPage&gameId={(string.IsNullOrEmpty(gid) ? "0" : gid)}&tagAll=0&page={Math.Max(1, page)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.DesktopUa);
        using var resp = await SmartDnsHttp.DirectClient.SendAsync(req, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

        var rooms = new List<LiveRoom>();
        if (!doc.RootElement.TryGetProperty("data", out var data) || !data.TryGetProperty("datas", out var datas) || datas.ValueKind != JsonValueKind.Array)
            return rooms;

        foreach (var item in datas.EnumerateArray())
        {
            string rid = GetStr(item, "profileRoom");
            if (string.IsNullOrEmpty(rid)) continue;
            string title = GetStr(item, "introduction");
            if (string.IsNullOrEmpty(title)) title = GetStr(item, "roomName");
            string anchor = GetStr(item, "nick");
            string cover = GetStr(item, "screenshot");
            if (cover.StartsWith("//", StringComparison.Ordinal)) cover = "https:" + cover;
            string viewers = GetStr(item, "totalCount");
            string cat = GetStr(item, "gameFullName");
            rooms.Add(new LiveRoom("huya", rid, rid, $"https://www.huya.com/{rid}", title, anchor, cover, viewers, cat));
        }
        return rooms;
    }

    public async Task<ResolvedRoom> OpenRoomAsync(string input, CancellationToken ct)
    {
        string rid = input.Trim().Split('/').Last(s => !string.IsNullOrWhiteSpace(s)).Split('?')[0];
        string url = $"https://mp.huya.com/cache.php?m=Live&do=profileRoom&roomid={Uri.EscapeDataString(rid)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.MobileUa);
        req.Headers.TryAddWithoutValidation("Referer", $"https://m.huya.com/{rid}");
        using var resp = await SmartDnsHttp.DirectClient.SendAsync(req, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

        var variants = new List<StreamVariant>();
        string title = $"虎牙直播 {rid}";
        string anchor = "";
        string cover = "";
        string viewers = "";
        bool isLive = false;

        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            isLive = string.Equals(GetStr(data, "liveStatus"), "ON", StringComparison.OrdinalIgnoreCase);
            if (data.TryGetProperty("liveData", out var ld) && ld.ValueKind == JsonValueKind.Object)
            {
                title = GetStr(ld, "introduction");
                anchor = GetStr(ld, "nick");
                cover = GetStr(ld, "screenshot");
                viewers = GetStr(ld, "totalCount");
            }
            if (data.TryGetProperty("stream", out var st) && st.TryGetProperty("baseSteamInfoList", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                int idx = 0;
                foreach (var info in list.EnumerateArray())
                {
                    string hlsBase = GetStr(info, "sHlsUrl");
                    string flvBase = GetStr(info, "sFlvUrl");
                    string name = GetStr(info, "sStreamName");
                    string hlsSuffix = GetStr(info, "sHlsUrlSuffix");
                    string flvSuffix = GetStr(info, "sFlvUrlSuffix");
                    string hlsAnti = System.Net.WebUtility.HtmlDecode(GetStr(info, "sHlsAntiCode"));
                    string flvAnti = System.Net.WebUtility.HtmlDecode(GetStr(info, "sFlvAntiCode"));
                    string cdn = GetStr(info, "sCdnType");
                    idx++;

                    if (!string.IsNullOrEmpty(hlsBase) && !string.IsNullOrEmpty(name))
                    {
                        string u = $"{hlsBase}/{name}.{hlsSuffix}?{hlsAnti}";
                        if (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                            u = "https://" + u[7..];
                        variants.Add(new StreamVariant($"hls_{idx}", $"{cdn} HLS 线路{idx}", "hls", u));
                    }
                    if (!string.IsNullOrEmpty(flvBase) && !string.IsNullOrEmpty(name))
                    {
                        string u = $"{flvBase}/{name}.{flvSuffix}?{flvAnti}";
                        variants.Add(new StreamVariant($"flv_{idx}", $"{cdn} FLV 线路{idx}", "flv", u));
                    }
                    if (idx >= 3) break;
                }
            }
        }

        var primary = variants.FirstOrDefault(v => v.Format == "hls") ?? variants.FirstOrDefault();
        var room = new LiveRoom("huya", rid, rid, $"https://www.huya.com/{rid}", title, anchor, cover, viewers, "虎牙");
        return new ResolvedRoom(room, rid, isLive && primary != null, primary?.Url ?? "", primary?.Format ?? "hls", variants, rid, $"https://www.huya.com/{rid}", "",
            primary == null ? (isLive ? "虎牙流地址解析失败" : "主播当前未开播") : null);
    }

    private static string GetStr(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var el)) return "";
        return el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : el.ToString();
    }
}
