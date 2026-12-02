import SwiftUI

enum Palette {
    static let cpu = Color(red: 0.66, green: 0.67, blue: 1.0)      // soft indigo
    static let memory = Color(red: 0.31, green: 0.88, blue: 0.79)  // teal
    static let wired = Color(red: 0.91, green: 0.63, blue: 0.30)
    static let compressed = Color(red: 0.73, green: 0.54, blue: 0.94)
    static let cached = Color.gray.opacity(0.55)
    static let ok = Color(red: 0.30, green: 0.76, blue: 0.48)
    static let warm = Color(red: 0.31, green: 0.66, blue: 1.0)     // blue, as chosen for "warm"
    static let hot = Color(red: 1.0, green: 0.46, blue: 0.46)

    static func level(_ level: Level) -> Color {
        switch level {
        case .ok: return ok
        case .warm: return warm
        case .hot: return hot
        }
    }
}

/// A 270° ring that fills clockwise from the lower left, like a speedometer.
struct ArcRing: View {
    var fraction: Double
    var color: Color
    var lineWidth: CGFloat
    var track: Color = .white.opacity(0.13)

    var body: some View {
        ZStack {
            Circle()
                .trim(from: 0, to: 0.75)
                .stroke(track, style: StrokeStyle(lineWidth: lineWidth, lineCap: .round))
            Circle()
                .trim(from: 0, to: 0.75 * max(0.001, min(1, fraction)))
                .stroke(color, style: StrokeStyle(lineWidth: lineWidth, lineCap: .round))
                .animation(.easeInOut(duration: 0.6), value: fraction)
        }
        .rotationEffect(.degrees(135))
    }
}

struct VisualEffect: NSViewRepresentable {
    var material: NSVisualEffectView.Material = .hudWindow
    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = material
        view.blendingMode = .behindWindow
        view.state = .active
        view.appearance = NSAppearance(named: .darkAqua)   // the gauge is always dark glass, even over light windows
        return view
    }
    func updateNSView(_ view: NSVisualEffectView, context: Context) {}
}
