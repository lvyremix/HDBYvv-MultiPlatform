using System.IO.Compression;
using System.Text;
using HDBYvv.Windows.Core;
using HDBYvv.Windows.Platforms;
using HDBYvv.Windows.Server;

var runLive = args.Contains("--live");
int passed = 0;

void Assert(bool cond, string name)
{
    if (!cond) throw new Exception($"FAIL: {name}");
    Console.WriteLine($"[PASS] {name}");
    passed++;
}

byte[] EncodeVarint(ulong v)
{
    var list = new List<byte>();
    while (true)
    {
        byte b = (byte)(v & 0x7F);
        v >>= 7;
        if (v != 0) b |= 0x80;
        list.Add(b);
        if (v == 0) break;
    }
    return list.ToArray();
}

byte[] FieldBytes(int fn, byte[] data)
{
    var ms = new MemoryStream();
    ms.Write(EncodeVarint((ulong)((fn << 3) | 2)));
    ms.Write(EncodeVarint((ulong)data.Length));
    ms.Write(data);
    return ms.ToArray();
}

byte[] FieldVarint(int fn, ulong v)
{
    var ms = new MemoryStream();
    ms.Write(EncodeVarint((ulong)(fn << 3)));
    ms.Write(EncodeVarint(v));
    return ms.ToArray();
}

// 1. Test Protobuf Chat + ScreenChat + User + UserSeq + Gzip
{
    var user = FieldBytes(3, Encoding.UTF8.GetBytes("测试用户")).Concat(FieldVarint(6, 12)).ToArray();
    var chatPayload = FieldBytes(2, user).Concat(FieldBytes(3, Encoding.UTF8.GetBytes("你好抖音弹幕"))).ToArray();
    var msg1 = FieldBytes(1, Encoding.UTF8.GetBytes("WebcastChatMessage"))
        .Concat(FieldBytes(2, chatPayload))
        .Concat(FieldVarint(3, 10001)).ToArray();

    var screenPayload = FieldBytes(2, user).Concat(FieldBytes(3, Encoding.UTF8.GetBytes("飘屏消息测试"))).ToArray();
    var msg2 = FieldBytes(1, Encoding.UTF8.GetBytes("WebcastScreenChatMessage"))
        .Concat(FieldBytes(2, screenPayload))
        .Concat(FieldVarint(3, 10002)).ToArray();

    var seqPayload = FieldVarint(3, 8888);
    var msg3 = FieldBytes(1, Encoding.UTF8.GetBytes("WebcastRoomUserSeqMessage"))
        .Concat(FieldBytes(2, seqPayload)).ToArray();

    var respBytes = FieldBytes(1, msg1)
        .Concat(FieldBytes(1, msg2))
        .Concat(FieldBytes(1, msg3))
        .Concat(FieldBytes(2, Encoding.UTF8.GetBytes("cur-1")))
        .Concat(FieldVarint(3, 1500))
        .Concat(FieldBytes(5, Encoding.UTF8.GetBytes("ext-1"))).ToArray();

    using var gzMs = new MemoryStream();
    using (var gz = new GZipStream(gzMs, CompressionMode.Compress, leaveOpen: true))
        gz.Write(respBytes);
    var gzipped = gzMs.ToArray();

    var seen = new HashSet<long>();
    var decoded = DouyinProtobuf.DecodeImResponse(gzipped, seen);
    Assert(decoded.Messages.Count == 2, "Protobuf decodes Chat + ScreenChat from gzip");
    Assert(decoded.Messages[0].User == "测试用户" && decoded.Messages[0].Text == "你好抖音弹幕" && decoded.Messages[0].Level == 12, "Protobuf user, level & content");
    Assert(decoded.Cursor == "cur-1" && decoded.InternalExt == "ext-1" && decoded.FetchIntervalMs == 1500, "Protobuf cursor, ext, interval");
    Assert(decoded.Viewers == "8888", "Protobuf RoomUserSeq viewers");

    var dedup = DouyinProtobuf.DecodeImResponse(respBytes, seen);
    Assert(dedup.Messages.Count == 0, "Protobuf msgId deduplication");
}

