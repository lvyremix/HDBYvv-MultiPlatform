import Foundation

// MARK: - Douyin
enum DouyinProvider {
    static func fetchHotRooms(page: Int = 1) async throws -> [LiveRoomItem] {
        let cookie = await SmartNetwork.ensureDouyinCookie()
        let offset = max(0, (page - 1) * 15)
        let url = "https://live.douyin.com/webcast/web/partition/detail/room/v2/?aid=6383&app_name=douyin_web&live_id=1&device_platform=web&language=zh-CN&enter_from=page_refresh&cookie_enabled=true&partition=720&partition_type=4&req_from=2&count=15&offset=\(offset)"
        let json = try await SmartNetwork.getJSON(url: url, headers: [
            "Referer": "https://live.douyin.com/",
            "Cookie": cookie
        ])
        let dataObj = json["data"] as? [String: Any] ?? [:]
        let items = dataObj["data"] as? [[String: Any]] ?? []
        var rooms: [LiveRoomItem] = []
        for item in items {
            let room = item["room"] as? [String: Any] ?? [:]
            let webRid = (item["web_rid"] as? String) ?? (room["id_str"] as? String) ?? ""
            guard !webRid.isEmpty else { continue }
            let title = (room["title"] as? String) ?? "抖音直播"
            let owner = room["owner"] as? [String: Any] ?? [:]
            let anchor = (owner["nickname"] as? String) ?? "主播"
            let coverObj = room["cover"] as? [String: Any] ?? [:]
            let urlList = coverObj["url_list"] as? [String] ?? []
            let viewers = formatViewers(room)
            rooms.append(LiveRoomItem(
                platform: .douyin,
                roomId: webRid,
                title: title,
                anchor: anchor,
                coverUrl: urlList.first ?? "",
                viewers: viewers,
                category: "抖音热门"
            ))
        }
        return rooms
    }

    static func openRoom(roomId: String) async throws -> LiveRoomDetail {
        let cookie = await SmartNetwork.ensureDouyinCookie()
        let webReferer = "https://live.douyin.com/\(roomId)"

        // Attempt 1: web/enter
        let enterUrl = "https://live.douyin.com/webcast/room/web/enter/?aid=6383&app_name=douyin_web&live_id=1&device_platform=web&language=zh-CN&cookie_enabled=true&web_rid=\(roomId)"
        if let json = try? await SmartNetwork.getJSON(url: enterUrl, headers: [
            "Referer": webReferer,
            "Cookie": cookie
        ]), let detail = parseEnterResponse(json, fallbackRoomId: roomId, cookie: cookie, referer: webReferer), !detail.lines.isEmpty {
            return detail
        }

        // Attempt 2: webcast.amemv.com reflow/info fallback
        let reflowUrl = "https://webcast.amemv.com/webcast/room/reflow/info/?type_id=0&live_id=1&room_id=\(roomId)&app_id=1128"
        let json = try await SmartNetwork.getJSON(url: reflowUrl, headers: [
            "Referer": "https://live.douyin.com/",
            "Cookie": cookie
        ])
        if let detail = parseReflowResponse(json, fallbackRoomId: roomId, cookie: cookie, referer: "https://live.douyin.com/") {
            return detail
        }
        throw URLError(.resourceUnavailable)
    }

    private static func parseEnterResponse(_ json: [String: Any], fallbackRoomId: String, cookie: String, referer: String) -> LiveRoomDetail? {
        guard let dataObj = json["data"] as? [String: Any],
              let list = dataObj["data"] as? [[String: Any]],
              let room = list.first else { return nil }
        let user = dataObj["user"] as? [String: Any] ?? room["owner"] as? [String: Any] ?? [:]
        return buildDetail(room: room, owner: user, webRid: fallbackRoomId, cookie: cookie, referer: referer)
    }

    private static func parseReflowResponse(_ json: [String: Any], fallbackRoomId: String, cookie: String, referer: String) -> LiveRoomDetail? {
        guard let dataObj = json["data"] as? [String: Any],
              let room = dataObj["room"] as? [String: Any] else { return nil }
        let owner = room["owner"] as? [String: Any] ?? [:]
        let webRid = (owner["web_rid"] as? String) ?? fallbackRoomId
        return buildDetail(room: room, owner: owner, webRid: webRid, cookie: cookie, referer: referer)
    }

