using System.Buffers.Binary;
using System.IO.Compression;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using HDBYvv.Windows.Core;
using HDBYvv.Windows.Models;

namespace HDBYvv.Windows.Platforms;

public sealed class BilibiliLiveProvider
{
    public static List<LiveCategory> GetCategories() =>
    [
        new("game", "网游", "bilibili", "2"),
        new("mobile", "手游", "bilibili", "3"),
        new("single", "单机", "bilibili", "6"),
        new("ent", "娱乐", "bilibili", "1"),
        new("vtuber", "虚拟", "bilibili", "9"),
        new("know", "知识", "bilibili", "11")
    ];

    public async Task<List<LiveRoom>> GetRoomsAsync(string parentAreaId, int page, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(parentAreaId)) parentAreaId = "2";
        string url = $"https://api.live.bilibili.com/room/v3/Area/getRoomList?platform=web&parent_area_id={parentAreaId}&cate_id=0&area_id=0&sort_type=online&page={Math.Max(1, page)}&page_size=20";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.DesktopUa);
        req.Headers.TryAddWithoutValidation("Referer", "https://live.bilibili.com/");
        using var resp = await SmartDnsHttp.DirectClient.SendAsync(req, ct).ConfigureAwait(false);
        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        var rooms = new List<LiveRoom>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data) || !data.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array)
            return rooms;

        foreach (var item in list.EnumerateArray())
        {
            string rid = item.TryGetProperty("roomid", out var rEl) ? rEl.ToString() : "";
            if (string.IsNullOrEmpty(rid)) continue;
            string title = GetStr(item, "title");
            string anchor = GetStr(item, "uname");
            string cover = GetStr(item, "cover");
            if (string.IsNullOrEmpty(cover)) cover = GetStr(item, "user_cover");
            string online = item.TryGetProperty("online", out var oEl) ? oEl.ToString() : "";
            string area = GetStr(item, "area_name");
            rooms.Add(new LiveRoom("bilibili", rid, rid, $"https://live.bilibili.com/{rid}", title, anchor, cover, online, area));
        }
        return rooms;
    }

    public async Task<ResolvedRoom> OpenRoomAsync(string roomIdInput, CancellationToken ct)
    {
        string rid = ExtractDigits(roomIdInput);
        if (string.IsNullOrEmpty(rid))
            return new ResolvedRoom(new LiveRoom("bilibili", roomIdInput, roomIdInput, "", "B站直播", "", "", "", "B站"), "", false, "", "hls", [], "", "https://live.bilibili.com/", "", "无效的 B站 房间号");

        string infoUrl = $"https://api.live.bilibili.com/room/v1/Room/get_info?room_id={rid}";
        using var infoReq = new HttpRequestMessage(HttpMethod.Get, infoUrl);
        infoReq.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.DesktopUa);
        infoReq.Headers.TryAddWithoutValidation("Referer", "https://live.bilibili.com/");
        using var infoResp = await SmartDnsHttp.DirectClient.SendAsync(infoReq, ct).ConfigureAwait(false);
        using var infoDoc = JsonDocument.Parse(await infoResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

        string realRoomId = rid;
        string title = $"B站直播间 {rid}";
        string cover = "";
        string viewers = "";
        bool isLive = true;
        if (infoDoc.RootElement.TryGetProperty("data", out var infoData) && infoData.ValueKind == JsonValueKind.Object)
        {
            if (infoData.TryGetProperty("room_id", out var rEl)) realRoomId = rEl.ToString();
            title = GetStr(infoData, "title");
            cover = GetStr(infoData, "user_cover");
            if (infoData.TryGetProperty("online", out var oEl)) viewers = oEl.ToString();
            if (infoData.TryGetProperty("live_status", out var lsEl)) isLive = lsEl.GetInt32() == 1;
        }

        string playUrl = $"https://api.live.bilibili.com/xlive/web-room/v2/index/getRoomPlayInfo?room_id={realRoomId}&protocol=0,1&format=0,1,2&codec=0&platform=web&qn=10000";
        using var playReq = new HttpRequestMessage(HttpMethod.Get, playUrl);
        playReq.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.DesktopUa);
        playReq.Headers.TryAddWithoutValidation("Referer", $"https://live.bilibili.com/{realRoomId}");
        using var playResp = await SmartDnsHttp.DirectClient.SendAsync(playReq, ct).ConfigureAwait(false);
        using var playDoc = JsonDocument.Parse(await playResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

        var variants = new List<StreamVariant>();
        if (playDoc.RootElement.TryGetProperty("data", out var pData)
            && pData.TryGetProperty("playurl_info", out var pui)
            && pui.TryGetProperty("playurl", out var pu)
            && pu.TryGetProperty("stream", out var streams)
            && streams.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in streams.EnumerateArray())
            {
                string proto = GetStr(s, "protocol_name"); // http_stream or http_hls
                if (!s.TryGetProperty("format", out var fmts) || fmts.ValueKind != JsonValueKind.Array) continue;
                foreach (var f in fmts.EnumerateArray())
                {
                    string fname = GetStr(f, "format_name");
                    if (!f.TryGetProperty("codec", out var codecs) || codecs.ValueKind != JsonValueKind.Array) continue;
                    foreach (var c in codecs.EnumerateArray())
                    {
                        string baseUrl = GetStr(c, "base_url");
                        if (!c.TryGetProperty("url_info", out var uis) || uis.ValueKind != JsonValueKind.Array) continue;
                        int idx = 0;
                        foreach (var ui in uis.EnumerateArray())
                        {
                            string host = GetStr(ui, "host");
                            string extra = GetStr(ui, "extra");
                            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(baseUrl)) continue;
                            string full = host + baseUrl + extra;
                            string fmt = proto.Contains("hls", StringComparison.OrdinalIgnoreCase) || fname.Contains("ts", StringComparison.OrdinalIgnoreCase) ? "hls" : "flv";
                            string label = $"{(fmt == "hls" ? "HLS" : "FLV")} ({fname}) 线路{++idx}";
                            variants.Add(new StreamVariant($"{fmt}_{fname}_{idx}", label, fmt, full));
                            if (idx >= 2) break;
                        }
                    }
                }
            }
        }

        var primary = variants.FirstOrDefault(v => v.Format == "hls") ?? variants.FirstOrDefault();
        var room = new LiveRoom("bilibili", realRoomId, rid, $"https://live.bilibili.com/{realRoomId}", title, "", cover, viewers, "B站");
        return new ResolvedRoom(room, realRoomId, isLive && primary != null, primary?.Url ?? "", primary?.Format ?? "hls", variants, realRoomId, $"https://live.bilibili.com/{realRoomId}", "",
            primary == null ? (isLive ? "未获取到 B站 播放流" : "主播当前未开播") : null);
    }

    public static byte[] EncodePacket(uint op, string jsonPayload)
    {
        byte[] body = Encoding.UTF8.GetBytes(jsonPayload);
        byte[] pkt = new byte[16 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(pkt.AsSpan(0, 4), (uint)pkt.Length);
        BinaryPrimitives.WriteUInt16BigEndian(pkt.AsSpan(4, 2), 16);
        BinaryPrimitives.WriteUInt16BigEndian(pkt.AsSpan(6, 2), 1);
        BinaryPrimitives.WriteUInt32BigEndian(pkt.AsSpan(8, 4), op);
        BinaryPrimitives.WriteUInt32BigEndian(pkt.AsSpan(12, 4), 1);
        Buffer.BlockCopy(body, 0, pkt, 16, body.Length);
        return pkt;
    }

    public static List<DanmakuMessage> DecodePackets(byte[] buffer, int depth = 0)
    {
        var list = new List<DanmakuMessage>();
        if (depth > 3) return list;
        int offset = 0;
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        while (offset + 16 <= buffer.Length)
        {
            uint packetLen = BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(offset, 4));
            ushort headerLen = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(offset + 4, 2));
            ushort protoVer = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(offset + 6, 2));
            uint op = BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(offset + 8, 4));
            if (packetLen < headerLen || offset + packetLen > buffer.Length) break;

            int bodyLen = (int)packetLen - headerLen;
            var body = new byte[bodyLen];
            Buffer.BlockCopy(buffer, offset + headerLen, body, 0, bodyLen);
            offset += (int)packetLen;

            if (op == 5)
            {
                if (protoVer == 2)
                {
                    try
                    {
                        using var ms = new MemoryStream(body);
                        using var zs = new ZLibStream(ms, CompressionMode.Decompress);
                        using var outMs = new MemoryStream();
                        zs.CopyTo(outMs);
                        list.AddRange(DecodePackets(outMs.ToArray(), depth + 1));
                    }
                    catch { }
                }
                else if (protoVer == 0 || protoVer == 1)
                {
                    try
                    {
                        string text = Encoding.UTF8.GetString(body);
                        using var doc = JsonDocument.Parse(text);
                        string cmd = GetStr(doc.RootElement, "cmd");
                        if (cmd.StartsWith("DANMU_MSG", StringComparison.Ordinal) && doc.RootElement.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Array && info.GetArrayLength() >= 3)
                        {
                            string msg = info[1].GetString() ?? "";
                            string user = info[2].ValueKind == JsonValueKind.Array && info[2].GetArrayLength() >= 2 ? (info[2][1].GetString() ?? "B站用户") : "B站用户";
                            if (!string.IsNullOrWhiteSpace(msg))
                                list.Add(new DanmakuMessage($"{nowMs}-{Guid.NewGuid().ToString("N")[..6]}", "chat", user, msg, null, "#FFFFFF", nowMs));
                        }
                    }
                    catch { }
                }
            }
            else if (op == 8)
            {
                list.Add(new DanmakuMessage("bili-auth", "status", "", "B站弹幕已连接", null, null, nowMs));
            }
        }
        return list;
    }

    public async Task RunDanmakuStreamAsync(string roomId, Func<DanmakuMessage, Task> onMessage, CancellationToken ct)
    {
        // Load recent history first
        try
        {
            using var hReq = new HttpRequestMessage(HttpMethod.Get, $"https://api.live.bilibili.com/xlive/web-room/v1/dM/gethistory?roomid={roomId}");
            hReq.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.DesktopUa);
            hReq.Headers.TryAddWithoutValidation("Referer", $"https://live.bilibili.com/{roomId}");
            using var hResp = await SmartDnsHttp.DirectClient.SendAsync(hReq, ct).ConfigureAwait(false);
            using var hDoc = JsonDocument.Parse(await hResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (hDoc.RootElement.TryGetProperty("data", out var d) && d.TryGetProperty("room", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                foreach (var it in arr.EnumerateArray())
                {
                    string txt = GetStr(it, "text");
                    string user = GetStr(it, "nickname");
                    if (!string.IsNullOrWhiteSpace(txt))
                        await onMessage(new DanmakuMessage($"{nowMs}-{Guid.NewGuid().ToString("N")[..6]}", "chat", user, txt, null, "#FFFFFF", nowMs)).ConfigureAwait(false);
                }
            }
        }
        catch { }

        string token = "";
        string wsHost = "broadcastlv.chat.bilibili.com";
        try
        {
            using var tReq = new HttpRequestMessage(HttpMethod.Get, $"https://api.live.bilibili.com/xlive/web-room/v1/index/getDanmuInfo?id={roomId}&type=0&web_location=444.8");
            tReq.Headers.TryAddWithoutValidation("User-Agent", SmartDnsHttp.DesktopUa);
            tReq.Headers.TryAddWithoutValidation("Referer", $"https://live.bilibili.com/{roomId}");
            using var tResp = await SmartDnsHttp.DirectClient.SendAsync(tReq, ct).ConfigureAwait(false);
            using var tDoc = JsonDocument.Parse(await tResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (tDoc.RootElement.TryGetProperty("data", out var td))
            {
                token = GetStr(td, "token");
                if (td.TryGetProperty("host_list", out var hl) && hl.ValueKind == JsonValueKind.Array && hl.GetArrayLength() > 0)
                    wsHost = GetStr(hl[0], "host");
            }
        }
        catch { }

        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", "https://live.bilibili.com");
        await ws.ConnectAsync(new Uri($"wss://{wsHost}/sub"), ct).ConfigureAwait(false);

        string authJson = JsonSerializer.Serialize(new
        {
            uid = 0,
            roomid = long.TryParse(roomId, out var rNum) ? rNum : 0,
            protover = 2,
            platform = "web",
            type = 2,
            key = token
        });
        await ws.SendAsync(EncodePacket(7, authJson), WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);

        using var hbCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var hbTask = Task.Run(async () =>
        {
            var hb = EncodePacket(2, "");
            while (!hbCts.Token.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), hbCts.Token).ConfigureAwait(false);
                await ws.SendAsync(hb, WebSocketMessageType.Binary, true, hbCts.Token).ConfigureAwait(false);
            }
        }, hbCts.Token);

        var recvBuf = new byte[65536];
        using var frameMs = new MemoryStream();
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                frameMs.SetLength(0);
                WebSocketReceiveResult res;
                do
                {
                    res = await ws.ReceiveAsync(recvBuf, ct).ConfigureAwait(false);
                    if (res.MessageType == WebSocketMessageType.Close) return;
                    frameMs.Write(recvBuf, 0, res.Count);
                } while (!res.EndOfMessage);

                foreach (var msg in DecodePackets(frameMs.ToArray()))
                    await onMessage(msg).ConfigureAwait(false);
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

    private static string ExtractDigits(string input)
    {
        var sb = new StringBuilder();
        foreach (var ch in input)
            if (char.IsDigit(ch)) sb.Append(ch);
        return sb.ToString();
    }
}