// 2. Test Douyu STT framing
{
    var pkt = DouyuLiveProvider.EncodeSttPacket("type@=chatmsg/nn@=主播/txt@=hello@Sworld/");
    var msgs = DouyuLiveProvider.DecodeSttMessages(pkt);
    Assert(msgs.Count == 1, "Douyu STT packet decode");
    Assert(DouyuLiveProvider.ExtractSttValue(msgs[0], "nn") == "主播", "Douyu STT nn extract");
    Assert(DouyuLiveProvider.ExtractSttValue(msgs[0], "txt") == "hello/world", "Douyu STT @S unescape");
}

// 3. Test Bilibili packet framing (zlib compressed Op=5)
{
    var json = "{\"cmd\":\"DANMU_MSG\",\"info\":[[],\"B站测试弹幕\",[123,\"小明\"]]}";
    var inner = BilibiliLiveProvider.EncodePacket(5, json);
    using var ms = new MemoryStream();
    using (var zs = new ZLibStream(ms, CompressionMode.Compress, leaveOpen: true))
        zs.Write(inner);
    var zbytes = ms.ToArray();
    var outer = new byte[16 + zbytes.Length];
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(outer.AsSpan(0, 4), (uint)outer.Length);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(4, 2), 16);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(outer.AsSpan(6, 2), 2);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(outer.AsSpan(8, 4), 5);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(outer.AsSpan(12, 4), 1);
    Buffer.BlockCopy(zbytes, 0, outer, 16, zbytes.Length);
    var decoded = BilibiliLiveProvider.DecodePackets(outer);
    Assert(decoded.Count == 1 && decoded[0].User == "小明" && decoded[0].Text == "B站测试弹幕", "Bilibili zlib Op=5 DANMU_MSG decode");
}

// 4. Test M3U & M3U8 proxy rewriter
{
    var m3u = "#EXTM3U\n#EXTINF:-1 group-title=\"央视\",CCTV-1\nhttp://example.com/cctv1.m3u8\n";
    var parsed = IptvProvider.ParseM3u(m3u);
    Assert(parsed.Count == 1 && parsed[0].Title == "CCTV-1" && parsed[0].Category == "央视", "IPTV M3U parse");

    var m3u8 = "#EXTM3U\n#EXT-X-KEY:METHOD=AES-128,URI=\"key.bin\"\nseg_001.ts\n";
    var rw = LocalWebServer.RewriteM3u8Playlist(m3u8, new Uri("http://pull.douyincdn.com/live/stream.m3u8"), "douyin");
    Assert(rw.Contains("/api/proxy/stream?platform=douyin&url=http%3A%2F%2Fpull.douyincdn.com%2Flive%2Fseg_001.ts"), "M3U8 segment proxy rewrite");
    Assert(rw.Contains("URI=\"/api/proxy/stream?platform=douyin&url=http%3A%2F%2Fpull.douyincdn.com%2Flive%2Fkey.bin\""), "M3U8 URI attribute proxy rewrite");
}

// 5. Optional Live China Network Integration Test
if (runLive)
{
    var dy = new DouyinLiveProvider();
    var rooms = await dy.GetRoomsAsync("partition=720&partition_type=1", 1, "", CancellationToken.None);
    Assert(rooms.Count > 0, $"Live Douyin room list ({rooms.Count} rooms)");

    var opened = await dy.OpenRoomAsync(rooms[0].Url, "", CancellationToken.None);
    Assert(opened.IsLive && !string.IsNullOrEmpty(opened.PlayUrl) && opened.Variants.Count > 0,
        $"Live Douyin open room {opened.InternalRoomId} ({opened.Variants.Count} variants)");

    var seen = new HashSet<long>();
    int totalChats = 0;
    string cursor = "", ext = "";
    for (int i = 0; i < 3; i++)
    {
        var dm = await dy.PollDanmakuAsync(opened.DanmakuRoomId, cursor, ext, opened.Referer, "", seen, CancellationToken.None);
        cursor = dm.Cursor;
        ext = dm.InternalExt;
        totalChats += dm.Messages.Count;
        await Task.Delay(800);
    }
    Assert(totalChats > 0, $"Live Douyin danmaku poll ({totalChats} real chat messages)");
}

Console.WriteLine($"[ALL PASS] {passed} tests succeeded.");
