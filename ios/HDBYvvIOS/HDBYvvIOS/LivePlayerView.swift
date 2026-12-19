import AVKit
import SwiftUI

struct LivePlayerView: View {
    let room: LiveRoomItem
    @EnvironmentObject var appState: AppState
    @State private var player: AVPlayer?
    @State private var detail: LiveRoomDetail?
    @State private var selectedLineIndex: Int = 0
    @State private var isLoading = true
    @State private var errorMessage: String?
    @State private var showSettingsSheet = false
    @State private var danmakuMessages: [DanmakuItem] = []
    @State private var activeBullets: [ActiveBullet] = []
    @State private var rowAvailableAt: [TimeInterval] = Array(repeating: 0, count: 16)
    @State private var pollTask: Task<Void, Never>?
    @State private var douyuClient = DouyuDanmakuClient()

    private var isFav: Bool {
        appState.isFavorite(platform: room.platform, roomId: room.roomId)
    }

    var body: some View {
        VStack(spacing: 0) {
            // Video + Danmaku Overlay
            ZStack {
                Color.black
                if let player {
                    VideoPlayer(player: player)
                } else if isLoading {
                    ProgressView("正在解析直播流…")
                        .tint(.white)
                        .foregroundStyle(.white)
                } else if let errorMessage {
                    VStack(spacing: 10) {
                        Image(systemName: "exclamationmark.triangle")
                            .font(.largeTitle)
                            .foregroundStyle(.orange)
                        Text(errorMessage)
                            .font(.footnote)
                            .foregroundStyle(.white.opacity(0.85))
                            .multilineTextAlignment(.center)
                            .padding(.horizontal)
                        Button("重试") {
                            Task { await loadRoom() }
                        }
                        .buttonStyle(.borderedProminent)
                    }
                }

                DanmakuOverlayView(bullets: activeBullets, settings: appState.danmakuSettings)
            }
            .aspectRatio(16 / 9, contentMode: .fit)

            // Toolbar
            HStack(spacing: 12) {
                Button {
                    appState.danmakuSettings.enabled.toggle()
                } label: {
                    Label(
                        appState.danmakuSettings.enabled ? "弹幕开" : "弹幕关",
                        systemImage: appState.danmakuSettings.enabled ? "text.bubble.fill" : "text.bubble"
                    )
                    .font(.caption.bold())
                }
                .buttonStyle(.borderedProminent)
                .tint(appState.danmakuSettings.enabled ? room.platform.badgeColor : .gray)

                if let lines = detail?.lines, !lines.isEmpty {
                    Menu {
                        ForEach(Array(lines.enumerated()), id: \.offset) { idx, line in
                            Button {
                                switchLine(idx)
                            } label: {
                                if idx == selectedLineIndex {
                                    Label(line.label, systemImage: "checkmark")
                                } else {
                                    Text(line.label)
                                }
                            }
                        }
                    } label: {
                        Label(lines[min(selectedLineIndex, lines.count - 1)].label, systemImage: "slider.horizontal.3")
                            .font(.caption)
                    }
                    .buttonStyle(.bordered)
                }

                Spacer()

                Button {
                    showSettingsSheet = true
                } label: {
                    Image(systemName: "gearshape")
                }

                Button {
                    appState.toggleFavorite(room)
                } label: {
                    Image(systemName: isFav ? "star.fill" : "star")
                        .foregroundStyle(isFav ? .yellow : .primary)
                }
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
            .background(Color(.secondarySystemBackground))

            // Room Header
            HStack {
                VStack(alignment: .leading, spacing: 3) {
                    Text(detail?.title ?? room.title)
                        .font(.subheadline.bold())
                        .lineLimit(1)
                    HStack(spacing: 8) {
                        Text(room.platform.displayName)
                            .font(.caption2.bold())
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(room.platform.badgeColor.opacity(0.2))
                            .foregroundStyle(room.platform.badgeColor)
                            .clipShape(Capsule())
                        Text(detail?.anchor ?? room.anchor)
                            .font(.caption)
                            .foregroundStyle(.secondary)
                        if let v = detail?.viewers, !v.isEmpty {
                            Text("观看 \(v)")
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                    }
                }
                Spacer()
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 8)

            Divider()

            // Live Chat List
            if appState.danmakuSettings.showChatSidebar {
                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(alignment: .leading, spacing: 6) {
                            if danmakuMessages.isEmpty {
                                Text(room.platform == .iptv ? "IPTV 频道无实时弹幕" : "正在连接弹幕服务器，等待观众发言…")
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                                    .padding()
                            } else {
                                ForEach(danmakuMessages) { msg in
                                    HStack(alignment: .top, spacing: 6) {
                                        if let lvl = msg.level {
                                            Text("Lv\(lvl)")
                                                .font(.caption2.bold())
                                                .padding(.horizontal, 4)
                                                .padding(.vertical, 1)
                                                .background(Color.blue.opacity(0.18))
                                                .foregroundStyle(.blue)
                                                .clipShape(RoundedRectangle(cornerRadius: 4))
                                        }
                                        Text("\(msg.user):")
                                            .font(.caption.bold())
                                            .foregroundStyle(.secondary)
                                        Text(msg.text)
                                            .font(.caption)
                                            .foregroundStyle(.primary)
                                        Spacer(minLength: 0)
                                    }
                                    .id(msg.id)
                                }
                            }
                        }
                        .padding(.horizontal, 12)
                        .padding(.vertical, 8)
                    }
                    .onChange(of: danmakuMessages.count) { _ in
                        if let last = danmakuMessages.last {
                            withAnimation(.easeOut(duration: 0.2)) {
                                proxy.scrollTo(last.id, anchor: .bottom)
                            }
                        }
                    }
                }
            } else {
                Spacer()
            }
        }
        .navigationTitle(detail?.anchor ?? room.anchor)
        .navigationBarTitleDisplayMode(.inline)
        .sheet(isPresented: $showSettingsSheet) {
            DanmakuSettingsSheet(settings: $appState.danmakuSettings)
        }
        .task {
            await loadRoom()
        }
        .onDisappear {
            cleanup()
        }
    }

