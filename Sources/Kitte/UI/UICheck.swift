#if KITTE_TEST_HOOKS
import AppKit
import KitteKit
import ScreenCaptureKit
import SwiftUI

/// `--ui-check <folder> [--english] [--dark]`: every window and message of
/// Kitte as macOS really draws it (glass too), in windows that lie under the
/// desktop picture where nobody sees them; made-up words. Then each button in
/// it is listed: without a name, or too small to hit, is a fault. And the
/// buttons that decide something are pressed.
enum UICheck {
    /// Behaves as the one with the keyboard, without taking it from the user.
    private final class AsIfKey: NSWindow {
        override var canBecomeKey: Bool { true }
        override var isKeyWindow: Bool { true }
    }
    private static var faults: [String] = []
    private static var count = 0
    private static let below = NSWindow.Level(Int(CGWindowLevelForKey(.desktopWindow)) - 2)

    private static func window(_ size: CGSize, level: Int, _ view: NSView, key: Bool = false) -> NSWindow {
        let w = (key ? AsIfKey.self : NSWindow.self).init(contentRect: NSRect(origin: NSPoint(x: 60, y: 60), size: size), styleMask: [.borderless], backing: .buffered, defer: false)
        w.isReleasedWhenClosed = false
        w.level = NSWindow.Level(below.rawValue + level)
        w.isOpaque = false
        w.backgroundColor = .clear
        w.ignoresMouseEvents = true
        w.collectionBehavior = [.stationary, .ignoresCycle]
        w.contentView = view
        count += 1
        w.title = "check \(count)"
        w.setAccessibilityRole(.window)
        w.setAccessibilitySubrole(.standardWindow)
        return w
    }