    private static func buildDetail(room: [String: Any], owner: [String: Any], webRid: String, cookie: String, referer: String) -> LiveRoomDetail {
        let internalId = (room["id_str"] as? String) ?? "\(room["id"] ?? webRid)"
        let title = (room["title"] as? String) ?? "抖音直播"
        let anchor = (owner["nickname"] as? String) ?? "主播"
        let status = (room["status"] as? Int) ?? 2
        let headers = ["Referer": referer, "User-Agent": SmartNetwork.desktopUA]
        var lines: [StreamQualityLine] = []

        if let streamUrl = room["stream_url"] as? [String: Any] {
            if let hlsMap = streamUrl["hls_pull_url_map"] as? [String: String] {
                let order = ["FULL_HD1": "蓝光", "HD1": "超清", "SD2": "高清", "SD1": "标清", "ORIGIN": "原画"]
                for (k, label) in order {
                    if let u = hlsMap[k], !u.isEmpty {
                        lines.append(StreamQualityLine(label: "HLS \(label)", url: u, headers: headers))
                    }
                }
                for (k, u) in hlsMap where order[k] == nil && !u.isEmpty {
                    lines.append(StreamQualityLine(label: "HLS \(k)", url: u, headers: headers))
                }
            }
            if let hls = streamUrl["hls_pull_url"] as? String, !hls.isEmpty,
               !lines.contains(where: { $0.url == hls }) {
                lines.append(StreamQualityLine(label: "HLS 默认", url: hls, headers: headers))
            }
            if lines.isEmpty, let flv = streamUrl["flv_pull_url"] as? [String: String] {
                for (k, u) in flv where !u.isEmpty {
                    lines.append(StreamQualityLine(label: "FLV \(k)", url: u, headers: headers))
                }
            }
        }

        return LiveRoomDetail(
            platform: .douyin,
            roomId: webRid,
            internalRoomId: internalId,
            title: title,
            anchor: anchor,
            viewers: formatViewers(room),
            isLive: status == 2 || !lines.isEmpty,
            lines: lines,
            referer: referer,
            cookie: cookie
        )
    }

    static func pollDanmaku(
        internalRoomId: String,
        webRid: String,
        cursor: String,
        internalExt: String,
        seenIds: inout Set<Int64>
    ) async -> DouyinImResult {
        let cookie = await SmartNetwork.ensureDouyinCookie()
        var comps = URLComponents(string: "https://live.douyin.com/webcast/im/fetch/")!
        comps.queryItems = [
            URLQueryItem(name: "aid", value: "6383"),
            URLQueryItem(name: "app_name", value: "douyin_web"),
            URLQueryItem(name: "live_id", value: "1"),
            URLQueryItem(name: "device_platform", value: "web"),
            URLQueryItem(name: "language", value: "zh-CN"),
            URLQueryItem(name: "cookie_enabled", value: "true"),
            URLQueryItem(name: "version_code", value: "180800"),
            URLQueryItem(name: "webcast_sdk_version", value: "1.0.14-beta.0"),
            URLQueryItem(name: "update_version_code", value: "1.0.14-beta.0"),
            URLQueryItem(name: "resp_content_type", value: "protobuf"),
            URLQueryItem(name: "did_rule", value: "3"),
            URLQueryItem(name: "fetch_rule", value: "2"),
            URLQueryItem(name: "room_id", value: internalRoomId),
            URLQueryItem(name: "cursor", value: cursor),
            URLQueryItem(name: "internal_ext", value: internalExt),
            URLQueryItem(name: "user_unique_id", value: "\(Int64.random(in: 7_000_000_000_000_000_000...7_500_000_000_000_000_000))")
        ]
        guard let urlStr = comps.url?.absoluteString else { return DouyinImResult() }
        do {
            let (data, http) = try await SmartNetwork.getData(url: urlStr, headers: [
                "Accept": "application/x-protobuf,*/*",
                "Origin": "https://live.douyin.com",
                "Referer": "https://live.douyin.com/\(webRid)",
                "Cookie": cookie
            ])
            guard http.statusCode == 200, !data.isEmpty else { return DouyinImResult() }
            return DouyinProtobuf.decodeImResponse(data, seenIds: &seenIds)
        } catch {
            return DouyinImResult()
        }
    }

