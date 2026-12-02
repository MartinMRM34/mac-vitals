import AppKit
import SwiftUI

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    private let store = VitalsStore()
    private var overlay: OverlayController!
    private var statusMenu: StatusMenuController!
    private var detailsWindow: NSWindow?

    func applicationDidFinishLaunching(_ notification: Notification) {
        overlay = OverlayController(store: store)
        statusMenu = StatusMenuController(store: store, overlay: overlay) { [weak self] in self?.showDetails() }
        store.onUpdate = { [weak self] snapshot in self?.statusMenu.update(snapshot) }
        store.start()
        if !UserDefaults.standard.bool(forKey: "overlayHidden") { overlay.show() }
    }

    func applicationWillTerminate(_ notification: Notification) {
        store.stopTemperature()
    }

    func showDetails() {
        if detailsWindow == nil {
            let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 440, height: 1000),
                                  styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView],
                                  backing: .buffered, defer: false)
            window.title = "Mac Vitals"
            window.titlebarAppearsTransparent = true
            window.isReleasedWhenClosed = false
            window.delegate = self
            window.contentView = NSHostingView(rootView: DetailsView().environmentObject(store))
            if let visible = NSScreen.main?.visibleFrame, visible.height < 1000 {
                window.setContentSize(NSSize(width: 440, height: visible.height - 40))
            }
            window.center()
            window.setFrameAutosaveName("DetailsWindow")
            detailsWindow = window
        }
        NSApp.activate(ignoringOtherApps: true)
        detailsWindow?.makeKeyAndOrderFront(nil)
        store.wantsProcesses = true
    }

    /// The window is kept (not released) when closed, so SwiftUI's onDisappear can't be relied on:
    /// stop the per-app sampling and macmon here.
    func windowWillClose(_ notification: Notification) {
        store.wantsProcesses = false
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        showDetails()   // opening the app again from Finder or Spotlight shows the details window
        return false
    }
}

MainActor.assumeIsolated {
    let app = NSApplication.shared
    let delegate = AppDelegate()
    app.delegate = delegate
    app.setActivationPolicy(.accessory)   // menu bar only: no Dock icon, no app switcher entry
    app.run()
}
