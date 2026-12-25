import AppKit
import CoreGraphics
import KitteKit

/// Finds the window an action lands on, so "did the screen react?" can
/// watch that window instead of the whole display.
enum WindowLookup {
    private static func windows() -> [[String: Any]] {
        (CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]]) ?? []
    }

    private static func frame(_ w: [String: Any]) -> CGRect? {
        guard let d = w[kCGWindowBounds as String] as? NSDictionary else { return nil }
        return CGRect(dictionaryRepresentation: d)
    }

    /// The normal window under `point` (global points), widened a little for
    /// popovers and menus near it. nil when the point is on the Dock, the menu
    /// bar or another system layer: then the whole screen counts.
    static func focusRect(at point: CGPoint) -> CGRect? {
        let me = ProcessInfo.processInfo.processIdentifier
        for w in windows() {
            guard let pid = w[kCGWindowOwnerPID as String] as? pid_t, pid != me,
                  let f = frame(w), f.contains(point) else { continue }
            let layer = w[kCGWindowLayer as String] as? Int ?? 0
            return layer == 0 ? f.insetBy(dx: -60, dy: -60) : nil
        }
        return nil
    }

    /// The window the user is working in: the front window of the frontmost
    /// app that is not Kitte, exact frame.
    static func windowInUse() -> CGRect? {
        let me = ProcessInfo.processInfo.processIdentifier
        let front = NSWorkspace.shared.frontmostApplication?.processIdentifier
        for w in windows() {
            guard let pid = w[kCGWindowOwnerPID as String] as? pid_t, pid != me, front == nil || pid == front,
                  (w[kCGWindowLayer as String] as? Int ?? 0) == 0,
                  let f = frame(w), f.width > 80, f.height > 60 else { continue }
            return f
        }
        return nil
    }

    /// The normal window that holds `point` (not Kitte), exact frame.
    static func window(containing point: CGPoint) -> CGRect? {
        let me = ProcessInfo.processInfo.processIdentifier
        for w in windows() {
            guard let pid = w[kCGWindowOwnerPID as String] as? pid_t, pid != me,
                  (w[kCGWindowLayer as String] as? Int ?? 0) == 0,
                  let f = frame(w), f.contains(point), f.width > 80 else { continue }
            return f
        }
        return nil
    }

    /// The app that owns the topmost visible window at `point` (not Kitte).
    static func owner(at point: CGPoint) -> pid_t? {
        let me = ProcessInfo.processInfo.processIdentifier
        for w in windows() {
            guard let pid = w[kCGWindowOwnerPID as String] as? pid_t, pid != me,
                  (w[kCGWindowAlpha as String] as? Double ?? 1) > 0.05,
                  let f = frame(w), f.contains(point) else { continue }
            return pid
        }
        return nil
    }

    /// The normal windows on screen but Kitte's, front to back, with their apps.
    static func owners() -> [WindowOwner] {
        let me = ProcessInfo.processInfo.processIdentifier
        var apps: [pid_t: NSRunningApplication?] = [:]
        return windows().compactMap { w in
            guard let pid = w[kCGWindowOwnerPID as String] as? pid_t, pid != me,
                  (w[kCGWindowLayer as String] as? Int ?? 0) == 0,
                  (w[kCGWindowAlpha as String] as? Double ?? 1) > 0.05,
                  let f = frame(w), f.width > 4, f.height > 4 else { return nil }
            let app = apps[pid] ?? NSRunningApplication(processIdentifier: pid)
            apps[pid] = app
            let id = app?.activationPolicy == .regular ? app?.bundleIdentifier : nil
            return WindowOwner(frame: f, bundleID: id, name: app?.localizedName ?? (w[kCGWindowOwnerName as String] as? String ?? "another app"))
        }
    }

    /// Whether the app has a regular window on screen.
    static func hasWindow(pid: pid_t) -> Bool {
        windows().contains { w in
            (w[kCGWindowOwnerPID as String] as? pid_t) == pid && (w[kCGWindowLayer as String] as? Int ?? 0) == 0 &&
                (frame(w).map { $0.width > 50 && $0.height > 50 } ?? false)
        }
    }

    /// The front window of the frontmost app (keyboard actions land there).
    static func frontWindowRect() -> CGRect? {
        guard let pid = NSWorkspace.shared.frontmostApplication?.processIdentifier else { return nil }
        for w in windows() {
            guard (w[kCGWindowOwnerPID as String] as? pid_t) == pid, (w[kCGWindowLayer as String] as? Int ?? 0) == 0,
                  let f = frame(w), f.width > 50, f.height > 50 else { continue }
            return f.insetBy(dx: -60, dy: -60)
        }
        return nil
    }
    /// One window on screen, front to back.
    struct Entry: Equatable {
        var id: CGWindowID
        var frame: CGRect
        /// Covers what is behind it (not a see-through overlay).
        var solid: Bool
    }

    /// Every window on screen but Kitte's, front to back.
    static func stack() -> [Entry] {
        let me = ProcessInfo.processInfo.processIdentifier
        let screen = NSScreen.screens.map(\.frame).reduce(CGRect.null) { $0.union($1) }
        return windows().compactMap { w in
            guard let pid = w[kCGWindowOwnerPID as String] as? pid_t, pid != me,
                  let id = w[kCGWindowNumber as String] as? CGWindowID,
                  let f = frame(w), f.width > 4, f.height > 4 else { return nil }
            let layer = w[kCGWindowLayer as String] as? Int ?? 0
            let alpha = w[kCGWindowAlpha as String] as? Double ?? 1
            // Big windows above the normal layer are see-through overlays
            // (other apps' notch or cursor layers): they hide nothing.
            let overlay = layer != 0 && f.width * f.height > 0.6 * screen.width * screen.height
            return Entry(id: id, frame: f, solid: alpha > 0.05 && !overlay)
        }
    }

    /// The normal window (not Kitte) under `point`, with its id.
    static func entry(containing point: CGPoint) -> Entry? {
        let me = ProcessInfo.processInfo.processIdentifier
        for w in windows() {
            guard let pid = w[kCGWindowOwnerPID as String] as? pid_t, pid != me,
                  let f = frame(w), f.contains(point),
                  (w[kCGWindowAlpha as String] as? Double ?? 1) > 0.05 else { continue }
            // System layers (the Dock's and Screenshot's see-through full-screen
            // windows, menus) are not what the mark is on: look under them.
            guard (w[kCGWindowLayer as String] as? Int ?? 0) == 0 else { continue }
            guard f.width > 80, let id = w[kCGWindowNumber as String] as? CGWindowID else { return nil }
            return Entry(id: id, frame: f, solid: true)
        }
        return nil
    }

    /// The middle of the text field or control that has the keyboard (global points).
    /// True when the focused field is a password field (anywhere: apps or web pages).
    static func focusedIsSecure() -> Bool {
        let system = AXUIElementCreateSystemWide()
        AXUIElementSetMessagingTimeout(system, 0.2)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(system, kAXFocusedUIElementAttribute as CFString, &value) == .success,
              let v = value, CFGetTypeID(v) == AXUIElementGetTypeID() else { return false }
        let el = v as! AXUIElement
        for attr in [kAXSubroleAttribute, kAXRoleAttribute] {
            var r: CFTypeRef?
            if AXUIElementCopyAttributeValue(el, attr as CFString, &r) == .success, let s = r as? String, s == "AXSecureTextField" { return true }
        }
        return false
    }

    /// What the focused one-line text field holds (search boxes, forms), or
    /// nil when the focus is elsewhere, is a password, or cannot be read.
    static func focusedFieldText() -> String? {
        let system = AXUIElementCreateSystemWide()
        AXUIElementSetMessagingTimeout(system, 0.2)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(system, kAXFocusedUIElementAttribute as CFString, &value) == .success,
              let v = value, CFGetTypeID(v) == AXUIElementGetTypeID() else { return nil }
        let el = v as! AXUIElement
        func str(_ name: String) -> String? {
            var r: CFTypeRef?
            return AXUIElementCopyAttributeValue(el, name as CFString, &r) == .success ? r as? String : nil
        }
        guard let role = str(kAXRoleAttribute), ["AXTextField", "AXComboBox", "AXSearchField"].contains(role),
              str(kAXSubroleAttribute) != "AXSecureTextField" else { return nil }
        return str(kAXValueAttribute)
    }

    /// The end of the text caret in the focused field (global points), so
    /// the writing dot can follow the text as it is typed.
    static func caretPoint() -> CGPoint? {
        let system = AXUIElementCreateSystemWide()
        AXUIElementSetMessagingTimeout(system, 0.15)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(system, kAXFocusedUIElementAttribute as CFString, &value) == .success,
              let v = value, CFGetTypeID(v) == AXUIElementGetTypeID() else { return nil }
        let el = v as! AXUIElement
        var rangeValue: CFTypeRef?
        guard AXUIElementCopyAttributeValue(el, kAXSelectedTextRangeAttribute as CFString, &rangeValue) == .success,
              let rv = rangeValue, CFGetTypeID(rv) == AXValueGetTypeID() else { return nil }
        var range = CFRange()
        guard axGet(rv, .cfRange, &range) else { return nil }
        // The character just before the caret (its right edge), or the caret itself.
        var probe = CFRange(location: max(0, range.location + range.length - 1), length: range.location + range.length > 0 ? 1 : 0)
        guard let probeValue = AXValueCreate(.cfRange, &probe) else { return nil }
        var boundsValue: CFTypeRef?
        guard AXUIElementCopyParameterizedAttributeValue(el, kAXBoundsForRangeParameterizedAttribute as CFString, probeValue, &boundsValue) == .success,
              let bv = boundsValue, CFGetTypeID(bv) == AXValueGetTypeID() else { return nil }
        var rect = CGRect.zero
        guard axGet(bv, .cgRect, &rect), rect.height > 1, rect.height < 200 else { return nil }
        // Right-to-left text ends on the left of its last character; the
        // field's own direction is not exposed, so use the character's script.
        var textValue: CFTypeRef?
        var rtl = false
        if AXUIElementCopyAttributeValue(el, kAXValueAttribute as CFString, &textValue) == .success, let t = textValue as? String,
           let last = t.unicodeScalars.reversed().first(where: { CharacterSet.letters.contains($0) }) {
            rtl = (0x0590...0x08FF).contains(Int(last.value))
        }
        return CGPoint(x: rtl ? rect.minX - 7 : rect.maxX + 7, y: rect.midY)
    }

    static func focusedPoint() -> CGPoint? {
        let system = AXUIElementCreateSystemWide()
        AXUIElementSetMessagingTimeout(system, 0.3)
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(system, kAXFocusedUIElementAttribute as CFString, &value) == .success,
              let v = value, CFGetTypeID(v) == AXUIElementGetTypeID() else { return nil }
        let el = v as! AXUIElement
        guard let pos = axPoint(el, kAXPositionAttribute), let size = axSize(el, kAXSizeAttribute),
              size.width > 2, size.height > 2, size.width < 3000 else { return nil }
        // A long field: near its start, where typing shows.
        let x = size.width > 260 ? pos.x + min(60, size.width / 2) : pos.x + size.width / 2
        return CGPoint(x: x, y: pos.y + size.height / 2)
    }

    /// Where an app's icon sits in the Dock (global points); nil when it is
    /// not there or the Dock is hidden.
    static func dockIcon(named name: String, app: URL? = nil) -> CGPoint? {
        guard let dock = NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.dock").first else { return nil }
        let ax = AXUIElementCreateApplication(dock.processIdentifier)
        AXUIElementSetMessagingTimeout(ax, 0.3)
        let key = name.lowercased()
        let file = app?.standardizedFileURL.path
        for list in children(ax) {
            for item in children(list) {
                var t: CFTypeRef?, u: CFTypeRef?
                AXUIElementCopyAttributeValue(item, kAXTitleAttribute as CFString, &t)
                AXUIElementCopyAttributeValue(item, kAXURLAttribute as CFString, &u)
                let title = (t as? String)?.lowercased() ?? ""
                let path = ((u as? URL) ?? (u as? NSURL).map { $0 as URL })?.standardizedFileURL.path
                let byFile = file != nil && path != nil && path!.trimmingCharacters(in: CharacterSet(charactersIn: "/")) == file!.trimmingCharacters(in: CharacterSet(charactersIn: "/"))
                let byName = !title.isEmpty && (title == key || title.hasPrefix(key + " ") || key.hasPrefix(title + " "))
                guard byFile || byName,
                      let pos = axPoint(item, kAXPositionAttribute), let size = axSize(item, kAXSizeAttribute) else { continue }
                let c = CGPoint(x: pos.x + size.width / 2, y: pos.y + size.height / 2)
                let screens = NSScreen.screens.map { s -> CGRect in
                    let h = NSScreen.screens.first?.frame.height ?? s.frame.height
                    return CGRect(x: s.frame.minX, y: h - s.frame.maxY, width: s.frame.width, height: s.frame.height)
                }
                return screens.contains { $0.insetBy(dx: 2, dy: 2).contains(c) } ? c : nil
            }
        }
        return nil
    }

    private static func children(_ el: AXUIElement) -> [AXUIElement] {
        var v: CFTypeRef?
        guard AXUIElementCopyAttributeValue(el, kAXChildrenAttribute as CFString, &v) == .success else { return [] }
        return (v as? [AXUIElement]) ?? []
    }

    private static func axPoint(_ el: AXUIElement, _ attr: String) -> CGPoint? {
        var v: CFTypeRef?
        guard AXUIElementCopyAttributeValue(el, attr as CFString, &v) == .success, let v,
              CFGetTypeID(v) == AXValueGetTypeID() else { return nil }
        var p = CGPoint.zero
        return axGet(v, .cgPoint, &p) ? p : nil
    }

    private static func axSize(_ el: AXUIElement, _ attr: String) -> CGSize? {
        var v: CFTypeRef?
        guard AXUIElementCopyAttributeValue(el, attr as CFString, &v) == .success, let v,
              CFGetTypeID(v) == AXValueGetTypeID() else { return nil }
        var sz = CGSize.zero
        return axGet(v, .cgSize, &sz) ? sz : nil
    }

    /// The front window of an app (exact frame).
    static func frontWindow(pid: pid_t) -> CGRect? {
        for w in windows() {
            guard (w[kCGWindowOwnerPID as String] as? pid_t) == pid, (w[kCGWindowLayer as String] as? Int ?? 0) == 0,
                  let f = frame(w), f.width > 80, f.height > 60 else { continue }
            return f
        }
        return nil
    }
}