    private func loadRoom() async {
        isLoading = true
        errorMessage = nil
        do {
            let loaded: LiveRoomDetail
            switch room.platform {
            case .douyin:
                loaded = try await DouyinProvider.openRoom(roomId: room.roomId)
            case .bilibili:
                loaded = try await BilibiliProvider.openRoom(roomId: room.roomId)
            case .huya:
                loaded = try await HuyaProvider.openRoom(roomId: room.roomId)
            case .douyu:
                loaded = try await DouyuProvider.openRoom(roomId: room.roomId)
            case .iptv:
                let url = room.streamUrl ?? ""
                loaded = LiveRoomDetail(
                    platform: .iptv,
                    roomId: room.roomId,
                    internalRoomId: room.roomId,
                    title: room.title,
                    anchor: room.anchor,
                    viewers: "LIVE",
                    isLive: !url.isEmpty,
                    lines: url.isEmpty ? [] : [StreamQualityLine(label: "HLS 直播源", url: url, headers: [:])],
                    referer: "",
                    cookie: ""
                )
            }
            await MainActor.run {
                detail = loaded
                isLoading = false
                if loaded.lines.isEmpty {
                    errorMessage = "未获取到可播放的 HLS 直播流地址（主播可能未开播或需要 Cookie）。"
                } else {
                    switchLine(0)
                    startDanmaku(loaded)
                }
            }
        } catch {
            await MainActor.run {
                isLoading = false
                errorMessage = "解析失败: \(error.localizedDescription)"
            }
        }
    }

    private func switchLine(_ idx: Int) {
        guard let lines = detail?.lines, idx >= 0, idx < lines.count else { return }
        selectedLineIndex = idx
        let line = lines[idx]
        guard let url = URL(string: line.url) else { return }
        let asset = AVURLAsset(url: url, options: ["AVURLAssetHTTPHeaderFieldsKey": line.headers])
        let item = AVPlayerItem(asset: asset)
        let newPlayer = AVPlayer(playerItem: item)
        newPlayer.play()
        player?.pause()
        player = newPlayer
    }