    private static func formatViewers(_ room: [String: Any]) -> String {
        if let s = room["user_count_str"] as? String, !s.isEmpty { return s }
        if let stats = room["stats"] as? [String: Any], let s = stats["user_count_str"] as? String, !s.isEmpty { return s }
        if let n = room["user_count"] as? Int {
            return n >= 10000 ? String(format: "%.1f万", Double(n) / 10000.0) : "\(n)"
        }
        return ""
    }
}

// MARK: - Bilibili
enum BilibiliProvider {
    static func fetchHotRooms(page: Int = 1) async throws -> [LiveRoomItem] {
        let url = "https://api.live.bilibili.com/room/v3/Area/getRoomList?platform=web&parent_area_id=2&page=\(page)&page_size=20&sort_type=online"
        let json = try await SmartNetwork.getJSON(url: url, headers: ["Referer": "https://live.bilibili.com/"])
        let dataObj = json["data"] as? [String: Any] ?? [:]
        let list = dataObj["list"] as? [[String: Any]] ?? []
        return list.compactMap { item in
            let rid = "\(item["roomid"] ?? "")"
            guard !rid.isEmpty else { return nil }
            let online = item["online"] as? Int ?? 0
            return LiveRoomItem(
                platform: .bilibili,
                roomId: rid,
                title: (item["title"] as? String) ?? "B站直播",
                anchor: (item["uname"] as? String) ?? "UP主",
                coverUrl: (item["cover"] as? String) ?? "",
                viewers: online >= 10000 ? String(format: "%.1f万", Double(online) / 10000.0) : "\(online)",
                category: (item["area_name"] as? String) ?? "热门"
            )
        }
    }

    static func openRoom(roomId: String) async throws -> LiveRoomDetail {
        let referer = "https://live.bilibili.com/\(roomId)"
        let initJson = try await SmartNetwork.getJSON(url: "https://api.live.bilibili.com/room/v1/Room/get_info?room_id=\(roomId)", headers: ["Referer": referer])
        let info = initJson["data"] as? [String: Any] ?? [:]
        let realRoomId = "\(info["room_id"] ?? roomId)"
        let title = (info["title"] as? String) ?? "B站直播"
        let online = info["online"] as? Int ?? 0
        let liveStatus = info["live_status"] as? Int ?? 0

        let playUrl = "https://api.live.bilibili.com/xlive/web-room/v2/index/getRoomPlayInfo?room_id=\(realRoomId)&protocol=0,1&format=0,1,2&codec=0,1&qn=10000&platform=web&ptype=8&dolby=5&panorama=1"
        let playJson = try await SmartNetwork.getJSON(url: playUrl, headers: ["Referer": referer])
        var lines: [StreamQualityLine] = []
        let headers = ["Referer": referer, "User-Agent": SmartNetwork.desktopUA]

        if let data = playJson["data"] as? [String: Any],
           let playurlInfo = data["playurl_info"] as? [String: Any],
           let playurl = playurlInfo["playurl"] as? [String: Any],
           let streams = playurl["stream"] as? [[String: Any]] {
            for stream in streams {
                let proto = (stream["protocol_name"] as? String) ?? ""
                guard let formats = stream["format"] as? [[String: Any]] else { continue }
                for fmt in formats {
                    let fmtName = (fmt["format_name"] as? String) ?? ""
                    guard let codecs = fmt["codec"] as? [[String: Any]] else { continue }
                    for codec in codecs {
                        guard let baseUrl = codec["base_url"] as? String,
                              let urlInfos = codec["url_info"] as? [[String: Any]] else { continue }
                        for (idx, ui) in urlInfos.prefix(2).enumerated() {
                            guard let host = ui["host"] as? String else { continue }
                            let extra = (ui["extra"] as? String) ?? ""
                            let full = "\(host)\(baseUrl)\(extra)"
                            if proto == "http_hls" {
                                lines.append(StreamQualityLine(label: "HLS \(fmtName) 线路\(idx + 1)", url: full, headers: headers))
                            }
                        }
                    }
                }
            }
        }

        return LiveRoomDetail(
            platform: .bilibili,
            roomId: roomId,
            internalRoomId: realRoomId,
            title: title,
            anchor: "UP主 \(realRoomId)",
            viewers: online >= 10000 ? String(format: "%.1f万", Double(online) / 10000.0) : "\(online)",
            isLive: liveStatus == 1 || !lines.isEmpty,
            lines: lines,
            referer: referer,
            cookie: ""
        )
    }

