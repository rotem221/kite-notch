import AppKit
import ApplicationServices
import KitteKit

/// Reads the front app's controls (and open menus, sheets and the Dock)
/// through the Accessibility API, so the model can target a button or link
/// by name in any app or web page, including ones it has never seen.
final class AXElementReader: ElementProvider {
    /// When the screen last changed (the live view), nil without one.
    var lastChange: (() -> Date?)?
    /// False while the user asked not to look: nothing is read either.
    var mayLook: () -> Bool = { true }
    /// How many readings done ahead were used (for the log).
    private(set) var earlyUsed = 0
    private var early: (pid: pid_t, startedAt: Date, reading: Task<UISnapshot?, Never>)?

    /// Reads the controls now, for a task that is probably about to start.
    func prepare() {
        guard mayLook(), let front = NSWorkspace.shared.frontmostApplication else { return }
        early = (front.processIdentifier, Date(), Task { await self.read() })
    }

    func dropPrepared() { early = nil }

    func snapshot() async -> UISnapshot? {
        guard mayLook() else { return nil }
        let snap = await current()
        guard mayLook() else { return nil }
        if let snap { VoiceController.onScreen = ScreenNames.pick(snap) }
        return snap
    }

    private func current() async -> UISnapshot? {
        // A reading done ahead serves once, and only if nothing changed since.
        if let e = early {
            early = nil
            let snap = await e.reading.value
            let same = NSWorkspace.shared.frontmostApplication?.processIdentifier == e.pid
            if let snap, EarlyLook.isCurrent(startedAt: e.startedAt, sameApp: same, lastChange: lastChange?()) {
                earlyUsed += 1
                return snap
            }
        }
        return await read()
    }

    private func read() async -> UISnapshot? {
        guard AXIsProcessTrusted() else { return nil }
        let me = ProcessInfo.processInfo.processIdentifier
        guard let front = NSWorkspace.shared.frontmostApplication, front.processIdentifier != me else { return nil }
        let pid = front.processIdentifier
        let name = front.localizedName ?? "App"
        let dock = NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.dock").first?.processIdentifier
        return await Task.detached(priority: .userInitiated) {
            Self.read(pid: pid, appName: name, dockPID: dock)
        }.value
    }

    func selection() async -> TextSelection? {
        guard AXIsProcessTrusted(), let front = NSWorkspace.shared.frontmostApplication, front.processIdentifier != ProcessInfo.processInfo.processIdentifier else { return nil }
        let pid = front.processIdentifier
        return await Task.detached(priority: .userInitiated) {
            let app = AXUIElementCreateApplication(pid)
            AXUIElementSetMessagingTimeout(app, 0.25)
            return Self.attr(app, kAXFocusedUIElementAttribute).flatMap(axElement).flatMap(Self.selection)
        }.value
    }

    /// What is selected in the element that has the keyboard (or, in a web
    /// page, in the page). Never from a password field.
    nonisolated static func selection(_ e: AXUIElement) -> TextSelection? {
        AXUIElementSetMessagingTimeout(e, 0.25)
        guard string(e, kAXSubroleAttribute) != "AXSecureTextField", string(e, kAXRoleAttribute) != "AXSecureTextField" else { return nil }
        let field = ["AXTextField", "AXTextArea", "AXComboBox"].contains(string(e, kAXRoleAttribute) ?? "")
        var text = attr(e, kAXSelectedTextAttribute) as? String
        // In a web page this is what is marked anywhere in the page: not in
        // the field, when the field itself says that nothing is.
        if text == nil || (text == "" && !field), let range = attr(e, "AXSelectedTextMarkerRange") {
            var v: CFTypeRef?
            if AXUIElementCopyParameterizedAttributeValue(e, "AXStringForTextMarkerRange" as CFString, range, &v) == .success { text = v as? String }
        }
        // Only dots: a password marked in a page.
        guard let marked = text, marked.contains(where: { $0 != "•" }) else { return nil }
        func settable(_ name: String) -> Bool {
            var yes: DarwinBoolean = false
            return AXUIElementIsAttributeSettable(e, name as CFString, &yes) == .success && yes.boolValue
        }
        return TextSelection(text, editable: field && (settable(kAXValueAttribute) || settable(kAXSelectedTextAttribute)))
    }

