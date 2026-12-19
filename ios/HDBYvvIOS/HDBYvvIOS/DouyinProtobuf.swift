import Foundation
import zlib

enum Decompress {
    /// Decompresses RFC 1952 gzip OR RFC 1950 zlib payloads using libz (15 + 32 auto-detect).
    static func gunzipOrInflate(_ data: Data) -> Data {
        guard !data.isEmpty else { return data }
        return inflate(data, windowBits: 15 + 32) ?? inflate(data, windowBits: -15) ?? data
    }

    static func inflate(_ data: Data, windowBits: Int32) -> Data? {
        guard !data.isEmpty else { return nil }
        var stream = z_stream()
        let initStatus = inflateInit2_(&stream, windowBits, ZLIB_VERSION, Int32(MemoryLayout<z_stream>.size))
        guard initStatus == Z_OK else { return nil }
        defer { inflateEnd(&stream) }

        var output = Data(capacity: max(data.count * 2, 4096))
        let chunkSize = 16384
        var buffer = [UInt8](repeating: 0, count: chunkSize)

        let success = data.withUnsafeBytes { rawBuf -> Bool in
            guard let base = rawBuf.baseAddress else { return false }
            stream.next_in = UnsafeMutablePointer<Bytef>(mutating: base.assumingMemoryBound(to: Bytef.self))
            stream.avail_in = uInt(data.count)

            while true {
                let status: Int32 = buffer.withUnsafeMutableBytes { outBuf in
                    guard let outBase = outBuf.baseAddress else { return Z_MEM_ERROR }
                    stream.next_out = outBase.assumingMemoryBound(to: Bytef.self)
                    stream.avail_out = uInt(chunkSize)
                    return zlib.inflate(&stream, Z_NO_FLUSH)
                }

                let produced = chunkSize - Int(stream.avail_out)
                if produced > 0 {
                    output.append(contentsOf: buffer[0..<produced])
                }

                if status == Z_STREAM_END {
                    return true
                }
                if status != Z_OK {
                    return false
                }
            }
        }
        return success ? output : nil
    }
}

struct DouyinImResult {
    var messages: [DanmakuItem] = []
    var cursor: String = ""
    var internalExt: String = ""
    var fetchIntervalMs: Int = 1800
    var viewers: String? = nil
}

enum DouyinProtobuf {
    private static let chatMethods: Set<String> = [
        "WebcastChatMessage",
        "WebcastAudioChatMessage",
        "WebcastFriendChatMessage",
        "WebcastScreenChatMessage",
        "WebcastEmojiChatMessage"
    ]

    static func decodeImResponse(_ raw: Data, seenIds: inout Set<Int64>) -> DouyinImResult {
        var data = raw
        if isGzip(data) {
            data = Decompress.gunzipOrInflate(data)
        }
        let bytes = [UInt8](data)
        var result = DouyinImResult()
        var pos = 0

        while pos < bytes.count {
            guard let tag = readVarint(bytes, &pos) else { break }
            let fn = Int(tag >> 3)
            let wt = Int(tag & 7)

            if fn == 1 && wt == 2 {
                guard let len = readLength(bytes, &pos) else { break }
                let msgSlice = Array(bytes[pos..<(pos + len)])
                pos += len

                let env = parseEnvelope(msgSlice)
                if env.method.isEmpty || env.payload.isEmpty { continue }

                if env.msgId != 0 {
                    if !seenIds.insert(env.msgId).inserted {
                        continue
                    }
                    if seenIds.count > 2048, let first = seenIds.first {
                        seenIds.remove(first)
                    }
                }

                let shortMethod: String
                if let dot = env.method.lastIndex(of: ".") {
                    shortMethod = String(env.method[env.method.index(after: dot)...])
                } else {
                    shortMethod = env.method
                }

                if shortMethod == "WebcastRoomUserSeqMessage" {
                    if let v = parseUserSeq(env.payload) {
                        result.viewers = v
                    }
                } else if chatMethods.contains(shortMethod) {
                    if let dm = parseChatMessage(shortMethod: shortMethod, payload: env.payload) {
                        result.messages.append(dm)
                    }
                }
            } else if fn == 2 && wt == 2 {
                guard let s = readString(bytes, &pos) else { break }
                result.cursor = s
            } else if fn == 3 && wt == 0 {
                guard let v = readVarint(bytes, &pos) else { break }
                if v >= 500 && v <= 10000 {
                    result.fetchIntervalMs = Int(v)
                }
            } else if fn == 5 && wt == 2 {
                guard let s = readString(bytes, &pos) else { break }
                result.internalExt = s
            } else {
                if !skipField(bytes, &pos, wt) { break }
            }
        }
        return result
    }

    private static func isGzip(_ data: Data) -> Bool {
        data.count >= 2 && data[data.startIndex] == 0x1F && data[data.startIndex + 1] == 0x8B
    }

    private static func parseEnvelope(_ bytes: [UInt8]) -> (method: String, msgId: Int64, payload: [UInt8]) {
        var pos = 0
        var method = ""
        var msgId: Int64 = 0
        var payload: [UInt8] = []

        while pos < bytes.count {
            guard let tag = readVarint(bytes, &pos) else { break }
            let fn = Int(tag >> 3)
            let wt = Int(tag & 7)
            if fn == 1 && wt == 2 {
                guard let s = readString(bytes, &pos) else { break }
                method = s
            } else if fn == 2 && wt == 2 {
                guard let len = readLength(bytes, &pos) else { break }
                payload = Array(bytes[pos..<(pos + len)])
                pos += len
            } else if fn == 3 && wt == 0 {
                guard let v = readVarint(bytes, &pos) else { break }
                msgId = Int64(bitPattern: v)
            } else {
                if !skipField(bytes, &pos, wt) { break }
            }
        }
        return (method, msgId, payload)
    }