    static func run(to folder: String) async {
        try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)
        let language: AppLanguage = CommandLine.arguments.contains("--english") ? .english : .hebrew
        let dark = CommandLine.arguments.contains("--dark")
        NSApp.setActivationPolicy(.accessory)
        NSApp.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)

        func model(_ set: (AppModel) -> Void = { _ in }) -> AppModel {
            let m = AppModel()
            m.settings.language = language
            AppLanguage.current = language
            m.settings.notchLook = "black"
            set(m)
            return m
        }
        func shot<V: View>(_ name: String, _ size: CGSize, inset: CGFloat = 30, wait: Double = 0.6, plain: Bool = false, tight: Bool = false, _ view: V) async {
            let whole = CGSize(width: size.width + inset * 2, height: size.height + inset * 2)
            let host = NSHostingView(rootView: view.frame(width: size.width, height: size.height).padding(tight ? 0 : inset)
                .environment(\.layoutDirection, AppLanguage.current.direction))
            host.safeAreaRegions = []
            let words = NSHostingView(rootView: ZStack {
                if plain { Color(nsColor: .windowBackgroundColor) } else {
                    LinearGradient(colors: [Color(hex: "#7FA6D9"), Color(hex: "#F2C9A0"), Color(hex: "#3F6B4F")], startPoint: .topLeading, endPoint: .bottomTrailing)
                    VStack(spacing: 14) { ForEach(0..<40, id: \.self) { _ in Text(verbatim: "The garden needs water on Sunday morning, and the tomatoes too").font(.system(size: 15)).foregroundStyle(.black.opacity(0.75)).fixedSize() } }
                }
            }.frame(width: whole.width, height: whole.height).clipped())
            let back = window(whole, level: 0, words), front = window(tight ? size : whole, level: 1, host)
            if tight { front.setFrameOrigin(NSPoint(x: back.frame.minX + inset, y: back.frame.minY + inset)) }
            back.orderFrontRegardless(); front.orderFrontRegardless()
            defer { back.close(); front.close() }
            try? await Task.sleep(for: .seconds(wait))
            buttons(of: front, in: name)
            let ids = [CGWindowID(back.windowNumber), CGWindowID(front.windowNumber)]
            guard let content = try? await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: false) else { return print("FAIL no capture") }
            let mine = ids.compactMap { id in content.windows.first { $0.windowID == id } }
            guard mine.count == 2, let display = content.displays.first(where: { $0.frame.intersects(mine[0].frame) }) else { return print("FAIL \(name): not found") }
            let c = SCStreamConfiguration()
            let f = mine[0].frame
            c.sourceRect = CGRect(x: f.minX - display.frame.minX, y: f.minY - display.frame.minY, width: f.width, height: f.height)
            c.width = Int(whole.width); c.height = Int(whole.height); c.showsCursor = false
            guard let image = try? await SCScreenshotManager.captureImage(contentFilter: SCContentFilter(display: display, including: mine), configuration: c) else { return print("FAIL \(name): not drawn") }
            try? NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: folder).appendingPathComponent(name + ".png"))
        }

        func waiting(_ risk: RiskLevel) -> ConfirmationRequest {
            risk == .dangerous
                ? .init(title: say("להריץ במסוף: rm -rf ~/Demo", "Run in Terminal: rm -rf ~/Demo"), detail: say("ב-Terminal", "in Terminal"), reasons: [say("מחיקת קבצים במסוף (rm)", "Deletes files in Terminal (rm)")], risk: .dangerous, source: .policy)
                : .init(title: say("שליחת הודעה לדנה", "Send a message to Dana"), detail: say("ההודעה תישלח מיד ואי אפשר לבטל", "It is sent at once and cannot be undone"), reasons: [], risk: .sensitive, source: .model)
        }
        let notch = NotchState()
        notch.notch = NotchSize(width: 185, height: 32, real: true)
        func island(_ m: AppModel) -> some View { NotchView(model: m, state: notch).inLanguage(of: m).frame(width: BubbleController.canvas.width, height: BubbleController.canvas.height) }
        if CommandLine.arguments.contains("--press") { return await press(model, waiting, island) }
        for look in ["black", "glass"] {
            for (n, risk) in [("approve", RiskLevel.sensitive), ("danger", .dangerous)] {
                await shot("notch-\(n)-\(look)", BubbleController.canvas, inset: 0, island(model { $0.settings.notchLook = look; $0.isRunning = true; $0.phase = .awaitingConfirmation; $0.pendingConfirmation = waiting(risk) }))
            }
        }
        await shot("notch-maybe", BubbleController.canvas, inset: 0, island(model { $0.pendingMaybe = say("תפתח את המצגת של מחר", "open tomorrow’s slides") }))
        await shot("notch-microphone", BubbleController.canvas, inset: 0, island(model { $0.micOffer = 47 }))
        await shot("notch-typing", BubbleController.canvas, inset: 0, island(model { $0.bubbleExpanded = true }))
        await shot("notch-draft", BubbleController.canvas, inset: 0, island(model { $0.bubbleExpanded = true; $0.draft = say("תפתח את המצגת", "open the slides") }))
        notch.near = true
        await shot("notch-offer", BubbleController.canvas, inset: 0, island(model()))
        notch.near = false
        await shot("notch-question", BubbleController.canvas, inset: 0, island(model { $0.isRunning = true; $0.pendingQuestion = "?" }))

        for page in SettingsView.Page.allCases {
            let m = model { m in
                m.memory.items = [MemoryItem(kind: .preference, text: say("מעדיף תשובות קצרות", "Prefers short answers")), MemoryItem(kind: .lesson, text: say("לבדוק את התאריך לפני שליחה", "Check the date before sending"))]
                m.memory.routines = [Routine(request: say("להשקות את הגינה", "water the garden"), steps: ["a", "b"], seconds: 4)]
                m.settings.contextNotes = [ContextNote(text: say("הדפדפן שלי הוא Safari", "My browser is Safari"))]
            }
            await shot("settings-\(page.rawValue)", SettingsView.size, inset: 0, wait: page == .brain ? 3 : 0.6, plain: true, SettingsView(model: m, page: page))
        }
        func entries(_ m: AppModel) {
            m.append(.init(kind: .user, text: say("תשלח לדנה את הסיכום", "Send Dana the summary")))
            m.append(.init(kind: .action, text: say("פותח את הדואר", "Opening Mail"), symbol: "envelope", success: true))
            m.append(.init(kind: .assistant, text: say("הסיכום מוכן. לשלוח?", "The summary is ready. Send it?")))
        }
        await shot("panel-empty", CGSize(width: 380, height: 460), PanelView(model: model()).inLanguage(of: model()))
        await shot("panel-approve", CGSize(width: 380, height: 520), PanelView(model: model { entries($0); $0.isRunning = true; $0.phase = .awaitingConfirmation; $0.pendingConfirmation = waiting(.sensitive) }).inLanguage(of: model()))
        await shot("panel-danger", CGSize(width: 380, height: 520), PanelView(model: model { entries($0); $0.isRunning = true; $0.phase = .awaitingConfirmation; $0.pendingConfirmation = waiting(.dangerous) }).inLanguage(of: model()))

        let overlay = OverlayModel()
        await shot("draw-bar", CGSize(width: 620, height: 60), DrawToolbar(model: overlay))
        for (n, phase) in [("offer", Updater.Phase.idle), ("part", .downloading(0.4)), ("failed", .failed(say("אין חיבור לרשת", "No connection")))] {
            await shot("update-\(n)", CGSize(width: UpdatePromptView.width, height: 110), UpdatePromptView(model: model(), version: "1.0.1", notes: say("מהיר יותר, ולומד ממך", "Faster, and learns from you"), moment: phase, later: {}, close: {}))
        }
        await shot("update-window", CGSize(width: UpdatePromptView.width, height: 92), tight: true, UpdatePromptView(model: model(), version: "1.0.1", notes: say("מהיר יותר, ולומד ממך", "Faster, and learns from you"), moment: .idle, later: {}, close: {}))
        for kind in [Permissions.Kind.screen, .control, .microphone] {
            await shot("permission-\(kind)", CGSize(width: 320, height: PermissionGuideView.height(kind)), PermissionGuideView(kind: kind, done: false, close: {}))
        }

        await press(model, waiting, island)
        for f in faults { print("FAIL", f) }
        print(faults.isEmpty ? "ok   every button has a name and room to hit" : "\(faults.count) faults")
    }

    // MARK: Buttons (read as VoiceOver reads them)

    private struct Control { let element: AXUIElement; let role, name: String; let size: CGSize
        func press() -> Bool { AXUIElementPerformAction(element, "AXPress" as CFString) == .success } }

    /// On the main thread, as Kitte's own windows have to be read.
    private static func controls(in title: String) -> [Control] {
        func get(_ e: AXUIElement, _ k: String) -> CFTypeRef? { var v: CFTypeRef?; return AXUIElementCopyAttributeValue(e, k as CFString, &v) == .success ? v : nil }
        func text(_ e: AXUIElement) -> String {
            if let own = ["AXDescription", "AXTitle"].compactMap({ get(e, $0) as? String }).first(where: { !$0.isEmpty }) { return own }
            // A row of a form: the words beside it.
            guard let words = get(e, "AXTitleUIElement") else { return "" }
            return ["AXValue", "AXTitle", "AXDescription"].compactMap { get(words as! AXUIElement, $0) as? String }.first { !$0.isEmpty } ?? ""
        }
        func inner(_ e: AXUIElement) -> String {
            for c in (get(e, "AXChildren") as? [AXUIElement]) ?? [] { if let v = get(c, "AXValue") as? String, !v.isEmpty { return v }; let t = text(c); if !t.isEmpty { return t }; let i = inner(c); if !i.isEmpty { return i } }
            return ""
        }
        var out: [Control] = []
        func walk(_ e: AXUIElement, _ depth: Int) {
            guard depth < 60 else { return }
            let role = get(e, "AXRole") as? String ?? ""
            if ["AXButton", "AXPopUpButton", "AXMenuButton", "AXCheckBox", "AXTextField", "AXTextArea"].contains(role) {
                var size = CGSize.zero
                if let v = get(e, "AXSize") { AXValueGetValue(v as! AXValue, .cgSize, &size) }
                let n = text(e)
                out.append(Control(element: e, role: role, name: n.isEmpty ? inner(e) : n, size: size))
            }
            for c in (get(e, "AXChildren") as? [AXUIElement]) ?? [] { walk(c, depth + 1) }
        }
        let app = AXUIElementCreateApplication(getpid())
        let windows = (get(app, "AXWindows") as? [AXUIElement] ?? []) + (get(app, "AXChildren") as? [AXUIElement] ?? [])
        if let w = windows.first(where: { get($0, "AXTitle") as? String == title }) { walk(w, 0) }
        return out
    }

    private static func buttons(of window: NSWindow, in place: String) {
        let all = controls(in: window.title)
        for c in all where min(c.size.width, c.size.height) > 6 { // (not the parts of a scroll bar)
            print("     \(place): \(c.role) \"\(c.name)\" \(Int(c.size.width))×\(Int(c.size.height))")
            if c.name.isEmpty { faults.append("\(place): a \(c.role) without a name") }
            if c.role == "AXButton", min(c.size.width, c.size.height) < 18 { faults.append("\(place): \"\(c.name)\" is only \(Int(c.size.width))×\(Int(c.size.height))") }
        }
        if all.isEmpty { print("     \(place): no controls read") }
    }

    /// The buttons that decide something do what they say.
    private static func press(_ model: (_ set: (AppModel) -> Void) -> AppModel, _ waiting: @escaping (RiskLevel) -> ConfirmationRequest, _ island: @escaping (AppModel) -> some View) async {
        func click(_ label: String, on m: AppModel, _ view: some View) async -> Bool {
            let host = NSHostingView(rootView: view)
            host.safeAreaRegions = []
            let w = window(CGSize(width: 640, height: 560), level: 1, host)
            w.orderFrontRegardless()
            defer { w.close() }
            try? await Task.sleep(for: .seconds(0.5))
            guard let target = controls(in: w.title).first(where: { $0.role == "AXButton" && $0.name.hasPrefix(label) }) else { return false }
            let ok = target.press()
            try? await Task.sleep(for: .seconds(0.2))
            return ok
        }
        func check(_ what: String, _ ok: Bool) { print(ok ? "ok  " : "FAIL", what); if !ok { faults.append(what) } }
        for (place, make) in [("notch", { (m: AppModel) in AnyView(island(m)) }), ("panel", { m in AnyView(PanelView(model: m).inLanguage(of: m)) })] {
            for (label, wanted) in [(say("אשר", "Approve"), ConfirmationDecision.approve), (say("דחה", "Deny"), .deny(reason: nil))] {
                let m = model { $0.isRunning = true; $0.settings.soundsEnabled = false; $0.sounds.enabled = false }
                let answer = Task { await m.confirm(waiting(.sensitive)) }
                try? await Task.sleep(for: .seconds(0.1))
                let pressed = await click(label, on: m, make(m))
                if m.pendingConfirmation != nil { m.resolveConfirmation(.deny(reason: "not pressed")) }
                check("\(place): \(label)", await answer.value == wanted && pressed)
            }
        }
        // Writing, from the place that shows itself: the box opens with the
        // cursor in it, what is written arrives, and Esc closes it.
        do {
            let m = model { $0.settings.soundsEnabled = false; $0.sounds.enabled = false }, near = NotchState()
            near.near = true
            let host = NSHostingView(rootView: NotchView(model: m, state: near).inLanguage(of: m))
            host.safeAreaRegions = []
            let w = window(BubbleController.canvas, level: 1, host, key: true)
            near.window = w
            w.orderFrontRegardless()
            defer { w.close() }
            try? await Task.sleep(for: .seconds(0.5))
            _ = controls(in: w.title).first { $0.name == say("כתוב ל-Kitte", "Write to Kitte") }?.press()
            try? await Task.sleep(for: .seconds(0.6))
            check("writing: opens", m.bubbleExpanded)
            let field = w.firstResponder as? NSTextView
            check("writing: the cursor is in it", field != nil)
            field?.insertText("abc", replacementRange: NSRange(location: NSNotFound, length: 0))
            try? await Task.sleep(for: .seconds(0.2))
            check("writing: the words arrive", m.draft == "abc")
            field?.doCommand(by: #selector(NSResponder.cancelOperation(_:)))
            try? await Task.sleep(for: .seconds(0.2))
            check("writing: Esc closes", !m.bubbleExpanded)
            // And from the keys, with nothing open before.
            near.near = false
            try? await Task.sleep(for: .seconds(0.6))
            m.setBubbleExpanded(true, focus: true)
            try? await Task.sleep(for: .seconds(0.6))
            check("writing: the cursor is in it from the keys too, after what was written", (w.firstResponder as? NSTextView)?.selectedRange() == NSRange(location: 3, length: 0))
        }
        let m = model { $0.pendingMaybe = "x" }
        _ = await click(say("לא", "No"), on: m, island(m))
        check("notch: \(say("לא", "No"))", m.pendingMaybe == nil)
        let quiet = model { $0.micOffer = 47 }
        _ = await click(say("לא", "No"), on: quiet, island(quiet))
        check("notch: a microphone left as it is", quiet.micOffer == nil)
        // (Stopping and going on themselves are in the tests: here, that the press arrives.)
        let paused = model { $0.isRunning = true; $0.isPaused = true }
        check("notch: \(say("המשך", "Continue"))", await click(say("המשך", "Continue"), on: paused, island(paused)))
        let running = model { $0.isRunning = true }
        let before = running.transcript.count
        _ = await click(say("עצור", "Stop"), on: running, island(running))
        check("notch: \(say("עצור", "Stop"))", running.transcript.count > before)
        let overlay = OverlayModel()
        overlay.userMarks = [Annotation(kind: .text, points: [.zero], text: "x", colorHex: "#FF2D95", byUser: true)]
        _ = await click(say("נקה", "Clear"), on: m, DrawToolbar(model: overlay))
        check("draw bar: \(say("נקה", "Clear"))", overlay.userMarks.isEmpty)
    }
}
#endif