    // MARK: Reading (off the main thread)

    nonisolated static let roles: [String: String] = [
        "AXButton": "button", "AXCheckBox": "checkbox", "AXRadioButton": "radio", "AXPopUpButton": "popup",
        "AXMenuButton": "menu button", "AXComboBox": "combo box", "AXTextField": "text field", "AXTextArea": "text area",
        "AXSecureTextField": "password field", "AXLink": "link", "AXSlider": "slider", "AXIncrementor": "stepper",
        "AXDisclosureTriangle": "disclosure", "AXMenuItem": "menu item", "AXMenuBarItem": "menu",
        "AXTab": "tab", "AXSwitch": "switch", "AXColorWell": "color well", "AXDateField": "date field",
        "AXRow": "row", "AXCell": "cell", "AXImage": "image", "AXStaticText": "text", "AXHeading": "heading",
        "AXDockItem": "dock item", "AXSegmentedControl": "segmented",
    ]

    nonisolated static func attr(_ e: AXUIElement, _ name: String) -> CFTypeRef? {
        var v: CFTypeRef?
        return AXUIElementCopyAttributeValue(e, name as CFString, &v) == .success ? v : nil
    }

    /// Bidi marks and isolates that apps put around localized names.
    nonisolated static let invisibles = CharacterSet(charactersIn: "\u{200E}\u{200F}\u{202A}\u{202B}\u{202C}\u{202D}\u{202E}\u{2066}\u{2067}\u{2068}\u{2069}\u{FEFF}")

    nonisolated static func string(_ e: AXUIElement, _ name: String) -> String? {
        guard let v = attr(e, name) else { return nil }
        if let s = v as? String {
            return String(s.unicodeScalars.filter { !invisibles.contains($0) }).trimmingCharacters(in: .whitespacesAndNewlines)
        }
        if let n = v as? NSNumber, CFGetTypeID(v) != CFBooleanGetTypeID() { return n.stringValue }
        if let u = v as? URL { return u.absoluteString }
        return nil
    }

    nonisolated static func bool(_ e: AXUIElement, _ name: String) -> Bool? {
        (attr(e, name) as? NSNumber)?.boolValue
    }

    nonisolated static func frame(_ e: AXUIElement) -> CGRect? {
        guard let p = attr(e, kAXPositionAttribute), let s = attr(e, kAXSizeAttribute),
              CFGetTypeID(p) == AXValueGetTypeID(), CFGetTypeID(s) == AXValueGetTypeID() else { return nil }
        var point = CGPoint.zero, size = CGSize.zero
        axGet(p, .cgPoint, &point)
        axGet(s, .cgSize, &size)
        return CGRect(origin: point, size: size)
    }

    nonisolated static func children(_ e: AXUIElement) -> [AXUIElement] {
        // Web areas list only the visible part under this attribute; fall back to all children.
        if let v = attr(e, "AXVisibleChildren") as? [AXUIElement], !v.isEmpty { return v }
        return (attr(e, kAXChildrenAttribute) as? [AXUIElement]) ?? []
    }

    nonisolated static func read(pid: pid_t, appName: String, dockPID: pid_t?) -> UISnapshot {
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, 0.25)
        // Chromium and Electron build their accessibility tree only when asked.
        AXUIElementSetAttributeValue(app, "AXManualAccessibility" as CFString, kCFBooleanTrue)

        var elements: [UIElement] = []
        var visited = 0, complete = true
        let deadline = Date().addingTimeInterval(0.6)
        let window = (attr(app, kAXFocusedWindowAttribute)).flatMap(axElement)
        let windowFrame = window.flatMap(frame)
        let title = window.flatMap { string($0, kAXTitleAttribute) }
        var url: String?
        let focused = (attr(app, kAXFocusedUIElementAttribute)).flatMap(axElement)