    private static func parseChatMessage(shortMethod: String, payload: [UInt8]) -> DanmakuItem? {
        let isEmoji = shortMethod == "WebcastEmojiChatMessage"
        let contentField = isEmoji ? 5 : 3
        var pos = 0
        var content = ""
        var user = ""
        var level: Int? = nil

        while pos < payload.count {
            guard let tag = readVarint(payload, &pos) else { break }
            let fn = Int(tag >> 3)
            let wt = Int(tag & 7)

            if fn == 2 && wt == 2 {
                guard let len = readLength(payload, &pos) else { break }
                let userSlice = Array(payload[pos..<(pos + len)])
                pos += len
                let parsedUser = parseUser(userSlice)
                user = parsedUser.nick
                level = parsedUser.level
            } else if fn == contentField && wt == 2 {
                guard let s = readString(payload, &pos) else { break }
                content = s
            } else if fn == 5 && wt == 2 && !isEmoji && content.isEmpty {
                guard let s = readString(payload, &pos) else { break }
                if !s.isEmpty { content = s }
            } else {
                if !skipField(payload, &pos, wt) { break }
            }
        }

        let trimmed = content.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        let colorHex: String
        if let lvl = level {
            if lvl >= 30 { colorHex = "#ff4d6d" }
            else if lvl >= 15 { colorHex = "#ffd166" }
            else { colorHex = "#ffffff" }
        } else {
            colorHex = "#ffffff"
        }
        return DanmakuItem(
            user: user.isEmpty ? "观众" : user,
            text: trimmed,
            level: level,
            colorHex: colorHex,
            createdAt: Date()
        )
    }

    private static func parseUser(_ bytes: [UInt8]) -> (nick: String, level: Int?) {
        var pos = 0
        var nick = ""
        var level: Int? = nil
        while pos < bytes.count {
            guard let tag = readVarint(bytes, &pos) else { break }
            let fn = Int(tag >> 3)
            let wt = Int(tag & 7)
            if fn == 3 && wt == 2 {
                guard let s = readString(bytes, &pos) else { break }
                nick = s
            } else if fn == 10 && wt == 2 {
                guard let len = readLength(bytes, &pos) else { break }
                let sub = Array(bytes[pos..<(pos + len)])
                pos += len
                var sp = 0
                while sp < sub.count {
                    guard let st = readVarint(sub, &sp) else { break }
                    let sfn = Int(st >> 3)
                    let swt = Int(st & 7)
                    if sfn == 6 && swt == 0 {
                        if let v = readVarint(sub, &sp) {
                            level = Int(v)
                        }
                    } else {
                        if !skipField(sub, &sp, swt) { break }
                    }
                }
            } else {
                if !skipField(bytes, &pos, wt) { break }
            }
        }
        return (nick, level)
    }

    private static func parseUserSeq(_ bytes: [UInt8]) -> String? {
        var pos = 0
        while pos < bytes.count {
            guard let tag = readVarint(bytes, &pos) else { break }
            let fn = Int(tag >> 3)
            let wt = Int(tag & 7)
            if fn == 3 && wt == 0 {
                guard let v = readVarint(bytes, &pos) else { return nil }
                if v >= 10000 {
                    return String(format: "%.1f万", Double(v) / 10000.0)
                }
                return "\(v)"
            } else if fn == 7 && wt == 2 {
                guard let s = readString(bytes, &pos) else { return nil }
                if !s.isEmpty { return s }
            } else {
                if !skipField(bytes, &pos, wt) { break }
            }
        }
        return nil
    }

    private static func readVarint(_ bytes: [UInt8], _ pos: inout Int) -> UInt64? {
        var result: UInt64 = 0
        var shift: UInt64 = 0
        while pos < bytes.count && shift < 64 {
            let b = bytes[pos]
            pos += 1
            result |= UInt64(b & 0x7F) << shift
            if (b & 0x80) == 0 { return result }
            shift += 7
        }
        return nil
    }

    private static func readLength(_ bytes: [UInt8], _ pos: inout Int) -> Int? {
        guard let raw = readVarint(bytes, &pos) else { return nil }
        let len = Int(raw)
        if len < 0 || pos + len > bytes.count { return nil }
        return len
    }

    private static func readString(_ bytes: [UInt8], _ pos: inout Int) -> String? {
        guard let len = readLength(bytes, &pos) else { return nil }
        let str = String(decoding: bytes[pos..<(pos + len)], as: UTF8.self)
        pos += len
        return str
    }

    private static func skipField(_ bytes: [UInt8], _ pos: inout Int, _ wireType: Int) -> Bool {
        switch wireType {
        case 0:
            return readVarint(bytes, &pos) != nil
        case 1:
            if pos + 8 > bytes.count { return false }
            pos += 8
            return true
        case 2:
            guard let len = readLength(bytes, &pos) else { return false }
            pos += len
            return true
        case 5:
            if pos + 4 > bytes.count { return false }
            pos += 4
            return true
        default:
            return false
        }
    }
}
