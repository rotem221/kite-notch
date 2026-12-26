#if KITTE_TEST_HOOKS
import AppKit
import KitteKit
import SwiftUI

private final class AlwaysKey: NSWindow {
    override var isKeyWindow: Bool { true }
}

/// Checks that need the real macOS but nothing of the user's: a clipboard of
/// its own, and windows of a test app that are never shown or brought forward.
enum QuietChecks {
    /// `--clipboard-check`: what was copied comes back whole.
    static func clipboard() async {
        func check(_ name: String, _ ok: Bool) { print(ok ? "ok  " : "FAIL", name) }
        let board = NSPasteboard(name: .init("app.kitenotch.check.\(ProcessInfo.processInfo.processIdentifier)"))
        defer { board.releaseGlobally() }
        let input = InputController(board: board)
        func put(_ items: [[NSPasteboard.PasteboardType: Data]]) {
            board.clearContents()
            board.writeObjects(items.map { one in
                let item = NSPasteboardItem()
                for (type, data) in one { item.setData(data, forType: type) }
                return item
            })
        }
        func read() -> [[NSPasteboard.PasteboardType: Data]] {
            (board.pasteboardItems ?? []).map { item in Dictionary(uniqueKeysWithValues: item.types.compactMap { t in item.data(forType: t).map { (t, $0) } }) }
        }
        let rich: [[NSPasteboard.PasteboardType: Data]] = [
            [.string: Data("עגבניות".utf8), .rtf: Data("{\\rtf1 tomatoes}".utf8), .html: Data("<b>tomatoes</b>".utf8)],
            [.string: Data("מלפפונים".utf8)],
        ]
        put(rich)
        let before = read()
        print("     kinds before", before.map { $0.keys.map(\.rawValue).sorted() })
        input.borrowClipboard(for: "שורה\nועוד שורה")
        check("the new text is there while it is pasted", board.string(forType: .string) == "שורה\nועוד שורה")
        input.returnClipboard()
        check("two copied items with all their kinds come back", read() == before)

        input.borrowClipboard(for: "one"); input.borrowClipboard(for: "two")
        check("a second paste right after the first", board.string(forType: .string) == "two")
        input.returnClipboard()
        check("and the user's own text comes back, not the first paste", read() == before)
        print("     kinds after ", read().map { $0.keys.map(\.rawValue).sorted() })

        input.borrowClipboard(for: "one")
        put([[.string: Data("copied meanwhile".utf8)]])
        input.returnClipboard()
        check("what the user copied meanwhile stays", board.string(forType: .string) == "copied meanwhile")

        input.borrowClipboard(for: "one")
        put([[.string: Data("copied between".utf8)]])
        input.borrowClipboard(for: "two"); input.returnClipboard()
        check("copied between two pastes: that comes back", board.string(forType: .string) == "copied between")

        board.clearContents()
        input.borrowClipboard(for: "one"); input.returnClipboard()
        check("an empty clipboard is empty again", (board.pasteboardItems ?? []).isEmpty)

        let picture = Data(repeating: 7, count: 60_000_000)
        put([[.tiff: picture]])
        let t = Date()
        input.borrowClipboard(for: "one")
        let borrowed = Date().timeIntervalSince(t)
        input.returnClipboard()
        check(String(format: "a 60 MB picture comes back (%.2f s before the paste, %.2f s in all)", borrowed, Date().timeIntervalSince(t)), board.data(forType: .tiff) == picture)
    }