        func visit(_ e: AXUIElement, depth: Int, clip: CGRect?) {
            guard visited < 4000, Date() < deadline else { complete = false; return }
            guard depth < 60 else { return }
            visited += 1
            let role = string(e, kAXRoleAttribute) ?? ""
            let subrole = string(e, kAXSubroleAttribute) ?? ""
            if role == "AXWebArea", url == nil { url = string(e, "AXURL") }
            let f = frame(e)
            if let f, let clip, !f.isEmpty, !f.intersects(clip) { return } // scrolled out of view
            if role == "AXMenuBar" {
                // Top-level menus only, unless one is open.
                for item in children(e) { visit(item, depth: depth + 1, clip: nil) }
                return
            }
            if let short = roles[role], let f, f.width >= 2, f.height >= 2 {
                var label = string(e, kAXTitleAttribute) ?? ""
                if label.isEmpty { label = string(e, kAXDescriptionAttribute) ?? "" }
                if label.isEmpty, role == "AXStaticText" || role == "AXHeading" { label = string(e, kAXValueAttribute) ?? "" }
                if label.isEmpty { label = string(e, "AXPlaceholderValue").map { "placeholder: " + $0 } ?? "" }
                if label.isEmpty { label = string(e, kAXHelpAttribute) ?? "" }
                if label.isEmpty, role == "AXImage" { label = "" }
                let isField = ["AXTextField", "AXTextArea", "AXComboBox", "AXSecureTextField"].contains(role)
                var value: String?
                if isField, role != "AXSecureTextField" { value = string(e, kAXValueAttribute) }
                if role == "AXCheckBox" || role == "AXRadioButton" || subrole == "AXSwitch" {
                    value = (attr(e, kAXValueAttribute) as? NSNumber).map { $0.intValue == 1 ? "on" : "off" }
                }
                let keep = !label.isEmpty || isField
                // Plain text and images only when they say something short.
                let quiet = (role == "AXStaticText" && label.count > 120) || (role == "AXImage" && label.isEmpty)
                if keep, !quiet {
                    var shortRole = short
                    if subrole == "AXSearchField" { shortRole = "search field" }
                    if subrole == "AXTabButton" { shortRole = "tab" }
                    if subrole == "AXCloseButton" { shortRole = "close button"; if label.isEmpty { label = "close" } }
                    let isFocused = focused.map { CFEqual($0, e) } ?? false
                    elements.append(UIElement(role: shortRole, label: label.isEmpty ? "(empty)" : label, frame: f,
                                              value: value, enabled: bool(e, kAXEnabledAttribute) ?? true, focused: isFocused))
                }
                // A link's or button's own text is already its label.
                if ["AXButton", "AXLink", "AXMenuItem", "AXMenuBarItem", "AXPopUpButton", "AXDockItem"].contains(role), !label.isEmpty { return }
            }
            let innerClip: CGRect? = (role == "AXScrollArea" || role == "AXWebArea") ? (f.map { clip?.intersection($0) ?? $0 } ?? clip) : clip
            for child in children(e) { visit(child, depth: depth + 1, clip: innerClip) }
        }

        // Windows (front first), sheets and open menus belong to the app element.
        if let window { visit(window, depth: 0, clip: windowFrame) }
        for child in children(app) where window.map({ !CFEqual($0, child) }) ?? true {
            let role = string(child, kAXRoleAttribute)
            if role == "AXWindow" { continue } // other windows: not the focus
            visit(child, depth: 0, clip: nil)
        }
        let all = complete
        // The Dock: open any app by name.
        if let dockPID {
            let dock = AXUIElementCreateApplication(dockPID)
            AXUIElementSetMessagingTimeout(dock, 0.2)
            for list in children(dock) { visit(list, depth: 0, clip: nil) }
        }
        return UISnapshot(app: appName, window: title, url: url, elements: elements, complete: all)
    }
}
