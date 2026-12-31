import AppKit
import os
import ApplicationServices
import CoreGraphics
import KitteKit

enum InputError: LocalizedError {
    case notTrusted
    case eventFailed
    /// macOS 27.3 and later: the user chose which apps Kitte may control.
    case appNotAllowed(String)
    /// The user took the mouse, or paused, in the middle of an action.
    case interrupted(String)

    var errorDescription: String? {
        switch self {
        case .notTrusted: return say("אין הרשאת נגישות (Accessibility). אשר את Kitte בהגדרות המערכת › פרטיות ואבטחה › נגישות.", "No Accessibility permission. Allow Kitte in System Settings › Privacy & Security › Accessibility.")
        case .appNotAllowed(let name): return say("macOS עוד לא מרשה ל-Kitte לשלוט ב-\(name). נפתחה בקשה: לאשר אותה ולבקש שוב. (Not sent. Only the user can allow this; do not work around it. Tell them in one sentence and stop.)", "macOS does not let Kitte control \(name) yet. A request opened: allow it and ask again. (Not sent. Only the user can allow this; do not work around it. Tell them in one sentence and stop.)")
        case .interrupted(let done): return "Stopped in the middle: the user took over or paused. \(done) Look at the screen before you go on."
        case .eventFailed: return say("יצירת אירוע קלט נכשלה.", "Could not create the input event.")
        }
    }
}

/// Mouse and keyboard through CGEvent (needs the Accessibility permission).
///
/// Every event is tagged with `marker` in `eventSourceUserData`, so the
/// activity monitor can tell the agent's input from the user's. The
/// controller tracks what it holds down and releases all of it on stop.
final class InputController: InputDriver {
    static let marker: Int64 = 0x4B49_5445 // "KITE"

    private let source = CGEventSource(stateID: .hidSystemState)
    private var heldKeys: [(code: UInt16, writes: String?)] = []
    private var leftButtonDown = false
    /// The right or middle button, while it is down.
    private var otherButtonDown: (up: CGEventType, button: CGMouseButton, at: CGPoint)?
    /// Where a drag set off: one that is stopped goes back there, so what it
    /// carries is not dropped on the way or at its end.
    private var dragStart: CGPoint?
    /// Everything was let go while an action was still being sent.
    private var interrupted = false
    /// Where the held button last was, for smooth strokes.
    private var strokeAt: CGPoint?
    private(set) var lastPostTime = Date.distantPast

    /// Pixels moved per scroll "click".
    var linesPerClick: Int32 = 3

    /// Put the user's mouse back where they left it after a click, scroll or
    /// drag, so the agent works with its own cursor and the user's stays put.
    var returnCursor = true
    /// Where the agent's pointer is (its last target), for cursor_position.
    private(set) var agentPoint: CGPoint?
    /// Where the user left the mouse, and where we last left it.
    private var userHome: CGPoint?
    private var lastLeftAt: CGPoint?

    var isTrusted: Bool { AXIsProcessTrusted() }

    static func userCursor() -> CGPoint {
        CGEvent(source: nil)?.location ?? .zero
    }

    func cursorLocation() -> CGPoint {
        returnCursor ? (agentPoint ?? Self.userCursor()) : Self.userCursor()
    }

    func resetAgentCursor() {
        agentPoint = nil
        userHome = nil
        lastLeftAt = nil
    }

    private var askedAbout: [String: Date] = [:]

    /// The app this input lands in must be one Kitte may control.
    private func checkApp(for op: InputOperation) throws {
        let point: CGPoint? = switch op {
        case .click(_, _, let p, _), .leftDown(let p), .scroll(_, _, let p, _), .drag(let p, _, _): p
        case .typeText, .paste, .key, .holdKey: nil
        case .move, .leftUp: nil
        }
        switch op {
        case .move, .leftUp: return
        default: break
        }
        let app = point.flatMap { WindowLookup.owner(at: $0) }.flatMap { NSRunningApplication(processIdentifier: $0) } ?? NSWorkspace.shared.frontmostApplication
        guard let app, let id = app.bundleIdentifier, id != Bundle.main.bundleIdentifier, !Permissions.mayControl(id) else { return }
        VoiceLog.write("control of an app is not allowed yet")
        if Date().timeIntervalSince(askedAbout[id] ?? .distantPast) > 20 {
            askedAbout[id] = Date()
            Permissions.requestControl(of: id)
        }
        throw InputError.appNotAllowed(app.localizedName ?? id)
    }

