import Foundation
import SwiftUI

enum LivePlatform: String, CaseIterable, Identifiable, Codable {
    case douyin
    case bilibili
    case huya
    case douyu
    case iptv

    var id: String { rawValue }

    var displayName: String {
        switch self {
        case .douyin: return "抖音"
        case .bilibili: return "哔哩哔哩"
        case .huya: return "虎牙"
        case .douyu: return "斗鱼"
        case .iptv: return "IPTV"
        }
    }

    var badgeColor: Color {
        switch self {
        case .douyin: return Color(red: 0.99, green: 0.17, blue: 0.33)
        case .bilibili: return Color(red: 0.98, green: 0.45, blue: 0.60)
        case .huya: return Color(red: 1.00, green: 0.60, blue: 0.05)
        case .douyu: return Color(red: 1.00, green: 0.36, blue: 0.14)
        case .iptv: return Color(red: 0.22, green: 0.74, blue: 0.97)
        }
    }
}

struct LiveRoomItem: Identifiable, Codable, Hashable {
    var id: String { "\(platform.rawValue):\(roomId)" }
    let platform: LivePlatform
    let roomId: String
    let title: String
    let anchor: String
    let coverUrl: String
    let viewers: String
    let category: String
    var streamUrl: String? = nil
}

struct StreamQualityLine: Identifiable, Hashable {
    let id = UUID()
    let label: String
    let url: String
    let headers: [String: String]
}

struct LiveRoomDetail {
    let platform: LivePlatform
    let roomId: String
    let internalRoomId: String
    let title: String
    let anchor: String
    let viewers: String
    let isLive: Bool
    let lines: [StreamQualityLine]
    let referer: String
    let cookie: String
}

struct DanmakuItem: Identifiable, Hashable {
    let id = UUID()
    let user: String
    let text: String
    let level: Int?
    let colorHex: String
    let createdAt: Date

    var color: Color {
        switch colorHex.lowercased() {
        case "#ff4d6d": return Color(red: 1.0, green: 0.30, blue: 0.43)
        case "#fb7299": return Color(red: 0.98, green: 0.45, blue: 0.60)
        case "#ffd166": return Color(red: 1.0, green: 0.82, blue: 0.40)
        case "#6ee7b7": return Color(red: 0.43, green: 0.91, blue: 0.72)
        case "#7dd3fc": return Color(red: 0.49, green: 0.83, blue: 0.99)
        default: return .white
        }
    }
}

struct DanmakuSettings: Codable, Equatable {
    var enabled: Bool = true
    var opacity: Double = 0.92
    var fontSize: Double = 16
    var speed: Double = 8.0 // seconds to cross screen
    var maxLines: Int = 8
    var strokeWidth: Double = 1.6
    var showChatSidebar: Bool = true
}

struct FavoriteRoom: Identifiable, Codable, Hashable {
    var id: String { "\(platform.rawValue):\(roomId)" }
    let platform: LivePlatform
    let roomId: String
    let title: String
    let anchor: String
    let coverUrl: String
    let savedAt: Date
}
