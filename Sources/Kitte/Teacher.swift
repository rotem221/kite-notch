import AppKit
import Carbon.HIToolbox
import KitteKit

/// "תראה איך אני עושה את זה": notes what the user does (which app, which
/// button, which keys) until they say they are done. Kitte itself writes none of
/// it down; the lesson goes to the brain like any request. Nothing from
/// password fields or from apps Kitte never looks at. Nothing here runs
/// when the user is not showing something.
final class Teacher {
    private(set) var demo: Demonstration
    private(set) var pictures: [ImagePayload] = []
    /// Too long, or too many steps.
    var onFull: (() -> Void)?
    /// Not to be noted: a password field, a blocked app.
    var isPrivate: ((NSRunningApplication?) -> Bool)?
    var picture: ((CGPoint) async -> ImagePayload?)?

    private var monitor: Any?
    private var observer: NSObjectProtocol?
    private var timer: Timer?
    private var naming: [Task<Void, Never>] = []
    private var down: (step: Int, at: CGPoint)?

    init(topic: String) { demo = Demonstration(topic: topic) }

    func setTopic(_ topic: String) { if !topic.isEmpty { demo.topic = topic } }

    func start() {
        let mask: NSEvent.EventTypeMask = [.leftMouseDown, .leftMouseUp, .rightMouseDown, .keyDown, .scrollWheel]
        monitor = NSEvent.addGlobalMonitorForEvents(matching: mask) { [weak self] event in
            MainActor.assumeIsolated { self?.note(event) }
        }
        observer = NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [weak self] n in
            let app = n.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            MainActor.assumeIsolated {
                guard let self, let app, app.processIdentifier != ProcessInfo.processInfo.processIdentifier, let name = app.localizedName else { return }
                self.add(.app(name), app: name)
            }
        }
        timer = Timer.scheduledTimer(withTimeInterval: Demonstration.maxMinutes * 60, repeats: false) { [weak self] _ in
            MainActor.assumeIsolated { self?.onFull?() }
        }
        if let name = NSWorkspace.shared.frontmostApplication?.localizedName { add(.app(name), app: name) }
    }

    func stop() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        if let observer { NSWorkspace.shared.notificationCenter.removeObserver(observer) }
        timer?.invalidate()
        monitor = nil
        observer = nil
        timer = nil
    }

    /// The names of the last controls may still be on their way.
    /// One that does not come (macOS did not answer) is left out.
    func settle() async {
        let names = naming
        var here = false
        Task { for t in names { await t.value }; here = true }
        let limit = Date().addingTimeInterval(3)
        while !here, Date() < limit { try? await Task.sleep(for: .milliseconds(30)) }
    }

    func said(_ text: String) { demo.add(.said(text)) }

    @discardableResult
    private func add(_ act: Demonstration.Act, app: String? = nil, window: String? = nil) -> Int {
        let step = demo.add(act, app: app, window: window)
        if demo.isFull { onFull?() }
        return step
    }

    private func note(_ event: NSEvent) {
        if let cg = event.cgEvent, cg.getIntegerValueField(.eventSourceUserData) == InputController.marker { return }
        let front = NSWorkspace.shared.frontmostApplication
        // A click belongs to the window under it: its app may not be in front yet.
        var app = front
        if [.leftMouseDown, .rightMouseDown].contains(event.type), let at = event.cgEvent?.location, let pid = WindowLookup.owner(at: at),
           let under = NSRunningApplication(processIdentifier: pid), under.activationPolicy == .regular { app = under }
        if IsSecureEventInputEnabled() || isPrivate?(app) == true { demo.add(.hidden); return }
        let title = app?.localizedName
        switch event.type {
        case .leftMouseDown, .rightMouseDown:
            let at = event.cgEvent?.location ?? InputController.userCursor()
            let step = add(event.type == .rightMouseDown ? .rightClick : .click(count: event.clickCount), app: title)
            if event.type == .leftMouseDown { down = (step, at) }
            if event.clickCount <= 1 { name(step, at: at, pid: app?.processIdentifier) }
        case .leftMouseUp:
            let at = event.cgEvent?.location ?? InputController.userCursor()
            if let d = down, hypot(at.x - d.at.x, at.y - d.at.y) > 12 { demo.turnToDrag(d.step) }
            down = nil
        case .scrollWheel:
            guard event.momentumPhase.isEmpty else { return }
            let dy = event.scrollingDeltaY, dx = event.scrollingDeltaX
            guard max(abs(dy), abs(dx)) >= 1 else { return }
            add(.scroll(abs(dy) >= abs(dx) ? (dy > 0 ? "up" : "down") : "sideways"), app: title)
        case .keyDown:
            key(event, app: title)
        default: break
        }
    }

    private func key(_ event: NSEvent, app: String?) {
        let mods = event.modifierFlags.intersection([.command, .control, .option, .shift])
        let named: [Int: String] = [kVK_Return: "return", kVK_ANSI_KeypadEnter: "return", kVK_Tab: "tab", kVK_Escape: "escape", kVK_Delete: "delete", kVK_ForwardDelete: "forward delete",
                                    kVK_LeftArrow: "left arrow", kVK_RightArrow: "right arrow", kVK_UpArrow: "up arrow", kVK_DownArrow: "down arrow",
                                    kVK_Home: "home", kVK_End: "end", kVK_PageUp: "page up", kVK_PageDown: "page down"]
        let name = named[Int(event.keyCode)]
        if name == "delete", mods.isEmpty, demo.takeBackLetter() { return }
        if name != nil || mods.contains(.command) || mods.contains(.control) || event.specialKey.map({ $0.rawValue >= 0xF700 }) == true {
            // The letter on the key, whatever layout is on (⌘ב is ⌘C).
            let letter = name ?? KeyMap.names[event.keyCode] ?? event.charactersIgnoringModifiers ?? "?"
            let m = (mods.contains(.control) ? "⌃" : "") + (mods.contains(.option) ? "⌥" : "") + (mods.contains(.shift) ? "⇧" : "") + (mods.contains(.command) ? "⌘" : "")
            add(.keys(m + (letter.count == 1 ? letter.uppercased() : letter), times: 1), app: app)
        } else if let text = event.characters, !text.isEmpty {
            // The first letter in a field: is it a password one?
            var goesOn = false
            if case .typed? = demo.steps.last?.act { goesOn = true }
            if !goesOn, WindowLookup.focusedIsSecure() { demo.add(.hidden); return }
            add(.typed(text), app: app)
        }
    }

    /// The control under a click, asked off the main thread so the user's own
    /// work is never held up. One without a name gets a small picture instead.
    private func name(_ step: Int, at point: CGPoint, pid: pid_t?) {
        naming.removeAll { $0.isCancelled }
        naming.append(Task { [weak self] in
            let label = await Task.detached(priority: .userInitiated) { AppModel.label(at: point, under: pid) }.value
            guard let self else { return }
            if let label { self.demo.setTarget(label, of: step); return }
            guard self.pictures.count < Demonstration.maxPictures, self.isPrivate?(pid.flatMap(NSRunningApplication.init(processIdentifier:))) != true, let p = await self.picture?(point) else { return }
            guard self.pictures.count < Demonstration.maxPictures else { return }
            self.pictures.append(p)
            self.demo.setPicture(self.pictures.count, of: step)
        })
    }
}

#if KITTE_TEST_HOOKS
extension Teacher {
    /// Events made up inside this process, as if the user had pressed them.
    func check(_ events: [NSEvent]) { events.forEach(note) }
}
#endif

/// Latin names of the letter and digit keys by their place on the keyboard.
enum KeyMap {
    static let names: [UInt16: String] = {
        var out: [UInt16: String] = [:]
        for c in "abcdefghijklmnopqrstuvwxyz0123456789-=[];',./\\`" {
            if let code = KeyMapping.keyCode(named: String(c)) { out[code] = String(c) }
        }
        return out
    }()
}