    static func pollHistoryDanmaku(realRoomId: String, seenKeys: inout Set<String>) async -> [DanmakuItem] {
        let url = "https://api.live.bilibili.com/xlive/web-room/v1/dM/gethistory?roomid=\(realRoomId)"
        guard let json = try? await SmartNetwork.getJSON(url: url, headers: ["Referer": "https://live.bilibili.com/\(realRoomId)"]),
              let data = json["data"] as? [String: Any],
              let roomList = data["room"] as? [[String: Any]] else {
            return []
        }
        var items: [DanmakuItem] = []
        for entry in roomList {
            let text = (entry["text"] as? String) ?? ""
            let nick = (entry["nickname"] as? String) ?? "B站观众"
            let timeline = (entry["timeline"] as? String) ?? ""
            let key = "\(timeline)|\(nick)|\(text)"
            guard !text.isEmpty, seenKeys.insert(key).inserted else { continue }
            if seenKeys.count > 1000, let first = seenKeys.first { seenKeys.remove(first) }
            items.append(DanmakuItem(user: nick, text: text, level: nil, colorHex: "#fb7299", createdAt: Date()))
        }
        return items
    }
}

// MARK: - Huya
enum HuyaProvider {
    static func fetchHotRooms(page: Int = 1) async throws -> [LiveRoomItem] {
        let url = "https://www.huya.com/cache.php?m=LiveList&do=getLiveListByPage&gameId=0&tagAll=0&page=\(page)"
        let json = try await SmartNetwork.getJSON(url: url, headers: ["Referer": "https://www.huya.com/"])
        let data = json["data"] as? [String: Any] ?? [:]
        let datas = data["datas"] as? [[String: Any]] ?? []
        return datas.compactMap { item in
            let rid = "\(item["profileRoom"] ?? "")"
            guard !rid.isEmpty else { return nil }
            var cover = (item["screenshot"] as? String) ?? ""
            if cover.hasPrefix("//") { cover = "https:" + cover }
            let count = Int("\(item["totalCount"] ?? "0")") ?? 0
            return LiveRoomItem(
                platform: .huya,
                roomId: rid,
                title: (item["roomName"] as? String) ?? (item["introduction"] as? String) ?? "虎牙直播",
                anchor: (item["nick"] as? String) ?? "主播",
                coverUrl: cover,
                viewers: count >= 10000 ? String(format: "%.1f万", Double(count) / 10000.0) : "\(count)",
                category: (item["gameFullName"] as? String) ?? "热门"
            )
        }
    }

    static func openRoom(roomId: String) async throws -> LiveRoomDetail {
        let url = "https://mp.huya.com/cache.php?m=Live&do=profileRoom&roomid=\(roomId)"
        let json = try await SmartNetwork.getJSON(url: url, headers: ["Referer": "https://m.huya.com/"])
        let data = json["data"] as? [String: Any] ?? [:]
        let liveData = data["liveData"] as? [String: Any] ?? [:]
        let profileInfo = data["profileInfo"] as? [String: Any] ?? [:]
        let title = (liveData["roomName"] as? String) ?? (liveData["introduction"] as? String) ?? "虎牙直播"
        let anchor = (profileInfo["nick"] as? String) ?? "主播"
        let headers = ["Referer": "https://www.huya.com/", "User-Agent": SmartNetwork.desktopUA]
        var lines: [StreamQualityLine] = []

        if let stream = data["stream"] as? [String: Any],
           let hls = stream["hls"] as? [String: Any],
           let multi = hls["multiLine"] as? [[String: Any]] {
            for (idx, line) in multi.enumerated() {
                guard var u = line["url"] as? String, !u.isEmpty else { continue }
                if u.hasPrefix("http://") { u = u.replacingOccurrences(of: "http://", with: "https://") }
                lines.append(StreamQualityLine(label: "HLS 线路\(idx + 1)", url: u, headers: headers))
            }
        }
        return LiveRoomDetail(
            platform: .huya,
            roomId: roomId,
            internalRoomId: roomId,
            title: title,
            anchor: anchor,
            viewers: "\(liveData["totalCount"] ?? "")",
            isLive: !lines.isEmpty,
            lines: lines,
            referer: "https://www.huya.com/",
            cookie: ""
        )
    }
}