    /// `--selection-check <pid>`: the marked text in each window of a test app.
    static func selection(of pid: pid_t) {
        guard AXIsProcessTrusted() else { print("no Accessibility here"); return }
        func walk(_ e: AXUIElement, _ depth: Int) {
            let role = AXElementReader.string(e, kAXRoleAttribute) ?? ""
            if ["AXTextArea", "AXTextField", "AXWebArea", "AXSecureTextField"].contains(role) {
                let t = Date(), s = AXElementReader.selection(e)
                print(role, AXElementReader.string(e, kAXSubroleAttribute) ?? "-", s.map { "editable \($0.editable) \($0.text.count) letters: \($0.text.prefix(60).replacingOccurrences(of: "\n", with: "⏎"))" } ?? "nothing", "| own: \((AXElementReader.attr(e, kAXSelectedTextAttribute) as? String)?.count ?? -1)", "focused: \(AXElementReader.bool(e, kAXFocusedAttribute) ?? false)", String(format: "%.0f ms", Date().timeIntervalSince(t) * 1000))
            }
            if depth < 14 { AXElementReader.children(e).forEach { walk($0, depth + 1) } }
        }
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, 1)
        for w in (AXElementReader.attr(app, kAXWindowsAttribute) as? [AXUIElement]) ?? [] { print("WINDOW", AXElementReader.string(w, kAXTitleAttribute) ?? ""); walk(w, 0) }
    }

    /// `--choose-check`: a new listening shortcut, chosen in the real row in a
    /// window below the wallpaper. The keys are sent only inside this process.
    static func choose() async {
        func check(_ name: String, _ ok: Bool) { print(ok ? "ok  " : "FAIL", name) }
        let model = AppModel()
        var changes = 0
        model.shortcutsChanged = { changes += 1 }
        let host = NSHostingView(rootView: Form { ListenShortcutRow(model: model) }.formStyle(.grouped).frame(width: 460, height: 160))
        var spot = NSPoint.zero
        let window = AlwaysKey(contentRect: NSRect(x: 60, y: 60, width: 460, height: 160), styleMask: [.titled], backing: .buffered, defer: false)
        window.contentView = host
        window.level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopWindow)) - 10)
        window.ignoresMouseEvents = true
        window.orderBack(nil)
        func pause() async { try? await Task.sleep(nanoseconds: 400_000_000) }
        func press() async {
            for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
                window.sendEvent(NSEvent.mouseEvent(with: type, location: spot, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!)
                try? await Task.sleep(nanoseconds: 60_000_000)
            }
            await pause()
        }
        func key(_ code: UInt16, _ flags: NSEvent.ModifierFlags) async {
            NSApp.postEvent(NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags, timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber, context: nil, characters: "x", charactersIgnoringModifiers: "x", isARepeat: false, keyCode: code)!, atStart: false)
            await pause()
        }
        func picture(_ name: String) {
            guard let dir = ProcessInfo.processInfo.environment["KITTE_DATA"], let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { return }
            host.cacheDisplay(in: host.bounds, to: rep)
            try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: dir).appendingPathComponent(name + ".png"))
        }
        await pause()
        let first = model.settings.listenShortcut
        // Where the button is: the first place at the end of the row that answers.
        for y in stride(from: 150.0, to: 10, by: -8) where !model.choosingShortcut { spot = NSPoint(x: 410, y: y); await press() }
        picture("choosing")
        check("choosing lets go of the shortcuts", model.choosingShortcut && changes == 1)
        await key(38, [])
        check("a letter alone is refused, and it goes on waiting", model.settings.listenShortcut == first && model.choosingShortcut)
        picture("refused")
        await key(40, [.control, .option])
        check("the shortcut of writing is refused", model.settings.listenShortcut == first && model.choosingShortcut)
        picture("taken")
        await key(38, [.control, .option])
        check("⌃⌥J is taken: \(model.settings.listenShortcut.title)", model.settings.listenShortcut == KeyShortcut(38, [.control, .option]) && !model.choosingShortcut)
        await press(); await key(53, [])
        check("Esc leaves it as it was", model.settings.listenShortcut == KeyShortcut(38, [.control, .option]) && !model.choosingShortcut)
        await press(); await press()
        check("a second click leaves it as it was", !model.choosingShortcut && model.settings.listenShortcut == KeyShortcut(38, [.control, .option]))
        await press()
        window.contentView = NSView(); await pause()
        check("closing Settings while choosing gives the shortcuts back", !model.choosingShortcut)
        print("     shortcuts registered anew \(changes) times")
    }

    /// `--island-check`: Kitte acts under its own island, below the wallpaper. It stays
    /// in sight the whole time, and only its clicks pass. Nothing is pressed.
    static func island() async {
        func check(_ name: String, _ ok: Bool) { print(ok ? "ok  " : "FAIL", name) }
        let model = AppModel(), bubble = BubbleController(model: model)
        bubble.panel.level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopWindow)) - 10)
        model.bubbleLine = "Working"
        bubble.show(restoring: false)
        try? await Task.sleep(for: .seconds(1))
        guard let r = bubble.pillQuartzFrame(), !r.isEmpty else { return check("the island is there", false) }
        check("the message is there too", r.height > 50)
        var faintest = 1.0, takes = false
        for n in 0..<40 {
            if n % 8 == 0, n < 24 { bubble.avoid(CGPoint(x: r.midX, y: r.maxY - 8)) }
            faintest = min(faintest, bubble.panel.alphaValue)
            if n < 24 { takes = takes || !bubble.panel.ignoresMouseEvents }
            try? await Task.sleep(for: .milliseconds(100))
        }
        check("three clicks under it, and it never went away (\(faintest))", faintest == 1)
        check("the clicks pass through it", !takes)
        bubble.avoid(CGPoint(x: r.midX, y: r.maxY - 8))
        model.pendingQuestion = "?"
        check("a question takes clicks at once", bubble.asideUntil < Date())
    }

    /// `--tour-check`: the guide, asked for and moved in by words, in a window
    /// too clear to be seen. Nothing is sent and nothing is seen.
    static func tour() async {
        func check(_ name: String, _ ok: Bool) { print(ok ? "ok  " : "FAIL", name) }
        func wait(_ s: Double) async { try? await Task.sleep(for: .seconds(s)) }
        let model = AppModel(), tour = Tour.shared, front = NSWorkspace.shared.frontmostApplication?.processIdentifier
        tour.behind = true
        var n = 0
        func picture() {
            guard let dir = ProcessInfo.processInfo.environment["KITTE_DATA"], let view = tour.testWindow?.contentView, let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return }
            view.cacheDisplay(in: view.bounds, to: rep)
            n += 1
            try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: dir).appendingPathComponent(String(format: "tour-%02d.png", n)))
        }
        let t = Date()
        model.handleUserText("מה אתה יודע לעשות?")
        check(String(format: "opens at once (%.0f ms), from the first example", Date().timeIntervalSince(t) * 1000), tour.isOpen && tour.testPage == .talk)
        for _ in 0..<5 { picture(); await wait(0.08) }
        await wait(1)
        model.handleUserText("הבא")
        check("next", tour.testPage == .text)
        for _ in 0..<5 { picture(); await wait(0.07) }
        model.handleUserText("תחזור")
        check("back", tour.testPage == .talk)
        await wait(Ability.talk.scene.seconds - 1)
        check("stays until the example ends", tour.testPage == .talk)
        await wait(2)
        check("goes on by itself", tour.testPage == .text)
        func look() -> Data? {
            guard let view = tour.testWindow?.contentView, let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return nil }
            view.cacheDisplay(in: view.bounds, to: rep)
            return rep.tiffRepresentation
        }
        let one = look(); await wait(0.5); let two = look()
        check("and goes on moving", one != nil && one != two)
        check("the keyboard stays with the app in front", NSWorkspace.shared.frontmostApplication?.processIdentifier == front && tour.testWindow?.isKeyWindow == false)
        var use = rusage(); getrusage(RUSAGE_SELF, &use)
        let before = Double(use.ru_utime.tv_sec + use.ru_stime.tv_sec) + Double(use.ru_utime.tv_usec + use.ru_stime.tv_usec) / 1e6
        await wait(4)
        getrusage(RUSAGE_SELF, &use)
        print(String(format: "     work while it plays: %.0f%% of one core", (Double(use.ru_utime.tv_sec + use.ru_stime.tv_sec) + Double(use.ru_utime.tv_usec + use.ru_stime.tv_usec) / 1e6 - before) / 4 * 100))
        model.handleUserText("give me a tour of approvals")
        check("one subject alone", tour.isOpen && tour.testPage == .approve)
        await wait(0.6); picture()
        model.handleUserText("די תודה")
        check("closes", !tour.isOpen)
        await wait(0.5)
        check("no window is left", !NSApp.windows.contains { $0.isVisible && $0 is NSPanel })
    }

    /// `--tour-film DIR`: the whole guide as it plays by itself, frame by frame.
    static func tourFilm(to folder: String) async {
        let model = AppModel(), tour = Tour.shared, fps = 10.0
        model.settings.language = CommandLine.arguments.contains("--english") ? .english : .hebrew
        tour.behind = true
        try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)
        model.openGuide()
        let began = Date(), length = Ability.allCases.reduce(1.2) { $0 + $1.scene.seconds + 0.3 }
        var n = 0, line = ""
        while Date().timeIntervalSince(began) < length {
            let next = "\(tour.testPage) seen:\(tour.testWindow?.occlusionState.contains(.visible) == true)"
            if next != line { print(String(format: "%.1f", Date().timeIntervalSince(began)), next); fflush(stdout); line = next }
            if let view = tour.testWindow?.contentView, let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) {
                view.cacheDisplay(in: view.bounds, to: rep)
                let file = URL(fileURLWithPath: folder).appendingPathComponent(String(format: "%04d.png", n))
                if let picture = rep.cgImage {
                    DispatchQueue.global().async { try? NSBitmapImageRep(cgImage: picture).representation(using: .png, properties: [:])?.write(to: file) }
                }
            }
            n += 1
            let wait = Double(n) / fps - Date().timeIntervalSince(began)
            // Always a pause, so the guide has time to draw itself.
            if wait <= 0 { n = Int(Date().timeIntervalSince(began) * fps) + 1 }
            try? await Task.sleep(for: .seconds(max(wait, 0.03)))
        }
    }

    /// `--teach-check`: made-up keys, noted as in a demonstration. No name of
    /// an app of the user's is printed.
    static func teach() {
        func key(_ code: UInt16, _ text: String, _ flags: NSEvent.ModifierFlags = []) -> NSEvent {
            NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags, timestamp: 0, windowNumber: 0, context: nil, characters: text, charactersIgnoringModifiers: text, isARepeat: false, keyCode: code)!
        }
        func lines(_ t: Teacher) -> [String] { t.demo.described.split(separator: "\n").map(String.init).filter { !$0.hasPrefix("In ") } }
        let t = Teacher(topic: "דוח")
        t.isPrivate = { _ in false }
        t.check("השקיהה".map { key(4, String($0)) } + [key(51, "\u{7F}"), key(36, "\r"), key(8, "ב", .command), key(1, "s", [.command, .shift]), key(48, "\t"), key(48, "\t")])
        t.check("4111111111111111".map { key(18, String($0)) } + [key(53, "\u{1B}"), key(125, "\u{F701}"), key(125, "\u{F701}")])
        print(lines(t).joined(separator: "\n"))
        let hidden = Teacher(topic: "x"); hidden.isPrivate = { _ in true }
        hidden.check("not-a-real-one".map { key(0, String($0)) })
        print("private:", lines(hidden))
        let long = Teacher(topic: "x"); long.isPrivate = { _ in false }
        var full = 0; long.onFull = { full += 1 }
        let many = (0..<1000).map { $0 % 2 == 0 ? key(0, "a") : key(48, "\t") }
        let at = Date(); long.check(many)
        print(String(format: "1000 keys: %.2f ms each, %d steps, full: %@", Date().timeIntervalSince(at), long.demo.steps.count, full > 0 ? "yes" : "no"))
    }
}
#endif
