import AppKit
import ServiceManagement

/// The menu bar item: a live mini gauge (or numbers) plus the app's controls.
@MainActor
final class StatusMenuController: NSObject, NSMenuDelegate {
    private let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    private let store: VitalsStore
    private let overlay: OverlayController
    private let openDetails: () -> Void
    private let summary = NSMenuItem(title: "", action: nil, keyEquivalent: "")

    private var showNumbers: Bool {
        get { UserDefaults.standard.bool(forKey: "menuBarNumbers") }
        set { UserDefaults.standard.set(newValue, forKey: "menuBarNumbers"); update(store.snapshot) }
    }

    init(store: VitalsStore, overlay: OverlayController, openDetails: @escaping () -> Void) {
        self.store = store
        self.overlay = overlay
        self.openDetails = openDetails
        super.init()
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        item.button?.imagePosition = .imageLeading
        item.button?.toolTip = "Mac Vitals"
        update(store.snapshot)
    }

    func update(_ s: Snapshot) {
        guard let button = item.button else { return }
        button.image = Self.gaugeImage(cpu: s.cpuTotal / 100, memory: s.memUsedFraction)
        if showNumbers {
            let font = NSFont.monospacedDigitSystemFont(ofSize: 11, weight: .medium)
            button.attributedTitle = NSAttributedString(
                string: String(format: " %.0f%% · %@G", s.cpuTotal, Format.gigabytes(s.memUsed))
                + (store.temperature(store.activeSource).map {
                    String(format: " · %@%.0f°", store.activeSource == .chip ? "" : store.activeSource.short + " ", $0)
                } ?? ""),
                attributes: [.font: font])
        } else {
            button.title = ""
        }
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        store.updateMacmon()   // picks up macmon if it was installed since launch
        let s = store.snapshot
        summary.attributedTitle = NSAttributedString(
            string: String(format: "CPU %.0f%%  ·  RAM %@ of %@  ·  %@", s.cpuTotal,
                           Format.bytes(s.memUsed), Format.bytes(s.memTotal), store.temperatureLabel ?? s.thermalLabel),
            attributes: [.font: NSFont.monospacedDigitSystemFont(ofSize: 12, weight: .regular)])
        menu.addItem(summary)
        menu.addItem(.separator())

        let toggle = NSMenuItem(title: "Show Floating Gauge", action: #selector(toggleOverlay), keyEquivalent: "g")
        toggle.target = self
        toggle.state = overlay.isVisible ? .on : .off
        menu.addItem(toggle)

        let position = NSMenuItem(title: "Gauge Position", action: nil, keyEquivalent: "")
        let positions = NSMenu()
        for corner in Corner.allCases {
            let entry = NSMenuItem(title: corner.title, action: #selector(choose(_:)), keyEquivalent: "")
            entry.target = self
            entry.representedObject = corner.rawValue
            entry.state = overlay.corner == corner ? .on : .off
            positions.addItem(entry)
        }
        position.submenu = positions
        menu.addItem(position)

        let numbers = NSMenuItem(title: "Show Numbers in Menu Bar", action: #selector(toggleNumbers), keyEquivalent: "")
        numbers.target = self
        numbers.state = showNumbers ? .on : .off
        menu.addItem(numbers)

        let sensor = NSMenuItem(title: "Temperature Sensor", action: nil, keyEquivalent: "")
        let sensors = NSMenu()
        for source in TempSource.allCases {
            let value = store.temperature(source).map { String(format: "%.0f °C", $0) }
                ?? (source.needsMacmon ? (store.temperatureAvailable ? "—" : "needs macmon") : "not available")
            let entry = NSMenuItem(title: "\(source.title)  —  \(value)", action: #selector(chooseSensor(_:)), keyEquivalent: "")
            entry.target = self
            entry.representedObject = source.rawValue
            entry.state = store.tempSource == source ? .on : .off
            if source.needsMacmon && !TemperatureReader.isSupported { continue }         // no GPU sensor via macmon on Intel
            if store.temperature(source) == nil && !source.needsMacmon { entry.isEnabled = false }
            sensors.addItem(entry)
        }
        if !store.fans.isEmpty {
            sensors.addItem(.separator())
            let rpm = store.fans.map { String(format: "%.0f", $0.rpm) }.joined(separator: " · ")
            let fans = NSMenuItem(title: "Fans  —  \(rpm) rpm", action: nil, keyEquivalent: "")
            fans.isEnabled = false
            sensors.addItem(fans)
        }
        if !store.temperatureAvailable && TemperatureReader.isSupported {
            sensors.addItem(.separator())
            let more = NSMenuItem(title: "Add GPU and Fan Readings…", action: #selector(explainTemperature), keyEquivalent: "")
            more.target = self
            sensors.addItem(more)
        }
        sensor.submenu = sensors
        menu.addItem(sensor)

        let details = NSMenuItem(title: "Open Details…", action: #selector(details), keyEquivalent: "d")
        details.target = self
        menu.addItem(details)
        menu.addItem(.separator())

        let login = NSMenuItem(title: "Open at Login", action: #selector(toggleLogin), keyEquivalent: "")
        login.target = self
        login.state = SMAppService.mainApp.status == .enabled ? .on : .off
        menu.addItem(login)

        let about = NSMenuItem(title: "About Mac Vitals", action: #selector(showAbout), keyEquivalent: "")
        about.target = self
        menu.addItem(about)
        menu.addItem(NSMenuItem(title: "Quit Mac Vitals", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q"))
    }

    @objc private func toggleOverlay() { overlay.isVisible ? overlay.hide() : overlay.show() }
    @objc private func choose(_ sender: NSMenuItem) {
        if let raw = sender.representedObject as? String, let corner = Corner(rawValue: raw) { overlay.corner = corner }
    }
    @objc private func toggleNumbers() { showNumbers.toggle() }
    @objc private func chooseSensor(_ sender: NSMenuItem) {
        guard let raw = sender.representedObject as? String, let source = TempSource(rawValue: raw) else { return }
        if source.needsMacmon && !store.temperatureAvailable { explainTemperature(); return }
        store.tempSource = source
    }
    @objc private func details() { openDetails() }
    @objc private func explainTemperature() {
        let alert = NSAlert()
        alert.messageText = "Add GPU temperature and fan speed"
        alert.informativeText = """
        Chip, body and SSD temperatures work out of the box. macOS keeps the GPU temperature and fan \
        speeds for admin tools, but the free, open-source macmon reads them without a password, and \
        Mac Vitals uses it automatically once it is installed.

        Install it with Homebrew in Terminal:
            brew install macmon

        Then open this menu again.
        """
        alert.addButton(withTitle: "Copy Command")
        alert.addButton(withTitle: "About macmon")
        alert.addButton(withTitle: "Close")
        NSApp.activate(ignoringOtherApps: true)
        switch alert.runModal() {
        case .alertFirstButtonReturn:
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString("brew install macmon", forType: .string)
        case .alertSecondButtonReturn:
            NSWorkspace.shared.open(URL(string: "https://github.com/vladkens/macmon")!)
        default: break
        }
    }

    @objc private func showAbout() {
        NSApp.activate(ignoringOtherApps: true)
        NSApp.orderFrontStandardAboutPanel(nil)
    }
    @objc private func toggleLogin() {
        do {
            if SMAppService.mainApp.status == .enabled { try SMAppService.mainApp.unregister() }
            else { try SMAppService.mainApp.register() }
        } catch {
            let alert = NSAlert()
            alert.messageText = "Couldn't change Open at Login"
            alert.informativeText = "Move Mac Vitals to your Applications folder and try again.\n\n\(error.localizedDescription)"
            NSApp.activate(ignoringOtherApps: true)
            alert.runModal()
        }
    }

    /// A template image (adapts to light and dark menu bars): two 270° arcs filled to the current values.
    static func gaugeImage(cpu: Double, memory: Double) -> NSImage {
        let size = NSSize(width: 18, height: 18)
        let image = NSImage(size: size, flipped: false) { rect in
            let center = NSPoint(x: rect.midX, y: rect.midY)
            func arc(radius: CGFloat, fraction: Double, alpha: CGFloat) {
                let start: CGFloat = 225, sweep: CGFloat = 270 * CGFloat(max(0, min(1, fraction)))
                let path = NSBezierPath()
                path.appendArc(withCenter: center, radius: radius, startAngle: start, endAngle: start - sweep, clockwise: true)
                path.lineWidth = 2.2
                path.lineCapStyle = .round
                NSColor.black.withAlphaComponent(alpha).setStroke()
                if sweep > 0.5 { path.stroke() }
            }
            arc(radius: 7.4, fraction: 1, alpha: 0.28)
            arc(radius: 3.9, fraction: 1, alpha: 0.28)
            arc(radius: 7.4, fraction: cpu, alpha: 1)
            arc(radius: 3.9, fraction: memory, alpha: 1)
            return true
        }
        image.isTemplate = true
        return image
    }
}
