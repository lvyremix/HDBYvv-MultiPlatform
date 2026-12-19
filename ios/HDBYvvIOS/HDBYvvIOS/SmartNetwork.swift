import Foundation

enum SmartNetwork {
    static let desktopUA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36 Edg/126.0.0.0"

    static let session: URLSession = {
        let cfg = URLSessionConfiguration.default
        cfg.timeoutIntervalForRequest = 15
        cfg.timeoutIntervalForResource = 30
        cfg.httpCookieAcceptPolicy = .always
        cfg.httpShouldSetCookies = true
        return URLSession(configuration: cfg)
    }()

    private static var cachedTtwid: String = ""
    private static var cachedTtwidExpiry: Date = .distantPast
    private static let lock = NSLock()

    static var customDouyinCookie: String {
        get { UserDefaults.standard.string(forKey: "douyin_custom_cookie") ?? "" }
        set { UserDefaults.standard.set(newValue, forKey: "douyin_custom_cookie") }
    }

    static var enableAliDnsFallback: Bool {
        get {
            if UserDefaults.standard.object(forKey: "enable_alidns_fallback") == nil { return true }
            return UserDefaults.standard.bool(forKey: "enable_alidns_fallback")
        }
        set { UserDefaults.standard.set(newValue, forKey: "enable_alidns_fallback") }
    }

    static func isFakeIP(_ ip: String) -> Bool {
        let parts = ip.split(separator: ".").compactMap { Int($0) }
        guard parts.count == 4 else { return false }
        return parts[0] == 198 && (parts[1] == 18 || parts[1] == 19)
    }

    /// Resolves hostname via AliDNS DoH (223.5.5.5) when needed to bypass Fake-IP or poisoned DNS.
    static func resolveIPv4ViaAliDNS(host: String) async -> String? {
        guard enableAliDnsFallback, !host.isEmpty else { return nil }
        guard let url = URL(string: "https://223.5.5.5/resolve?name=\(host)&type=1") else { return nil }
        var req = URLRequest(url: url, timeoutInterval: 5)
        req.setValue("application/dns-json", forHTTPHeaderField: "Accept")
        guard let (data, resp) = try? await session.data(for: req),
              let http = resp as? HTTPURLResponse, http.statusCode == 200,
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let answers = json["Answer"] as? [[String: Any]] else {
            return nil
        }
        for ans in answers {
            if let type = ans["type"] as? Int, type == 1,
               let ip = ans["data"] as? String, !isFakeIP(ip) {
                return ip
            }
        }
        return nil
    }

    /// Ensures a fresh Douyin `ttwid` cookie (merges user custom cookie if provided).
    static func ensureDouyinCookie(forceRefresh: Bool = false) async -> String {
        let userCookie = customDouyinCookie.trimmingCharacters(in: .whitespacesAndNewlines)
        if !userCookie.isEmpty && userCookie.contains("ttwid=") && !forceRefresh {
            return userCookie
        }

        let cached = readCachedTtwid(forceRefresh: forceRefresh)
        if cached.valid {
            return mergeCookie(userCookie, ttwid: cached.value)
        }
        let current = cached.value

        if let fetched = await fetchTtwidFromLivePage(), !fetched.isEmpty {
            storeTtwid(fetched)
            return mergeCookie(userCookie, ttwid: fetched)
        }

        if let fetched = await registerTtwidUnion(), !fetched.isEmpty {
            storeTtwid(fetched)
            return mergeCookie(userCookie, ttwid: fetched)
        }

        return mergeCookie(userCookie, ttwid: current)
    }

    private static func readCachedTtwid(forceRefresh: Bool) -> (valid: Bool, value: String) {
        lock.lock()
        defer { lock.unlock() }
        let valid = !forceRefresh && !cachedTtwid.isEmpty && Date() < cachedTtwidExpiry
        return (valid, cachedTtwid)
    }

    private static func storeTtwid(_ value: String) {
        lock.lock()
        defer { lock.unlock() }
        cachedTtwid = value
        cachedTtwidExpiry = Date().addingTimeInterval(25 * 60)
    }

    private static func mergeCookie(_ base: String, ttwid: String) -> String {
        let trimmed = base.trimmingCharacters(in: .whitespacesAndNewlines)
        if ttwid.isEmpty { return trimmed }
        if trimmed.isEmpty { return "ttwid=\(ttwid)" }
        if trimmed.contains("ttwid=") { return trimmed }
        return trimmed.hasSuffix(";") ? "\(trimmed) ttwid=\(ttwid)" : "\(trimmed); ttwid=\(ttwid)"
    }

    private static func fetchTtwidFromLivePage() async -> String? {
        guard let url = URL(string: "https://live.douyin.com/") else { return nil }
        var req = URLRequest(url: url, timeoutInterval: 10)
        req.setValue(desktopUA, forHTTPHeaderField: "User-Agent")
        req.setValue("text/html,application/xhtml+xml,*/*;q=0.8", forHTTPHeaderField: "Accept")
        guard let (_, resp) = try? await session.data(for: req),
              let http = resp as? HTTPURLResponse else { return nil }
        if let setCookie = http.value(forHTTPHeaderField: "Set-Cookie"),
           let val = extractCookieValue(name: "ttwid", from: setCookie) {
            return val
        }
        if let url = http.url, let cookies = HTTPCookieStorage.shared.cookies(for: url) {
            for c in cookies where c.name == "ttwid" && !c.value.isEmpty {
                return c.value
            }
        }
        return nil
    }

    private static func registerTtwidUnion() async -> String? {
        guard let url = URL(string: "https://ttwid.bytedance.com/ttwid/union/register/") else { return nil }
        var req = URLRequest(url: url, timeoutInterval: 10)
        req.httpMethod = "POST"
        req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        req.setValue(desktopUA, forHTTPHeaderField: "User-Agent")
        let body: [String: Any] = [
            "region": "cn",
            "aid": 1768,
            "needFid": false,
            "service": "www.ixigua.com",
            "migrate_info": ["ticket": "", "source": "node"],
            "cbUrlProtocol": "https",
            "union": true
        ]
        req.httpBody = try? JSONSerialization.data(withJSONObject: body)
        guard let (_, resp) = try? await session.data(for: req),
              let http = resp as? HTTPURLResponse,
              let setCookie = http.value(forHTTPHeaderField: "Set-Cookie") else { return nil }
        return extractCookieValue(name: "ttwid", from: setCookie)
    }

    private static func extractCookieValue(name: String, from header: String) -> String? {
        let pattern = "\(name)=([^;\\s]+)"
        guard let regex = try? NSRegularExpression(pattern: pattern),
              let match = regex.firstMatch(in: header, range: NSRange(header.startIndex..., in: header)),
              let range = Range(match.range(at: 1), in: header) else { return nil }
        return String(header[range])
    }

    static func getData(url: String, headers: [String: String] = [:]) async throws -> (Data, HTTPURLResponse) {
        guard let u = URL(string: url) else { throw URLError(.badURL) }
        var req = URLRequest(url: u, timeoutInterval: 15)
        req.setValue(desktopUA, forHTTPHeaderField: "User-Agent")
        for (k, v) in headers {
            req.setValue(v, forHTTPHeaderField: k)
        }
        let (data, resp) = try await session.data(for: req)
        guard let http = resp as? HTTPURLResponse else { throw URLError(.badServerResponse) }
        return (data, http)
    }

    static func getJSON(url: String, headers: [String: String] = [:]) async throws -> [String: Any] {
        let (data, _) = try await getData(url: url, headers: headers)
        guard let obj = try JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw URLError(.cannotParseResponse)
        }
        return obj
    }
}