    private func startDanmaku(_ loaded: LiveRoomDetail) {
        pollTask?.cancel()
        douyuClient.stop()

        switch loaded.platform {
        case .douyin:
            pollTask = Task {
                var cursor = ""
                var ext = ""
                var seenIds = Set<Int64>()
                while !Task.isCancelled {
                    let res = await DouyinProvider.pollDanmaku(
                        internalRoomId: loaded.internalRoomId,
                        webRid: loaded.roomId,
                        cursor: cursor,
                        internalExt: ext,
                        seenIds: &seenIds
                    )
                    if !res.cursor.isEmpty { cursor = res.cursor }
                    if !res.internalExt.isEmpty { ext = res.internalExt }
                    if !res.messages.isEmpty {
                        await MainActor.run {
                            appendDanmaku(res.messages)
                        }
                    }
                    let sleepNs = UInt64(max(1200, min(res.fetchIntervalMs, 4000))) * 1_000_000
                    try? await Task.sleep(nanoseconds: sleepNs)
                }
            }
        case .bilibili:
            pollTask = Task {
                var seenKeys = Set<String>()
                while !Task.isCancelled {
                    let msgs = await BilibiliProvider.pollHistoryDanmaku(realRoomId: loaded.internalRoomId, seenKeys: &seenKeys)
                    if !msgs.isEmpty {
                        await MainActor.run { appendDanmaku(msgs) }
                    }
                    try? await Task.sleep(nanoseconds: 2_500_000_000)
                }
            }
        case .douyu:
            douyuClient.start(roomId: loaded.internalRoomId) { msg in
                appendDanmaku([msg])
            }
        case .huya, .iptv:
            break
        }
    }

    @MainActor
    private func appendDanmaku(_ items: [DanmakuItem]) {
        danmakuMessages.append(contentsOf: items)
        if danmakuMessages.count > 200 {
            danmakuMessages.removeFirst(danmakuMessages.count - 200)
        }

        let now = Date().timeIntervalSinceReferenceDate
        activeBullets.removeAll { now - $0.startTime > $0.duration + 0.5 }
        let maxLines = max(1, min(appState.danmakuSettings.maxLines, 14))
        let baseSpeed = max(4.0, appState.danmakuSettings.speed)

        for item in items.suffix(10) {
            let estWidth = CGFloat(item.text.count) * CGFloat(appState.danmakuSettings.fontSize) * 1.05
            var chosenRow = 0
            var earliest = rowAvailableAt[0]
            for r in 0..<maxLines {
                if rowAvailableAt[r] <= now {
                    chosenRow = r
                    break
                }
                if rowAvailableAt[r] < earliest {
                    earliest = rowAvailableAt[r]
                    chosenRow = r
                }
            }
            let duration = baseSpeed + Double.random(in: -0.6...0.8)
            rowAvailableAt[chosenRow] = now + max(1.1, Double(estWidth) / 140.0)
            activeBullets.append(ActiveBullet(
                id: item.id,
                item: item,
                row: chosenRow,
                startTime: now,
                duration: duration,
                estimatedWidth: estWidth
            ))
        }
    }

    private func cleanup() {
        pollTask?.cancel()
        pollTask = nil
        douyuClient.stop()
        player?.pause()
        player = nil
    }
}

struct DanmakuSettingsSheet: View {
    @Binding var settings: DanmakuSettings
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            Form {
                Section("弹幕显示") {
                    Toggle("启用弹幕", isOn: $settings.enabled)
                    Toggle("显示聊天侧栏", isOn: $settings.showChatSidebar)
                    HStack {
                        Text("字号: \(Int(settings.fontSize))")
                        Slider(value: $settings.fontSize, in: 12...28, step: 1)
                    }
                    HStack {
                        Text("透明度: \(Int(settings.opacity * 100))%")
                        Slider(value: $settings.opacity, in: 0.2...1.0, step: 0.05)
                    }
                    HStack {
                        Text("速度 (秒): \(String(format: "%.1f", settings.speed))")
                        Slider(value: $settings.speed, in: 4.0...14.0, step: 0.5)
                    }
                    Stepper("最大行数: \(settings.maxLines)", value: $settings.maxLines, in: 2...14)
                    HStack {
                        Text("描边强度: \(String(format: "%.1f", settings.strokeWidth))")
                        Slider(value: $settings.strokeWidth, in: 0...3.0, step: 0.2)
                    }
                }
            }
            .navigationTitle("弹幕设置")
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("完成") { dismiss() }
                }
            }
        }
        .presentationDetents([.medium])
    }
}