    func perform(_ op: InputOperation) async throws {
        guard isTrusted else { throw InputError.notTrusted }
        try checkApp(for: op)
        interrupted = false
        // If the real cursor is still where we left it, the user has not moved
        // it: keep the old home. Otherwise this is where the user is now.
        let real = Self.userCursor()
        if let last = lastLeftAt, hypot(real.x - last.x, real.y - last.y) < 2 {} else { userHome = real }
        var restore = false
        switch op {
        case .move(let p), .leftDown(let p): agentPoint = p
        case .leftUp(let p): agentPoint = p; restore = true
        case .click(_, _, let p, _), .scroll(_, _, let p, _): agentPoint = p; restore = true
        case .drag(_, let to, _): agentPoint = to; restore = true
        default: break
        }
        try await performUnchecked(op)
        if restore, returnCursor, !leftButtonDown, let home = userHome {
            try? await sleep(0.04)
            CGWarpMouseCursorPosition(home)
            CGAssociateMouseAndMouseCursorPosition(1)
        }
        lastLeftAt = Self.userCursor()
    }

    private func performUnchecked(_ op: InputOperation) async throws {
        switch op {
        case .move(let p):
            if leftButtonDown, let from = strokeAt {
                // Smooth in-between points, so apps that sample the pointer
                // (painting apps) draw a full line and not just its corners.
                let steps = max(1, min(40, Int(hypot(p.x - from.x, p.y - from.y) / 10)))
                for i in 1...steps {
                    let t = Double(i) / Double(steps)
                    try postMouse(.leftMouseDragged, at: CGPoint(x: from.x + (p.x - from.x) * t, y: from.y + (p.y - from.y) * t), button: .left)
                    try await sleep(0.004)
                    try checkInterrupted("The line was not finished.")
                }
            } else {
                try postMouse(leftButtonDown ? .leftMouseDragged : .mouseMoved, at: p, button: .left)
            }
            if leftButtonDown { strokeAt = p }

        case .click(let button, let count, let p, let mods):
            try postMouse(.mouseMoved, at: p, button: .left)
            try await sleep(0.03)
            let (down, up, cgButton) = Self.types(for: button)
            let flags = Self.flags(mods)
            for i in 1...max(1, count) {
                try postMouse(down, at: p, button: cgButton, clickState: i, flags: flags)
                if button == .left { leftButtonDown = true } else { otherButtonDown = (up, cgButton, p) }
                try await sleep(0.02)
                try checkInterrupted("The click may have gone through.")
                try postMouse(up, at: p, button: cgButton, clickState: i, flags: flags)
                if button == .left { leftButtonDown = false } else { otherButtonDown = nil }
                if i < count { try await sleep(0.05) }
            }

        case .drag(let a, let b, let mods):
            let flags = Self.flags(mods)
            try postMouse(.mouseMoved, at: a, button: .left)
            try await sleep(0.05)
            try postMouse(.leftMouseDown, at: a, button: .left, flags: flags)
            leftButtonDown = true
            dragStart = a
            defer { if leftButtonDown { letGoOfLeftButton() }; dragStart = nil }
            let steps = quick ? 12 : 20
            for i in 1...steps {
                let t = Double(i) / Double(steps)
                let p = CGPoint(x: a.x + (b.x - a.x) * t, y: a.y + (b.y - a.y) * t)
                try postMouse(.leftMouseDragged, at: p, button: .left, flags: flags)
                try await sleep(0.012)
                try checkInterrupted("The drag was taken back.")
            }
            try await sleep(0.05)
            try checkInterrupted("The drag was taken back.")
            try postMouse(.leftMouseUp, at: b, button: .left, flags: flags)
            leftButtonDown = false

        case .leftDown(let p):
            // Get there first with the button up, so nothing is drawn or
            // dragged on the way from the last point.
            try postMouse(.mouseMoved, at: p, button: .left)
            try await sleep(0.02)
            try checkInterrupted("Nothing was pressed.")
            try postMouse(.leftMouseDown, at: p, button: .left)
            leftButtonDown = true
            strokeAt = p

        case .leftUp(let p):
            if leftButtonDown { try postMouse(.leftMouseDragged, at: p, button: .left) }
            try postMouse(.leftMouseUp, at: p, button: .left)
            leftButtonDown = false
            strokeAt = nil

        case .scroll(let dir, let amount, let p, let mods):
            try postMouse(.mouseMoved, at: p, button: .left)
            try await sleep(0.03)
            let dy: Int32 = dir == .up ? linesPerClick : dir == .down ? -linesPerClick : 0
            let dx: Int32 = dir == .left ? linesPerClick : dir == .right ? -linesPerClick : 0
            for _ in 0..<max(1, amount) {
                guard let e = CGEvent(scrollWheelEvent2Source: source, units: .line, wheelCount: 2, wheel1: dy, wheel2: dx, wheel3: 0) else {
                    throw InputError.eventFailed
                }
                e.flags = Self.flags(mods)
                post(e)
                try await sleep(0.03)
            }

        case .typeText(let text):
            try await type(text)

        case .paste(let text):
            try await paste(text)

        case .key(let combo, let rep):
            for _ in 0..<max(1, rep) {
                // Its own ⌘V is for what the user has on the clipboard, not for
                // the text Kitte has just pasted.
                if borrowed != nil, combo.modifiers.contains(.command), combo.keyCode == 0x09 {
                    try await sleep(0.4)
                    returnClipboard()
                }
                try await press(combo)
                try await sleep(0.03)
            }

        case .holdKey(let combo, let duration):
            let mods = combo.modifiers.keyCodes
            let flags = Self.flags(combo.modifiers)
            for code in mods { try key(code, down: true, flags: flags) }
            if let code = combo.keyCode { try key(code, down: true, flags: flags, writes: combo.character) }
            defer { letGo() }
            try await Task.sleep(nanoseconds: UInt64(duration * 1_000_000_000))
        }
    }