// MARK: - Douyu
enum DouyuProvider {
    static func fetchHotRooms(page: Int = 1) async throws -> [LiveRoomItem] {
        let url = "https://m.douyu.com/api/room/list?page=\(page)&type="
        let json = try await SmartNetwork.getJSON(url: url, headers: ["Referer": "https://m.douyu.com/"])
        let data = json["data"] as? [String: Any] ?? [:]
        let list = data["list"] as? [[String: Any]] ?? []
        return list.compactMap { item in
            let rid = "\(item["rid"] ?? "")"
            guard !rid.isEmpty else { return nil }
            return LiveRoomItem(
                platform: .douyu,
                roomId: rid,
                title: (item["roomName"] as? String) ?? "斗鱼直播",
                anchor: (item["nickname"] as? String) ?? "主播",
                coverUrl: (item["roomSrc"] as? String) ?? "",
                viewers: (item["hn"] as? String) ?? "\(item["hn"] ?? "")",
                category: "斗鱼热门"
            )
        }
    }

    static func openRoom(roomId: String) async throws -> LiveRoomDetail {
        let json = try await SmartNetwork.getJSON(url: "https://www.douyu.com/betard/\(roomId)", headers: ["Referer": "https://www.douyu.com/\(roomId)"])
        let room = json["room"] as? [String: Any] ?? [:]
        let title = (room["room_name"] as? String) ?? "斗鱼直播"
        let anchor = (room["nickname"] as? String) ?? "主播"
        let realId = "\(room["room_id"] ?? roomId)"
        let hlsUrl = "https://hls3.douyucdn.cn/live/\(realId).m3u8"
        let lines = [StreamQualityLine(label: "HLS 尝试直连", url: hlsUrl, headers: ["Referer": "https://www.douyu.com/"])]
        return LiveRoomDetail(
            platform: .douyu,
            roomId: roomId,
            internalRoomId: realId,
            title: title,
            anchor: anchor,
            viewers: "\(room["room_biz_all"] ?? "")",
            isLive: (room["show_status"] as? Int ?? 0) == 1,
            lines: lines,
            referer: "https://www.douyu.com/\(roomId)",
            cookie: ""
        )
    }

    static func buildSttPacket(_ body: String) -> Data {
        let payload = Array((body + "\0").utf8)
        let pktLen = UInt32(payload.count + 8)
        let msgType: UInt32 = 689 // client -> server
        var data = Data()
        withUnsafeBytes(of: pktLen.littleEndian) { data.append(contentsOf: $0) }
        withUnsafeBytes(of: pktLen.littleEndian) { data.append(contentsOf: $0) }
        withUnsafeBytes(of: msgType.littleEndian) { data.append(contentsOf: $0) }
        data.append(contentsOf: payload)
        return data
    }

    static func parseSttChatMessage(_ raw: Data) -> DanmakuItem? {
        guard raw.count > 12 else { return nil }
        let bodyData = raw.subdata(in: 12..<raw.count)
        let text = String(decoding: bodyData, as: UTF8.self)
        guard text.contains("type@=chatmsg/") else { return nil }
        let nick = unescape(extractSttValue(key: "nn", in: text))
        let content = unescape(extractSttValue(key: "txt", in: text))
        guard !content.isEmpty else { return nil }
        return DanmakuItem(user: nick.isEmpty ? "斗鱼观众" : nick, text: content, level: nil, colorHex: "#ffd166", createdAt: Date())
    }

    private static func extractSttValue(key: String, in s: String) -> String {
        let token = "\(key)@="
        guard let r1 = s.range(of: token) else { return "" }
        let rest = s[r1.upperBound...]
        if let r2 = rest.range(of: "/") {
            return String(rest[..<r2.lowerBound])
        }
        return String(rest)
    }

