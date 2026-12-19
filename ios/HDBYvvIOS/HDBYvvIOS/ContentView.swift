import SwiftUI

final class AppState: ObservableObject {
    @Published var danmakuSettings: DanmakuSettings {
        didSet { saveDanmakuSettings() }
    }
    @Published var favorites: [FavoriteRoom] {
        didSet { saveFavorites() }
    }
    @Published var customCookie: String {
        didSet { SmartNetwork.customDouyinCookie = customCookie }
    }
    @Published var enableAliDns: Bool {
        didSet { SmartNetwork.enableAliDnsFallback = enableAliDns }
    }
    @Published var customIptvUrl: String {
        didSet { UserDefaults.standard.set(customIptvUrl, forKey: "iptv_m3u_url") }
    }

    init() {
        if let data = UserDefaults.standard.data(forKey: "danmaku_settings"),
           let decoded = try? JSONDecoder().decode(DanmakuSettings.self, from: data) {
            danmakuSettings = decoded
        } else {
            danmakuSettings = DanmakuSettings()
        }
        if let data = UserDefaults.standard.data(forKey: "favorite_rooms"),
           let decoded = try? JSONDecoder().decode([FavoriteRoom].self, from: data) {
            favorites = decoded
        } else {
            favorites = []
        }
        customCookie = SmartNetwork.customDouyinCookie
        enableAliDns = SmartNetwork.enableAliDnsFallback
        customIptvUrl = UserDefaults.standard.string(forKey: "iptv_m3u_url") ?? ""
    }

    func isFavorite(platform: LivePlatform, roomId: String) -> Bool {
        favorites.contains { $0.platform == platform && $0.roomId == roomId }
    }

    func toggleFavorite(_ room: LiveRoomItem) {
        if let idx = favorites.firstIndex(where: { $0.platform == room.platform && $0.roomId == room.roomId }) {
            favorites.remove(at: idx)
        } else {
            favorites.insert(FavoriteRoom(
                platform: room.platform,
                roomId: room.roomId,
                title: room.title,
                anchor: room.anchor,
                coverUrl: room.coverUrl,
                savedAt: Date()
            ), at: 0)
        }
    }

    private func saveDanmakuSettings() {
        if let data = try? JSONEncoder().encode(danmakuSettings) {
            UserDefaults.standard.set(data, forKey: "danmaku_settings")
        }
    }

    private func saveFavorites() {
        if let data = try? JSONEncoder().encode(favorites) {
            UserDefaults.standard.set(data, forKey: "favorite_rooms")
        }
    }
}

struct ContentView: View {
    var body: some View {
        TabView {
            HotRoomsView()
                .tabItem {
                    Label("热门直播", systemImage: "play.tv")
                }

            FavoritesView()
                .tabItem {
                    Label("收藏", systemImage: "star.fill")
                }

            SearchRoomView()
                .tabItem {
                    Label("直达", systemImage: "magnifyingglass")
                }

            SettingsView()
                .tabItem {
                    Label("设置", systemImage: "gearshape.fill")
                }
        }
    }
}

struct HotRoomsView: View {
    @State private var selectedPlatform: LivePlatform = .douyin
    @State private var rooms: [LiveRoomItem] = []
    @State private var isLoading = false
    @State private var errorMsg: String?

    private let columns = [
        GridItem(.adaptive(minimum: 165), spacing: 12)
    ]

