import SwiftUI

struct ActiveBullet: Identifiable {
    let id: UUID
    let item: DanmakuItem
    let row: Int
    let startTime: TimeInterval
    let duration: Double
    let estimatedWidth: CGFloat
}

struct DanmakuOverlayView: View {
    let bullets: [ActiveBullet]
    let settings: DanmakuSettings

    var body: some View {
        GeometryReader { geo in
            if settings.enabled {
                TimelineView(.animation(minimumInterval: 1.0 / 60.0)) { timeline in
                    let now = timeline.date.timeIntervalSinceReferenceDate
                    Canvas { context, size in
                        let rowHeight = max(settings.fontSize * 1.48, 22)
                        let safeTop: CGFloat = 10
                        for bullet in bullets {
                            let elapsed = now - bullet.startTime
                            guard elapsed >= 0, elapsed <= bullet.duration else { continue }
                            let progress = elapsed / bullet.duration
                            let totalDistance = size.width + bullet.estimatedWidth + 48
                            let x = size.width + 20 - CGFloat(progress) * totalDistance
                            let y = safeTop + CGFloat(bullet.row) * rowHeight + rowHeight * 0.5
                            guard y + rowHeight * 0.4 < size.height else { continue }

                            let font = Font.system(size: settings.fontSize, weight: .bold)
                            let text = Text(bullet.item.text).font(font)

                            // Stroke shadow passes for crisp readability over bright video
                            if settings.strokeWidth > 0 {
                                let d = max(0.8, settings.strokeWidth * 0.7)
                                let shadowColor = Color.black.opacity(settings.opacity * 0.85)
                                let shadowResolved = context.resolve(text.foregroundColor(shadowColor))
                                context.draw(shadowResolved, at: CGPoint(x: x + d, y: y), anchor: .leading)
                                context.draw(shadowResolved, at: CGPoint(x: x - d, y: y), anchor: .leading)
                                context.draw(shadowResolved, at: CGPoint(x: x, y: y + d), anchor: .leading)
                                context.draw(shadowResolved, at: CGPoint(x: x, y: y - d), anchor: .leading)
                            }

                            let mainResolved = context.resolve(text.foregroundColor(bullet.item.color.opacity(settings.opacity)))
                            context.draw(mainResolved, at: CGPoint(x: x, y: y), anchor: .leading)
                        }
                    }
                }
                .allowsHitTesting(false)
            }
        }
    }
}
