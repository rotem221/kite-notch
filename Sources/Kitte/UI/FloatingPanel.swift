import AppKit
import KitteKit
import SwiftUI

/// The floating assistant panel: always on top, never activates the app,
/// follows you across Spaces, never appears in the model's screenshots, and steps
/// aside when the agent is about to act under it.
final class FloatingPanel: NSPanel {
    init(contentRect: NSRect) {
        super.init(
            contentRect: contentRect,
            styleMask: [.nonactivatingPanel, .titled, .closable, .resizable, .fullSizeContentView],
            backing: .buffered,
            defer: false
        )
        isFloatingPanel = true
        level = .floating
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        titleVisibility = .hidden
        titlebarAppearsTransparent = true
        isMovableByWindowBackground = true
        hidesOnDeactivate = false
        becomesKeyOnlyIfNeeded = true
        isReleasedWhenClosed = false
        sharingType = .readOnly
        backgroundColor = .clear
        standardWindowButton(.miniaturizeButton)?.isHidden = true
        standardWindowButton(.zoomButton)?.isHidden = true
        minSize = NSSize(width: 320, height: 220)
        setFrameAutosaveName("KitePanel")
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
}

final class PanelController {
    let panel: FloatingPanel
    let model: AppModel
    var openSettingsAction: (() -> Void)?

    init(model: AppModel) {
        self.model = model
        let screen = NSScreen.main?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        let size = NSSize(width: 380, height: 560)
        let origin = NSPoint(x: screen.maxX - size.width - 20, y: screen.minY + 20)
        panel = FloatingPanel(contentRect: NSRect(origin: origin, size: size))
        let root = PanelView(model: model)
            .inLanguage(of: model)
        panel.contentView = NSHostingView(rootView: root)
        model.panel = self
    }

    func show() {
        panel.alphaValue = model.settings.panelOpacity
        panel.orderFrontRegardless()
    }

    func toggle() {
        if panel.isVisible { panel.orderOut(nil) } else { show() }
    }

    func openSettings() { openSettingsAction?() }

    /// After the user submits a task, hand the keyboard back to the app they
    /// were working in, so the agent's keystrokes land there.
    func returnFocusToFrontApp() {
        panel.makeFirstResponder(nil)
        panel.resignKey()
        if let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier != ProcessInfo.processInfo.processIdentifier {
            app.activate()
        }
    }

    /// Moves the panel to another corner when `global` (Quartz, top-left
    /// origin) falls under it.
    func avoid(_ global: CGPoint) {
        guard panel.isVisible, let primary = NSScreen.screens.first else { return }
        let h = primary.frame.height
        func toQuartz(_ r: NSRect) -> CGRect { CGRect(x: r.minX, y: h - r.maxY, width: r.width, height: r.height) }
        let panelQ = toQuartz(panel.frame)
        let screen = NSScreen.screens.first { toQuartz($0.frame).contains(CGPoint(x: panelQ.midX, y: panelQ.midY)) } ?? primary
        let target = CGRect(x: global.x, y: global.y, width: 1, height: 1)
        guard let origin = PanelPlacement.avoid(panel: panelQ, target: target, screen: toQuartz(screen.visibleFrame)) else { return }
        let appKitOrigin = NSPoint(x: origin.x, y: h - origin.y - panelQ.height)
        // Not animated: the click may follow right away.
        panel.setFrameOrigin(appKitOrigin)
    }
}
