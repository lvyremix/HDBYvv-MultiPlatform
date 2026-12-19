using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HDBYvv.Windows.Core;
using HDBYvv.Windows.Models;

namespace HDBYvv.Windows.Platforms;

public sealed class DouyuLiveProvider
{
    public static List<LiveCategory> GetCategories() =>
    [
        new("all", "热门", "douyu", ""),
        new("lol", "英雄联盟", "douyu", "LOL"),
        new("wzry", "王者荣耀", "douyu", "wzry"),
        new("dota2", "DOTA2", "douyu", "DOTA2"),
        new("yz", "颜值", "douyu", "yz")
    ];

    public async Task<List<LiveRoom>> GetRoomsAsync(string type, int page, CancellationToken ct)
    {
        string url = $"https://m.douyu.com/api/room/list?page={Math.Max(1, page)}&type={Uri.EscapeDataString(type ?? "")}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.MobileUa);
        using var resp = await SmartDnsHttp.DirectClient.SendAsync(req, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

        var rooms = new List<LiveRoom>();
        if (!doc.RootElement.TryGetProperty("data", out var data) || !data.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array)
            return rooms;

        foreach (var item in list.EnumerateArray())
        {
            string rid = GetStr(item, "rid");
            if (string.IsNullOrEmpty(rid)) continue;
            rooms.Add(new LiveRoom(
                "douyu",
                rid,
                rid,
                $"https://www.douyu.com/{rid}",
                GetStr(item, "roomName"),
                GetStr(item, "nickname"),
                GetStr(item, "roomSrc"),
                GetStr(item, "hn"),
                GetStr(item, "cateName")));
        }
        return rooms;
    }

    public async Task<ResolvedRoom> OpenRoomAsync(string input, CancellationToken ct)
    {
        string rid = new string(input.Where(char.IsDigit).ToArray());
        if (string.IsNullOrEmpty(rid))
            return new ResolvedRoom(new LiveRoom("douyu", input, input, "", "斗鱼直播", "", "", "", "斗鱼"), "", false, "", "hls", [], "", "https://www.douyu.com/", "", "无效的斗鱼房间号");

        string title = $"斗鱼直播间 {rid}";
        string anchor = "";
        string cover = "";
        string viewers = "";
        try
        {
            using var bReq = new HttpRequestMessage(HttpMethod.Get, $"https://www.douyu.com/betard/{rid}");
            bReq.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.DesktopUa);
            using var bResp = await SmartDnsHttp.DirectClient.SendAsync(bReq, ct).ConfigureAwait(false);
            using var bDoc = JsonDocument.Parse(await bResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (bDoc.RootElement.TryGetProperty("room", out var rObj))
            {
                title = GetStr(rObj, "room_name");
                anchor = GetStr(rObj, "nickname");
                cover = GetStr(rObj, "room_pic");
                viewers = GetStr(rObj, "room_biz_all");
            }
        }
        catch { }

        // Douyu stream URL via m.douyu.com requires dynamic JS sign; danmaku works live via wss://danmuproxy.douyu.com:8506/
        var room = new LiveRoom("douyu", rid, rid, $"https://www.douyu.com/{rid}", title, anchor, cover, viewers, "斗鱼");
        return new ResolvedRoom(room, rid, true, "", "hls", [], rid, $"https://www.douyu.com/{rid}", "",
            "斗鱼弹幕已就绪（实时 WebSocket 直连）；播放流需配合浏览器或外部源打开");
    }

    public static byte[] EncodeSttPacket(string body)
    {
        byte[] msg = Encoding.UTF8.GetBytes(body + "\0");
        int totalLen = 8 + msg.Length;
        byte[] pkt = new byte[4 + totalLen];
        BinaryPrimitives.WriteInt32LittleEndian(pkt.AsSpan(0, 4), totalLen);
        BinaryPrimitives.WriteInt32LittleEndian(pkt.AsSpan(4, 4), totalLen);
        BinaryPrimitives.WriteInt16LittleEndian(pkt.AsSpan(8, 2), 689); // client -> server
        pkt[10] = 0;
        pkt[11] = 0;
        Buffer.BlockCopy(msg, 0, pkt, 12, msg.Length);
        return pkt;
    }

    public static List<string> DecodeSttMessages(byte[] buf)
    {
        var result = new List<string>();
        int pos = 0;
        while (pos + 12 <= buf.Length)
        {
            int len = BinaryPrimitives.ReadInt32LittleEndian(buf.AsSpan(pos, 4));
            if (len < 8 || pos + 4 + len > buf.Length) break;
            int bodyLen = len - 8;
            string s = Encoding.UTF8.GetString(buf, pos + 12, bodyLen).TrimEnd('\0');
            if (!string.IsNullOrEmpty(s))
                result.Add(s);
            pos += 4 + len;
        }
        return result;
    }

    public static string? ExtractSttValue(string stt, string key)
    {
        var m = Regex.Match(stt, $@"(?:^|/){Regex.Escape(key)}@=([^/]*)");
        if (!m.Success) return null;
        return m.Groups[1].Value.Replace("@S", "/").Replace("@A", "@");
    }

    public async Task RunDanmakuStreamAsync(string roomId, Func<DanmakuMessage, Task> onMessage, CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri("wss://danmuproxy.douyu.com:8506/"), ct).ConfigureAwait(false);
        await ws.SendAsync(EncodeSttPacket($"type@=loginreq/roomid@={roomId}/"), WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
        await ws.SendAsync(EncodeSttPacket($"type@=joingroup/rid@={roomId}/gid@=-9999/"), WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);

        long now0 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await onMessage(new DanmakuMessage("dy-status", "status", "", "斗鱼弹幕已连接", null, null, now0)).ConfigureAwait(false);

        using var hbCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var hbTask = Task.Run(async () =>
        {
            var hb = EncodeSttPacket("type@=mrkl/");
            while (!hbCts.Token.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                await Task.Delay(TimeSpan.FromSeconds(45), hbCts.Token).ConfigureAwait(false);
                await ws.SendAsync(hb, WebSocketMessageType.Binary, true, hbCts.Token).ConfigureAwait(false);
            }
        }, hbCts.Token);

        var buf = new byte[32768];
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var res = await ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
                if (res.MessageType == WebSocketMessageType.Close) break;
                var chunk = new byte[res.Count];
                Buffer.BlockCopy(buf, 0, chunk, 0, res.Count);
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                foreach (var stt in DecodeSttMessages(chunk))
                {
                    if (ExtractSttValue(stt, "type") == "chatmsg")
                    {
                        string user = ExtractSttValue(stt, "nn") ?? "斗鱼水友";
                        string txt = ExtractSttValue(stt, "txt") ?? "";
                        if (!string.IsNullOrWhiteSpace(txt))
                            await onMessage(new DanmakuMessage($"{nowMs}-{Guid.NewGuid().ToString("N")[..6]}", "chat", user, txt, null, "#FFFFFF", nowMs)).ConfigureAwait(false);
                    }
                }
            }
        }
        finally
        {
            hbCts.Cancel();
            try { await hbTask.ConfigureAwait(false); } catch { }
        }
    }

    private static string GetStr(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(prop, out var el)) return "";
        return el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : el.ToString();
    }
}
