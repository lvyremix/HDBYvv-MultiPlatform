using System.IO.Compression;
using System.Text;
using HDBYvv.Windows.Models;

namespace HDBYvv.Windows.Core;

public static class DouyinProtobuf
{
    private static readonly HashSet<string> ChatMethods = new(StringComparer.Ordinal)
    {
        "WebcastChatMessage",
        "WebcastAudioChatMessage",
        "WebcastFriendChatMessage",
        "WebcastScreenChatMessage"
    };

    public static byte[] DecompressIfGzip(byte[] data)
    {
        if (data.Length >= 2 && data[0] == 0x1F && data[1] == 0x8B)
        {
            try
            {
                using var ms = new MemoryStream(data);
                using var gz = new GZipStream(ms, CompressionMode.Decompress);
                using var outMs = new MemoryStream();
                gz.CopyTo(outMs);
                return outMs.ToArray();
            }
            catch
            {
                return data;
            }
        }
        return data;
    }

    public static ulong ReadVarint(ReadOnlySpan<byte> buf, ref int pos)
    {
        ulong result = 0;
        int shift = 0;
        while (pos < buf.Length)
        {
            byte b = buf[pos++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return result;
            shift += 7;
            if (shift > 63)
                throw new InvalidDataException("Protobuf varint overflow");
        }
        throw new EndOfStreamException("Unexpected end of protobuf varint");
    }

    public static void SkipField(ReadOnlySpan<byte> buf, ref int pos, int wireType)
    {
        switch (wireType)
        {
            case 0:
                _ = ReadVarint(buf, ref pos);
                break;
            case 1:
                pos += 8;
                break;
            case 2:
                int len = (int)ReadVarint(buf, ref pos);
                if (len < 0 || pos + len > buf.Length)
                    throw new EndOfStreamException("Invalid protobuf length");
                pos += len;
                break;
            case 5:
                pos += 4;
                break;
            default:
                throw new InvalidDataException($"Unsupported protobuf wire type: {wireType}");
        }
    }

    public static (List<DanmakuMessage> Messages, string Cursor, string InternalExt, int FetchIntervalMs, string? Viewers)
        DecodeImResponse(byte[] rawBytes, HashSet<long>? seenMsgIds = null)
    {
        var data = DecompressIfGzip(rawBytes);
        ReadOnlySpan<byte> span = data;
        int pos = 0;
        string cursor = "";
        string internalExt = "";
        int fetchInterval = 1000;
        string? viewers = null;
        var outMsgs = new List<DanmakuMessage>();
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        while (pos < span.Length)
        {
            ulong tag = ReadVarint(span, ref pos);
            int fn = (int)(tag >> 3);
            int wt = (int)(tag & 7);

            if (fn == 1 && wt == 2)
            {
                int len = (int)ReadVarint(span, ref pos);
                if (len < 0 || pos + len > span.Length) break;
                var msgChunk = span.Slice(pos, len);
                pos += len;

                var (method, msgId, payloadOffset, payloadLen) = ParseMessageEnvelope(msgChunk);
                if (string.IsNullOrWhiteSpace(method) || payloadLen <= 0)
                    continue;
                var payload = msgChunk.Slice(payloadOffset, payloadLen);

                if (msgId != 0 && seenMsgIds != null)
                {
                    if (!seenMsgIds.Add(msgId))
                        continue;
                    if (seenMsgIds.Count > 2048)
                        seenMsgIds.Remove(seenMsgIds.First());
                }

                int dot = method.LastIndexOf('.');
                string shortMethod = dot >= 0 ? method[(dot + 1)..] : method;

                if (shortMethod == "WebcastRoomUserSeqMessage")
                {
                    var v = ParseUserSeq(payload);
                    if (!string.IsNullOrWhiteSpace(v))
                        viewers = v;
                }
                else if (ChatMethods.Contains(shortMethod) || shortMethod == "WebcastEmojiChatMessage")
                {
                    var dm = ParseChatMessage(shortMethod, msgId, payload, nowMs);
                    if (dm != null)
                        outMsgs.Add(dm);
                }
            }
            else if (fn == 2 && wt == 2)
            {
                int len = (int)ReadVarint(span, ref pos);
                if (len < 0 || pos + len > span.Length) break;
                cursor = Encoding.UTF8.GetString(span.Slice(pos, len));
                pos += len;
            }
            else if (fn == 3 && wt == 0)
            {
                ulong v = ReadVarint(span, ref pos);
                if (v >= 500 && v <= 10000)
                    fetchInterval = (int)v;
            }
            else if (fn == 5 && wt == 2)
            {
                int len = (int)ReadVarint(span, ref pos);
                if (len < 0 || pos + len > span.Length) break;
                internalExt = Encoding.UTF8.GetString(span.Slice(pos, len));
                pos += len;
            }
            else
            {
                SkipField(span, ref pos, wt);
            }
        }

        return (outMsgs, cursor, internalExt, fetchInterval, viewers);
    }

    private static (string Method, long MsgId, int PayloadOffset, int PayloadLen) ParseMessageEnvelope(ReadOnlySpan<byte> chunk)
    {
        int pos = 0;
        string method = "";
        long msgId = 0;
        int payloadOffset = 0;
        int payloadLen = 0;
        while (pos < chunk.Length)
        {
            ulong tag = ReadVarint(chunk, ref pos);
            int fn = (int)(tag >> 3);
            int wt = (int)(tag & 7);
            if (fn == 1 && wt == 2)
            {
                int len = (int)ReadVarint(chunk, ref pos);
                if (len < 0 || pos + len > chunk.Length) break;
                method = Encoding.UTF8.GetString(chunk.Slice(pos, len));
                pos += len;
            }
            else if (fn == 2 && wt == 2)
            {
                int len = (int)ReadVarint(chunk, ref pos);
                if (len < 0 || pos + len > chunk.Length) break;
                payloadOffset = pos;
                payloadLen = len;
                pos += len;
            }
            else if (fn == 3 && wt == 0)
            {
                msgId = (long)ReadVarint(chunk, ref pos);
            }
            else
            {
                SkipField(chunk, ref pos, wt);
            }
        }
        return (method, msgId, payloadOffset, payloadLen);
    }

    private static DanmakuMessage? ParseChatMessage(string shortMethod, long msgId, ReadOnlySpan<byte> payload, long nowMs)
    {
        bool isEmoji = shortMethod == "WebcastEmojiChatMessage";
        int contentField = isEmoji ? 5 : 3;
        int pos = 0;
        string content = "";
        string richFallback = "";
        string user = "";
        int? level = null;

        while (pos < payload.Length)
        {
            ulong tag = ReadVarint(payload, ref pos);
            int fn = (int)(tag >> 3);
            int wt = (int)(tag & 7);

            if (fn == 2 && wt == 2)
            {
                int len = (int)ReadVarint(payload, ref pos);
                if (len < 0 || pos + len > payload.Length) break;
                (user, level) = ParseUser(payload.Slice(pos, len));
                pos += len;
            }
            else if (fn == contentField && wt == 2)
            {
                int len = (int)ReadVarint(payload, ref pos);
                if (len < 0 || pos + len > payload.Length) break;
                content = Encoding.UTF8.GetString(payload.Slice(pos, len)).Trim();
                pos += len;
            }
            else if (wt == 2 && ((!isEmoji && (fn == 22 || fn == 40 || fn == 41)) || (isEmoji && fn == 4)))
            {
                int len = (int)ReadVarint(payload, ref pos);
                if (len < 0 || pos + len > payload.Length) break;
                if (string.IsNullOrEmpty(richFallback))
                    richFallback = ExtractRichText(payload.Slice(pos, len));
                pos += len;
            }
            else
            {
                SkipField(payload, ref pos, wt);
            }
        }

        string text = !string.IsNullOrWhiteSpace(content) ? content : richFallback;
        if (string.IsNullOrWhiteSpace(text))
            return null;

        string id = msgId != 0 ? msgId.ToString() : $"{nowMs}-{Guid.NewGuid().ToString("N")[..6]}";
        return new DanmakuMessage(id, "chat", string.IsNullOrWhiteSpace(user) ? "抖音用户" : user, text, level, "#FFFFFF", nowMs);
    }

    private static (string Nickname, int? Level) ParseUser(ReadOnlySpan<byte> userBytes)
    {
        int pos = 0;
        string nickname = "";
        int? level = null;
        while (pos < userBytes.Length)
        {
            ulong tag = ReadVarint(userBytes, ref pos);
            int fn = (int)(tag >> 3);
            int wt = (int)(tag & 7);
            if (fn == 3 && wt == 2)
            {
                int len = (int)ReadVarint(userBytes, ref pos);
                if (len < 0 || pos + len > userBytes.Length) break;
                nickname = Encoding.UTF8.GetString(userBytes.Slice(pos, len));
                pos += len;
            }
            else if (fn == 6 && wt == 0)
            {
                ulong lv = ReadVarint(userBytes, ref pos);
                if (lv < 200) level = (int)lv;
            }
            else if (fn == 23 && wt == 2)
            {
                int len = (int)ReadVarint(userBytes, ref pos);
                if (len < 0 || pos + len > userBytes.Length) break;
                var badge = userBytes.Slice(pos, len);
                pos += len;
                int bp = 0;
                while (bp < badge.Length)
                {
                    ulong btag = ReadVarint(badge, ref bp);
                    int bfn = (int)(btag >> 3);
                    int bwt = (int)(btag & 7);
                    if (bfn == 6 && bwt == 0)
                    {
                        ulong blv = ReadVarint(badge, ref bp);
                        if (blv < 200) level = (int)blv;
                    }
                    else
                    {
                        SkipField(badge, ref bp, bwt);
                    }
                }
            }
            else
            {
                SkipField(userBytes, ref pos, wt);
            }
        }
        return (nickname, level);
    }

    private static string ExtractRichText(ReadOnlySpan<byte> rich)
    {
        var sb = new StringBuilder();
        int pos = 0;
        while (pos < rich.Length)
        {
            ulong tag = ReadVarint(rich, ref pos);
            int fn = (int)(tag >> 3);
            int wt = (int)(tag & 7);
            if (fn == 4 && wt == 2)
            {
                int len = (int)ReadVarint(rich, ref pos);
                if (len < 0 || pos + len > rich.Length) break;
                var piece = rich.Slice(pos, len);
                pos += len;
                int pp = 0;
                while (pp < piece.Length)
                {
                    ulong ptag = ReadVarint(piece, ref pp);
                    int pfn = (int)(ptag >> 3);
                    int pwt = (int)(ptag & 7);
                    if (pfn == 3 && pwt == 2)
                    {
                        int plen = (int)ReadVarint(piece, ref pp);
                        if (plen < 0 || pp + plen > piece.Length) break;
                        sb.Append(Encoding.UTF8.GetString(piece.Slice(pp, plen)));
                        pp += plen;
                    }
                    else if (pfn == 8 && pwt == 2)
                    {
                        SkipField(piece, ref pp, pwt);
                        sb.Append("[表情]");
                    }
                    else
                    {
                        SkipField(piece, ref pp, pwt);
                    }
                }
            }
            else
            {
                SkipField(rich, ref pos, wt);
            }
        }
        return sb.ToString().Trim();
    }

    private static string? ParseUserSeq(ReadOnlySpan<byte> payload)
    {
        int pos = 0;
        long total = 0;
        string totalStr = "";
        while (pos < payload.Length)
        {
            ulong tag = ReadVarint(payload, ref pos);
            int fn = (int)(tag >> 3);
            int wt = (int)(tag & 7);
            if (fn == 3 && wt == 0)
            {
                total = (long)ReadVarint(payload, ref pos);
            }
            else if (fn == 9 && wt == 2)
            {
                int len = (int)ReadVarint(payload, ref pos);
                if (len < 0 || pos + len > payload.Length) break;
                totalStr = Encoding.UTF8.GetString(payload.Slice(pos, len));
                pos += len;
            }
            else
            {
                SkipField(payload, ref pos, wt);
            }
        }
        if (total > 0) return total.ToString();
        return string.IsNullOrWhiteSpace(totalStr) ? null : totalStr;
    }
}