    var body: some View {
        NavigationStack {
            VStack(spacing: 0) {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 8) {
                        ForEach(LivePlatform.allCases) { p in
                            Button {
                                selectedPlatform = p
                                Task { await loadRooms() }
                            } label: {
                                Text(p.displayName)
                                    .font(.subheadline.bold())
                                    .padding(.horizontal, 14)
                                    .padding(.vertical, 7)
                                    .background(selectedPlatform == p ? p.badgeColor : Color(.secondarySystemFill))
                                    .foregroundStyle(selectedPlatform == p ? .white : .primary)
                                    .clipShape(Capsule())
                            }
                        }
                    }
                    .padding(.horizontal, 12)
                    .padding(.vertical, 8)
                }

                if isLoading && rooms.isEmpty {
                    Spacer()
                    ProgressView("加载 \(selectedPlatform.displayName) 直播间…")
                    Spacer()
                } else if let errorMsg, rooms.isEmpty {
                    Spacer()
                    VStack(spacing: 10) {
                        Text(errorMsg)
                            .font(.footnote)
                            .foregroundStyle(.secondary)
                            .multilineTextAlignment(.center)
                            .padding(.horizontal)
                        Button("重新加载") { Task { await loadRooms() } }
                            .buttonStyle(.borderedProminent)
                    }
                    Spacer()
                } else {
                    ScrollView {
                        LazyVGrid(columns: columns, spacing: 12) {
                            ForEach(rooms) { room in
                                NavigationLink(value: room) {
                                    RoomCardView(room: room)
                                }
                                .buttonStyle(.plain)
                            }
                        }
                        .padding(12)
                    }
                    .refreshable {
                        await loadRooms()
                    }
                }
            }
            .navigationTitle("HDBYvv")
            .navigationDestination(for: LiveRoomItem.self) { room in
                LivePlayerView(room: room)
            }
            .task {
                if rooms.isEmpty { await loadRooms() }
            }
        }
    }

    private func loadRooms() async {
        isLoading = true
        errorMsg = nil
        do {
            let list: [LiveRoomItem]
            switch selectedPlatform {
            case .douyin:
                list = try await DouyinProvider.fetchHotRooms(page: 1)
            case .bilibili:
                list = try await BilibiliProvider.fetchHotRooms(page: 1)
            case .huya:
                list = try await HuyaProvider.fetchHotRooms(page: 1)
            case .douyu:
                list = try await DouyuProvider.fetchHotRooms(page: 1)
            case .iptv:
                list = await IptvProvider.loadChannels()
            }
            await MainActor.run {
                rooms = list
                isLoading = false
            }
        } catch {
            await MainActor.run {
                isLoading = false
                errorMsg = "加载失败: \(error.localizedDescription)"
            }
        }
    }
}

struct RoomCardView: View {
    let room: LiveRoomItem

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            ZStack(alignment: .bottomLeading) {
                RoundedRectangle(cornerRadius: 10)
                    .fill(Color(.tertiarySystemFill))
                    .aspectRatio(16 / 10, contentMode: .fit)
                    .overlay {
                        if let url = URL(string: room.coverUrl), !room.coverUrl.isEmpty {
                            AsyncImage(url: url) { img in
                                img.resizable().scaledToFill()
                            } placeholder: {
                                Color.clear
                            }
                        } else {
                            Image(systemName: "tv")
                                .font(.title2)
                                .foregroundStyle(.secondary)
                        }
                    }
                    .clipShape(RoundedRectangle(cornerRadius: 10))

                HStack {
                    Text(room.platform.displayName)
                        .font(.caption2.bold())
                        .padding(.horizontal, 6)
                        .padding(.vertical, 2)
                        .background(room.platform.badgeColor)
                        .foregroundStyle(.white)
                        .clipShape(Capsule())
                    Spacer()
                    if !room.viewers.isEmpty {
                        Text(room.viewers)
                            .font(.caption2.bold())
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(.black.opacity(0.6))
                            .foregroundStyle(.white)
                            .clipShape(Capsule())
                    }
                }
                .padding(6)
            }

            Text(room.title)
                .font(.caption.bold())
                .lineLimit(1)
            Text(room.anchor)
                .font(.caption2)
                .foregroundStyle(.secondary)
                .lineLimit(1)
        }
    }
}

struct FavoritesView: View {
    @EnvironmentObject var appState: AppState

    var body: some View {
        NavigationStack {
            Group {
                if appState.favorites.isEmpty {
                    VStack(spacing: 8) {
                        Image(systemName: "star")
                            .font(.largeTitle)
                            .foregroundStyle(.secondary)
                        Text("暂无收藏直播间")
                            .font(.subheadline)
                            .foregroundStyle(.secondary)
                    }
                } else {
                    List {
                        ForEach(appState.favorites) { fav in
                            let item = LiveRoomItem(
                                platform: fav.platform,
                                roomId: fav.roomId,
                                title: fav.title,
                                anchor: fav.anchor,
                                coverUrl: fav.coverUrl,
                                viewers: "",
                                category: ""
                            )
                            NavigationLink(value: item) {
                                VStack(alignment: .leading, spacing: 3) {
                                    Text(fav.title).font(.subheadline.bold()).lineLimit(1)
                                    Text("\(fav.platform.displayName) · \(fav.anchor) · \(fav.roomId)")
                                        .font(.caption)
                                        .foregroundStyle(.secondary)
                                }
                            }
                        }
                        .onDelete { idxs in
                            appState.favorites.remove(atOffsets: idxs)
                        }
                    }
                }
            }
            .navigationTitle("我的收藏")
            .navigationDestination(for: LiveRoomItem.self) { room in
                LivePlayerView(room: room)
            }
        }
    }
}