    private static func unescape(_ s: String) -> String {
        s.replacingOccurrences(of: "@S", with: "/")
            .replacingOccurrences(of: "@A", with: "@")
    }
}

final class DouyuDanmakuClient {
    private var task: URLSessionWebSocketTask?
    private var heartbeat: Timer?
    private var active = false

    func start(roomId: String, onMessage: @escaping (DanmakuItem) -> Void) {
        stop()
        active = true
        guard let url = URL(string: "wss://danmuproxy.douyu.com:8506/") else { return }
        let ws = SmartNetwork.session.webSocketTask(with: url)
        task = ws
        ws.resume()
        let login = DouyuProvider.buildSttPacket("type@=loginreq/roomid@=\(roomId)/")
        let join = DouyuProvider.buildSttPacket("type@=joingroup/rid@=\(roomId)/gid@=-9999/")
        ws.send(.data(login)) { _ in }
        ws.send(.data(join)) { _ in }
        receiveLoop(onMessage: onMessage)
        heartbeat = Timer.scheduledTimer(withTimeInterval: 45, repeats: true) { [weak self] _ in
            guard let self, self.active else { return }
            let ping = DouyuProvider.buildSttPacket("type@=mrkl/")
            self.task?.send(.data(ping)) { _ in }
        }
    }

    private func receiveLoop(onMessage: @escaping (DanmakuItem) -> Void) {
        task?.receive { [weak self] result in
            guard let self, self.active else { return }
            if case .success(.data(let data)) = result,
               let dm = DouyuProvider.parseSttChatMessage(data) {
                DispatchQueue.main.async { onMessage(dm) }
            }
            self.receiveLoop(onMessage: onMessage)
        }
    }

    func stop() {
        active = false
        heartbeat?.invalidate()
        heartbeat = nil
        task?.cancel(with: .normalClosure, reason: nil)
        task = nil
    }
}

// MARK: - IPTV
enum IptvProvider {
    static let sampleM3U = """
    #EXTM3U
    #EXTINF:-1 group-title="新闻",CCTV-13 新闻
    https://live-play.cctvnews.cctv.com/cctv/video_cctv13_hd.m3u8
    #EXTINF:-1 group-title="测试",Big Buck Bunny (HLS)
    https://test-streams.mux.dev/x36xhzz/x36xhzz.m3u8
    #EXTINF:-1 group-title="测试",Apple BipBop (HLS)
    https://devstreaming-cdn.apple.com/videos/streaming/examples/img_bipbop_adv_example_fmp4/master.m3u8
    """

    static func loadChannels() async -> [LiveRoomItem] {
        let customUrl = (UserDefaults.standard.string(forKey: "iptv_m3u_url") ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        var raw = sampleM3U
        if !customUrl.isEmpty, let (data, http) = try? await SmartNetwork.getData(url: customUrl), http.statusCode == 200 {
            let text = String(decoding: data, as: UTF8.self)
            if text.contains("#EXTINF") { raw = text }
        }
        return parseM3U(raw)
    }

    static func parseM3U(_ content: String) -> [LiveRoomItem] {
        var rooms: [LiveRoomItem] = []
        let lines = content.components(separatedBy: .newlines).map { $0.trimmingCharacters(in: .whitespaces) }
        var currentTitle = ""
        var currentGroup = "IPTV"
        var index = 1

        for line in lines {
            if line.hasPrefix("#EXTINF") {
                if let comma = line.lastIndex(of: ",") {
                    currentTitle = String(line[line.index(after: comma)...]).trimmingCharacters(in: .whitespaces)
                }
                if let r = line.range(of: "group-title=\""),
                   let end = line[r.upperBound...].firstIndex(of: "\"") {
                    currentGroup = String(line[r.upperBound..<end])
                } else {
                    currentGroup = "IPTV"
                }
            } else if !line.isEmpty && !line.hasPrefix("#") {
                let title = currentTitle.isEmpty ? "频道 \(index)" : currentTitle
                rooms.append(LiveRoomItem(
                    platform: .iptv,
                    roomId: "\(index)",
                    title: title,
                    anchor: currentGroup,
                    coverUrl: "",
                    viewers: "LIVE",
                    category: currentGroup,
                    streamUrl: line
                ))
                currentTitle = ""
                index += 1
            }
        }
        return rooms
    }
}