    /// Releases everything this controller pressed (used on stop and pause).
    func releaseAll() {
        interrupted = true
        letGo()
    }

    private func checkInterrupted(_ done: @autoclosure () -> String) throws {
        try Task.checkCancellation()
        if interrupted { throw InputError.interrupted(done()) }
    }

    private func letGoOfLeftButton() {
        if let back = dragStart {
            try? postMouse(.leftMouseDragged, at: back, button: .left)
            try? postMouse(.leftMouseUp, at: back, button: .left)
        } else {
            try? postMouse(.leftMouseUp, at: strokeAt ?? agentPoint ?? Self.userCursor(), button: .left)
        }
        leftButtonDown = false
        strokeAt = nil
    }

    private func letGo() {
        if leftButtonDown { letGoOfLeftButton() }
        if let held = otherButtonDown {
            try? postMouse(held.up, at: held.at, button: held.button)
            otherButtonDown = nil
        }
        for (code, writes) in heldKeys.reversed() {
            if let e = CGEvent(keyboardEventSource: source, virtualKey: code, keyDown: false) {
                e.flags = []
                Self.set(writes, on: e)
                post(e)
            }
        }
        heldKeys.removeAll()
    }

    // MARK: Keyboard

    private func press(_ combo: KeyCombo) async throws {
        let flags = Self.flags(combo.modifiers)
        let mods = combo.modifiers.keyCodes
        for code in mods { try key(code, down: true, flags: flags) }
        if let code = combo.keyCode {
            try key(code, down: true, flags: flags, writes: combo.character)
            try await sleep(0.015)
            try key(code, down: false, flags: flags, writes: combo.character)
        }
        for code in mods.reversed() { try key(code, down: false, flags: []) }
    }

    /// What the user had on the clipboard, while Kitte borrows it.
    private var borrowed: (items: [NSPasteboardItem], change: Int)?
    private var giveBack: Task<Void, Never>?

    private let board: NSPasteboard

    init(board: NSPasteboard = .general) { self.board = board }