struct SearchRoomView: View {
    @State private var platform: LivePlatform = .douyin
    @State private var roomIdInput: String = ""
    @State private var targetRoom: LiveRoomItem?
    @State private var navigateToRoom = false

    var body: some View {
        NavigationStack {
            Form {
                Section("按房间号直达") {
                    Picker("平台", selection: $platform) {
                        ForEach([LivePlatform.douyin, .bilibili, .huya, .douyu]) { p in
                            Text(p.displayName).tag(p)
                        }
                    }
                    TextField("输入房间号或 web_rid", text: $roomIdInput)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                    Button("进入直播间") {
                        let rid = roomIdInput.trimmingCharacters(in: .whitespacesAndNewlines)
                        guard !rid.isEmpty else { return }
                        targetRoom = LiveRoomItem(
                            platform: platform,
                            roomId: rid,
                            title: "\(platform.displayName) 直播间 \(rid)",
                            anchor: rid,
                            coverUrl: "",
                            viewers: "",
                            category: "直达"
                        )
                        navigateToRoom = true
                    }
                    .disabled(roomIdInput.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }
                Section("说明") {
                    Text("抖音支持输入 web_rid（如直播间网页地址 live.douyin.com/后面的数字）或内部 room_id。已内置动态 ttwid 刷新、fetch_rule=2 与 gzip 解压。")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }
            .navigationTitle("房间号直达")
            .navigationDestination(isPresented: $navigateToRoom) {
                if let targetRoom {
                    LivePlayerView(room: targetRoom)
                }
            }
        }
    }
}

struct SettingsView: View {
    @EnvironmentObject var appState: AppState
    @State private var testResult: String = ""

    var body: some View {
        NavigationStack {
            Form {
                Section("抖音网络与弹幕修复") {
                    Toggle("启用 AliDNS DoH 回退 (223.5.5.5)", isOn: $appState.enableAliDns)
                    VStack(alignment: .leading, spacing: 4) {
                        Text("自定义抖音 Cookie（可选）")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                        TextField("留空自动获取最新 ttwid", text: $appState.customCookie)
                            .textInputAutocapitalization(.never)
                            .autocorrectionDisabled()
                    }
                    Button("测试刷新 ttwid") {
                        Task {
                            let c = await SmartNetwork.ensureDouyinCookie(forceRefresh: true)
                            testResult = c.isEmpty ? "获取失败，请检查网络" : "获取成功: \(c.prefix(38))…"
                        }
                    }
                    if !testResult.isEmpty {
                        Text(testResult).font(.caption).foregroundStyle(.green)
                    }
                }

                Section("IPTV 源") {
                    TextField("自定义 M3U 订阅 URL（留空使用内置）", text: $appState.customIptvUrl)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                }

                Section("弹幕默认样式") {
                    Toggle("默认开启弹幕", isOn: $appState.danmakuSettings.enabled)
                    Toggle("显示聊天侧栏", isOn: $appState.danmakuSettings.showChatSidebar)
                    HStack {
                        Text("字号: \(Int(appState.danmakuSettings.fontSize))")
                        Slider(value: $appState.danmakuSettings.fontSize, in: 12...28, step: 1)
                    }
                    HStack {
                        Text("透明度: \(Int(appState.danmakuSettings.opacity * 100))%")
                        Slider(value: $appState.danmakuSettings.opacity, in: 0.2...1.0, step: 0.05)
                    }
                    Stepper("最大行数: \(appState.danmakuSettings.maxLines)", value: $appState.danmakuSettings.maxLines, in: 2...14)
                }

                Section("关于") {
                    LabeledContent("版本", value: "1.0.4-fix1 (Build 2)")
                    LabeledContent("内核", value: "SwiftUI + AVPlayer + libz + Protobuf")
                }
            }
            .navigationTitle("设置")
        }
    }
}
