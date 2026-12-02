import AppKit
import SwiftUI

enum Corner: String, CaseIterable {
    case topRight, topLeft, bottomRight, bottomLeft
    var title: String {
        switch self {
        case .topRight: return "Top Right"
        case .topLeft: return "Top Left"
        case .bottomRight: return "Bottom Right"
        case .bottomLeft: return "Bottom Left"
        }
    }
}

/// The floating gauge: outer ring CPU, inner ring memory, centre dot the chosen temperature, thermal state and memory pressure.
struct OrbView: View {
    @EnvironmentObject var store: VitalsStore
    static let diameter: CGFloat = 64

    var body: some View {
        let s = store.snapshot
        ZStack {
            VisualEffect(material: .hudWindow)
            Circle().fill(Color.black.opacity(0.55))
            ArcRing(fraction: s.cpuTotal / 100, color: Palette.cpu, lineWidth: 5.5)
                .frame(width: 48, height: 48)
            ArcRing(fraction: s.memUsedFraction, color: Palette.memory, lineWidth: 5.5)
                .frame(width: 30, height: 30)
            Circle().fill(Palette.level(store.level).opacity(0.28)).frame(width: 13, height: 13)
            Circle().fill(Palette.level(store.level)).frame(width: 7.2, height: 7.2)
                .animation(.easeInOut(duration: 0.4), value: store.level)
        }
        .frame(width: Self.diameter, height: Self.diameter)
        .clipShape(Circle())
        .overlay(Circle().strokeBorder(Color.white.opacity(0.14), lineWidth: 0.5))
        .shadow(color: .black.opacity(0.28), radius: 7, y: 3)
        .frame(width: OverlayController.panelSize, height: OverlayController.panelSize)
    }
}

/// A borderless, click-through panel that floats above everything on every Space.
@MainActor
final class OverlayController {
    static let panelSize: CGFloat = 84
    private let panel: NSPanel
    private var mouseMonitors: [Any] = []
    private var faded = false

    var corner: Corner {
        get { Corner(rawValue: UserDefaults.standard.string(forKey: "corner") ?? "") ?? .topRight }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: "corner"); place() }
    }
    var isVisible: Bool { panel.isVisible }

    init(store: VitalsStore) {
        panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: Self.panelSize, height: Self.panelSize),
                        styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .statusBar
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.ignoresMouseEvents = true
        panel.hidesOnDeactivate = false
        panel.isReleasedWhenClosed = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        let host = NSHostingView(rootView: OrbView().environmentObject(store))
        host.frame = panel.contentRect(forFrameRect: panel.frame)
        panel.contentView = host

        NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification,
                                               object: nil, queue: .main) { [weak self] _ in
            Task { @MainActor in self?.place() }
        }
    }

    func show() {
        place()
        panel.orderFrontRegardless()
        UserDefaults.standard.set(false, forKey: "overlayHidden")
        startHoverWatch()
    }

    func hide() {
        panel.orderOut(nil)
        UserDefaults.standard.set(true, forKey: "overlayHidden")
        stopHoverWatch()
    }

    /// Pins the panel to the chosen corner of the main screen's usable area (clear of the menu bar and Dock).
    func place() {
        guard let screen = NSScreen.screens.first else { return }
        let area = screen.visibleFrame
        let inset: CGFloat = 2   // the orb already has (84 - 64) / 2 = 10 pt of breathing room inside the panel
        let size = Self.panelSize
        let x = (corner == .topLeft || corner == .bottomLeft) ? area.minX + inset : area.maxX - size - inset
        let y = (corner == .bottomLeft || corner == .bottomRight) ? area.minY + inset : area.maxY - size - inset
        panel.setFrameOrigin(NSPoint(x: x, y: y))
    }

    /// The panel ignores the mouse, so watch pointer movement and fade the orb when it passes over.
    /// Mouse-move monitors need no permission and, unlike a polling timer, cost nothing while the mouse is still.
    private func startHoverWatch() {
        stopHoverWatch()
        let events: NSEvent.EventTypeMask = [.mouseMoved, .leftMouseDragged, .rightMouseDragged]
        if let global = NSEvent.addGlobalMonitorForEvents(matching: events, handler: { [weak self] _ in
            Task { @MainActor in self?.checkHover() }
        }) { mouseMonitors.append(global) }
        if let local = NSEvent.addLocalMonitorForEvents(matching: events, handler: { [weak self] event in
            Task { @MainActor in self?.checkHover() }
            return event
        }) { mouseMonitors.append(local) }
        checkHover()
    }

    private func stopHoverWatch() {
        mouseMonitors.forEach(NSEvent.removeMonitor)
        mouseMonitors.removeAll()
    }

    private func checkHover() {
        let over = panel.frame.insetBy(dx: 8, dy: 8).contains(NSEvent.mouseLocation)
        guard over != faded else { return }
        faded = over
        NSAnimationContext.runAnimationGroup { context in
            context.duration = 0.18
            panel.animator().alphaValue = over ? 0.08 : 1
        }
    }
}