    /// One ⌘V, and the user's clipboard is put back right after.
    private func paste(_ text: String) async throws {
        // Copied on the iPhone: reading it here can take seconds.
        if borrowed == nil, !text.contains(where: \.isNewline), board.types?.contains(.init("com.apple.is-remote-clipboard")) == true { return try await type(text) }
        var kept: [NSPasteboardItem]?
        if borrowed == nil || borrowed?.change != board.changeCount {
            // A program that does not answer for what was copied in it would hold up all of Kitte.
            let several = text.contains(where: \.isNewline)
            let read = await Self.contents(of: board.name, within: several ? 4 : 1)
            if read == nil, !several { return try await type(text) }
            kept = (read ?? []).map { one in
                let item = NSPasteboardItem()
                for (type, data) in one { item.setData(data, forType: type) }
                return item
            }
        }
        borrowClipboard(for: text, kept: kept)
        defer {
            giveBack = Task { [weak self] in
                // Slow apps (web pages) read it a moment after the key.
                try? await Task.sleep(nanoseconds: 1_500_000_000)
                if !Task.isCancelled { self?.returnClipboard() }
            }
        }
        try await press(KeyCombo(modifiers: .command, keyCode: 0x09, keyName: "v"))
    }

    /// All that is on a clipboard, read beside the main thread. Nil: it took too long.
    nonisolated static func contents(of name: NSPasteboard.Name, within seconds: Double) async -> [[(NSPasteboard.PasteboardType, Data)]]? {
        await withCheckedContinuation { waiter in
            let answered = OSAllocatedUnfairLock(initialState: false)
            @Sendable func answer(_ found: [[(NSPasteboard.PasteboardType, Data)]]?) {
                if answered.withLock({ was in defer { was = true }; return !was }) { waiter.resume(returning: found) }
            }
            DispatchQueue.global(qos: .userInitiated).async {
                answer((NSPasteboard(name: name).pasteboardItems ?? []).map { item in item.types.compactMap { t in item.data(forType: t).map { (t, $0) } } })
            }
            DispatchQueue.global(qos: .userInitiated).asyncAfter(deadline: .now() + seconds) { answer(nil) }
        }
    }

    func borrowClipboard(for text: String, kept: [NSPasteboardItem]? = nil) {
        giveBack?.cancel()
        if borrowed == nil || borrowed?.change != board.changeCount {
            let items = kept ?? (board.pasteboardItems ?? []).map { item in
                let copy = NSPasteboardItem()
                for type in item.types { if let data = item.data(forType: type) { copy.setData(data, forType: type) } }
                return copy
            }
            borrowed = (items, 0)
        }
        board.clearContents()
        let mine = NSPasteboardItem()
        mine.setString(text, forType: .string)
        // Clipboard managers keep nothing marked so.
        for mark in ["org.nspasteboard.TransientType", "org.nspasteboard.ConcealedType"] { mine.setData(Data(), forType: .init(mark)) }
        board.writeObjects([mine])
        borrowed?.change = board.changeCount
    }

    /// Also when Kitte quits in the middle.
    func returnClipboard() {
        giveBack?.cancel()
        guard let was = borrowed else { return }
        borrowed = nil
        guard board.changeCount == was.change else { return } // the user copied something meanwhile
        board.clearContents()
        if !was.items.isEmpty { board.writeObjects(was.items) }
    }

    /// The character the key comes with, the same going down and coming up.
    private static func set(_ writes: String?, on e: CGEvent) {
        guard let writes else { return }
        let u = Array(writes.utf16)
        e.keyboardSetUnicodeString(stringLength: u.count, unicodeString: u)
    }

    private func key(_ code: UInt16, down: Bool, flags: CGEventFlags, writes: String? = nil) throws {
        guard let e = CGEvent(keyboardEventSource: source, virtualKey: code, keyDown: down) else { throw InputError.eventFailed }
        e.flags = flags
        Self.set(writes, on: e)
        post(e)
        if down {
            if !heldKeys.contains(where: { $0.code == code }) { heldKeys.append((code, writes)) }
        } else {
            heldKeys.removeAll { $0.code == code }
        }
    }

    /// Along with a talk: as quick as the apps can take it.
    var quick = false

    /// Types literal text as Unicode, independent of the active keyboard
    /// layout (Hebrew and English both work). Newlines and tabs are real keys.
    /// A pace the eye can follow (as if written), but never more than about
    /// 1.2 s for the whole text (along with a talk half a second).
    nonisolated static func charDelay(count: Int, quick: Bool = false) -> Double {
        max(0.008, min(quick ? 0.018 : 0.03, (quick ? 0.5 : 1.2) / Double(max(count, 1))))
    }

    private func type(_ text: String) async throws {
        // One character per event: many apps (Calculator, games, terminals)
        // read only the first character of a multi-character event. Very
        // long text goes in chunks of 20 to stay fast.
        let unitsPerEvent = text.count <= 200 ? 1 : 20
        var buffer: [[UniChar]] = []
        var sent = 0
        func check() throws { try checkInterrupted("\(sent) of \(text.count) characters were typed.") }
        func flush() async throws {
            guard !buffer.isEmpty else { return }
            var i = 0
            while i < buffer.count {
                let chunk = Array(buffer[i..<min(i + unitsPerEvent, buffer.count)].joined())
                guard let down = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: true),
                      let up = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: false) else { throw InputError.eventFailed }
                chunk.withUnsafeBufferPointer { ptr in
                    down.keyboardSetUnicodeString(stringLength: chunk.count, unicodeString: ptr.baseAddress)
                    up.keyboardSetUnicodeString(stringLength: chunk.count, unicodeString: ptr.baseAddress)
                }
                down.flags = []
                up.flags = []
                post(down)
                post(up)
                sent += min(unitsPerEvent, buffer.count - i)
                i += unitsPerEvent
                try await sleep(unitsPerEvent == 1 ? Self.charDelay(count: text.count, quick: quick) : 0.012)
                try check()
            }
            buffer.removeAll()
        }
        for ch in text {
            try Task.checkCancellation()
            if ch == "\n" || ch == "\r\n" {
                try await flush()
                try await press(KeyCombo(modifiers: [], keyCode: 0x24, keyName: "return"))
                sent += 1
                try check()
            } else if ch == "\t" {
                try await flush()
                try await press(KeyCombo(modifiers: [], keyCode: 0x30, keyName: "tab"))
                sent += 1
                try check()
            } else {
                buffer.append(Array(String(ch).utf16))
            }
        }
        try await flush()
    }

    // MARK: Mouse

    private func postMouse(_ type: CGEventType, at p: CGPoint, button: CGMouseButton, clickState: Int = 1, flags: CGEventFlags = []) throws {
        guard let e = CGEvent(mouseEventSource: source, mouseType: type, mouseCursorPosition: p, mouseButton: button) else {
            throw InputError.eventFailed
        }
        e.setIntegerValueField(.mouseEventClickState, value: Int64(clickState))
        if !flags.isEmpty { e.flags = flags }
        post(e)
    }

    private func post(_ e: CGEvent) {
        e.setIntegerValueField(.eventSourceUserData, value: Self.marker)
        e.post(tap: .cghidEventTap)
        lastPostTime = Date()
    }

    private func sleep(_ seconds: Double) async throws {
        try await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
    }

    static func types(for button: MouseButton) -> (CGEventType, CGEventType, CGMouseButton) {
        switch button {
        case .left: return (.leftMouseDown, .leftMouseUp, .left)
        case .right: return (.rightMouseDown, .rightMouseUp, .right)
        case .middle: return (.otherMouseDown, .otherMouseUp, .center)
        }
    }

    static func flags(_ m: Modifiers) -> CGEventFlags {
        var f: CGEventFlags = []
        if m.contains(.command) { f.insert(.maskCommand) }
        if m.contains(.shift) { f.insert(.maskShift) }
        if m.contains(.option) { f.insert(.maskAlternate) }
        if m.contains(.control) { f.insert(.maskControl) }
        if m.contains(.function) { f.insert(.maskSecondaryFn) }
        return f
    }
}

/// Shows actions without performing them ("dry run" in Settings).
/// Dry run: logs actions instead of posting events. Keeps a virtual cursor so
/// cursor_position agrees with the moves the model made.
final class DryRunInput: InputDriver {
    private(set) var log: [InputOperation] = []
    private var virtualCursor: CGPoint?

    func perform(_ op: InputOperation) async throws {
        log.append(op)
        switch op {
        case .move(let p), .leftDown(let p), .leftUp(let p): virtualCursor = p
        case .click(_, _, let p, _), .scroll(_, _, let p, _): virtualCursor = p
        case .drag(_, let to, _): virtualCursor = to
        default: break
        }
    }

    func cursorLocation() -> CGPoint { virtualCursor ?? CGEvent(source: nil)?.location ?? .zero }
    func releaseAll() {}
    func reset() { virtualCursor = nil; log = [] }
}
