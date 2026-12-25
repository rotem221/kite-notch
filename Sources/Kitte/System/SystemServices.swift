import AppKit
import ApplicationServices
import AVFoundation
import Carbon.HIToolbox
import Security
import Speech
import KitteKit

// MARK: - User takeover detection

/// Watches for the user's own mouse and keyboard while the agent works.
/// Events the agent posted carry `InputController.marker` and are ignored.
final class ActivityMonitor {
    private var monitors: [Any] = []
    private var lastMouse: CGPoint?
    private var lastEscape: Date?
    var onUserActivity: (() -> Void)?
    var onEscape: (() -> Void)?

    func start() {
        stop()
        let mask: NSEvent.EventTypeMask = [.leftMouseDown, .rightMouseDown, .otherMouseDown, .leftMouseDragged, .keyDown, .scrollWheel]
        if let m = NSEvent.addGlobalMonitorForEvents(matching: mask, handler: { [weak self] event in
            MainActor.assumeIsolated { self?.handle(event) }
        }) {
            monitors.append(m)
        }
        lastMouse = NSEvent.mouseLocation
    }

    func stop() {
        monitors.forEach(NSEvent.removeMonitor)
        monitors.removeAll()
    }

    private func handle(_ event: NSEvent) {
        if let cg = event.cgEvent, cg.getIntegerValueField(.eventSourceUserData) == InputController.marker { return }
        // Esc twice within a second stops the agent. One Esc is the user's
        // own (closing a menu or dialog in their app) and only counts as
        // activity, so working side by side never stops a task by accident.
        if event.type == .keyDown, event.keyCode == UInt16(kVK_Escape), !event.isARepeat {
            if let last = lastEscape, Date().timeIntervalSince(last) < 1.0 {
                lastEscape = nil
                onEscape?()
                return
            }
            lastEscape = Date()
        }
        if event.type == .mouseMoved {
            // Ignore tiny jitter.
            let p = NSEvent.mouseLocation
            defer { lastMouse = p }
            if let last = lastMouse, hypot(p.x - last.x, p.y - last.y) < 6 { return }
        }
        onUserActivity?()
    }
}

// MARK: - Global hot keys

/// System-wide shortcuts through Carbon `RegisterEventHotKey` (needs no
/// permission and works while other apps are active).
final class HotKeyCenter {
    static let shared = HotKeyCenter()
    private var handlers: [UInt32: () -> Void] = [:]
    private var refs: [UInt32: EventHotKeyRef] = [:]
    private var installed = false

    /// False when macOS refused it.
    @discardableResult
    func register(id: UInt32, _ shortcut: KeyShortcut, handler: @escaping () -> Void) -> Bool {
        installIfNeeded()
        unregister(id)
        var ref: EventHotKeyRef?
        let hkID = EventHotKeyID(signature: OSType(0x4B49_5445), id: id)
        let status = RegisterEventHotKey(UInt32(shortcut.key), UInt32(shortcut.modifiers.carbon), hkID, GetApplicationEventTarget(), 0, &ref)
        guard status == noErr, let ref else { return false }
        refs[id] = ref
        handlers[id] = handler
        return true
    }

    private func unregister(_ id: UInt32) {
        if let ref = refs.removeValue(forKey: id) { UnregisterEventHotKey(ref) }
        handlers[id] = nil
    }

    /// Lets go of all of them (before new ones, or while one is being chosen).
    func unregisterAll() {
        for id in Array(refs.keys) { unregister(id) }
    }

    /// Shortcuts macOS itself uses now (Spotlight, the keyboard language…).
    static func takenByMac() -> Set<KeyShortcut> {
        var list: Unmanaged<CFArray>?
        guard CopySymbolicHotKeys(&list) == noErr, let all = list?.takeRetainedValue() as? [[String: Any]] else { return [] }
        return Set(all.compactMap { entry in
            guard entry[kHISymbolicHotKeyEnabled as String] as? Bool == true, let key = entry[kHISymbolicHotKeyCode as String] as? Int,
                  let mods = entry[kHISymbolicHotKeyModifiers as String] as? Int, key != 0xFFFF else { return nil }
            return KeyShortcut(key, .init(carbon: mods))
        })
    }

    fileprivate func fire(_ id: UInt32) { handlers[id]?() }

    private func installIfNeeded() {
        guard !installed else { return }
        installed = true
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, _ -> OSStatus in
            var hkID = EventHotKeyID()
            GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil,
                              MemoryLayout<EventHotKeyID>.size, nil, &hkID)
            let id = hkID.id
            Task { @MainActor in HotKeyCenter.shared.fire(id) }
            return noErr
        }, 1, &spec, nil, nil)
    }

}

extension KeyShortcut.Modifiers {
    private static let pairs: [(KeyShortcut.Modifiers, Int, NSEvent.ModifierFlags)] = [
        (.control, controlKey, .control), (.option, optionKey, .option), (.shift, shiftKey, .shift), (.command, cmdKey, .command),
    ]
    var carbon: Int { Self.pairs.filter { contains($0.0) }.reduce(0) { $0 | $1.1 } }
    var flags: NSEvent.ModifierFlags { Self.pairs.filter { contains($0.0) }.reduce(into: []) { $0.insert($1.2) } }
    init(carbon: Int) { self = Self.pairs.filter { carbon & $0.1 != 0 }.reduce(into: []) { $0.insert($1.0) } }
    init(_ flags: NSEvent.ModifierFlags) { self = Self.pairs.filter { flags.contains($0.2) }.reduce(into: []) { $0.insert($1.0) } }
}

// MARK: - Permissions

enum PermissionState: Equatable { case granted, denied, notDetermined }

enum Permissions {
    static var accessibility: PermissionState { AXIsProcessTrusted() ? .granted : .denied }
    static var screenRecording: PermissionState { CGPreflightScreenCaptureAccess() ? .granted : .denied }

    static var microphone: PermissionState {
        switch AVCaptureDevice.authorizationStatus(for: .audio) {
        case .authorized: return .granted
        case .notDetermined: return .notDetermined
        default: return .denied
        }
    }

    static var speech: PermissionState {
        switch SFSpeechRecognizer.authorizationStatus() {
        case .authorized: return .granted
        case .notDetermined: return .notDetermined
        default: return .denied
        }
    }

    /// The four Kitte needs, in the order it asks.
    enum Kind: CaseIterable {
        case screen, control, microphone, speech

        var title: String {
            switch self {
            case .screen: say("הקלטת מסך", "Screen Recording")
            case .control: say("שליטה במחשב", "Computer Control")
            case .microphone: say("מיקרופון", "Microphone")
            case .speech: say("זיהוי דיבור", "Speech Recognition")
            }
        }
        var why: String {
            switch self {
            case .screen: say("כדי לראות את המסך", "To see the screen")
            case .control: say("כדי ללחוץ ולהקליד", "To click and type")
            case .microphone: say("כדי לשמוע אותך", "To hear you")
            case .speech: say("כדי להפוך דיבור לטקסט", "To turn speech into text")
            }
        }
        /// What macOS is about to ask, where that is not obvious.
        var explained: String {
            switch self {
            case .screen: say("מדליקים את Kitte ברשימה, ואז פותחים אותו מחדש", "Turn Kitte on in the list, then reopen it")
            case .control:
                if #available(macOS 27.3, *) {
                    say("בוחרים אילו אפליקציות Kitte יפעיל. על אחרות הוא יבקש כשיצטרך", "Choose which apps Kitte may use. It asks about others when it needs them")
                } else { say("מדליקים את Kitte ברשימת הנגישות", "Turn Kitte on in the Accessibility list") }
            case .microphone, .speech: why
            }
        }
        var symbol: String {
            switch self {
            case .screen: "rectangle.dashed.badge.record"
            case .control: "cursorarrow.rays"
            case .microphone: "mic"
            case .speech: "waveform"
            }
        }
        var state: PermissionState {
            #if KITTE_TEST_HOOKS
            if Permissions.drawAllGiven { return .granted }
            #endif
            return switch self {
            case .screen: Permissions.screenRecording
            case .control: Permissions.accessibility
            case .microphone: Permissions.microphone
            case .speech: Permissions.speech
            }
        }
        var anchor: String {
            switch self {
            case .screen: "Privacy_ScreenCapture"
            case .control: "Privacy_Accessibility"
            case .microphone: "Privacy_Microphone"
            case .speech: "Privacy_SpeechRecognition"
            }
        }
        func request() {
            switch self {
            case .screen: Permissions.requestScreenRecording()
            case .control: Permissions.requestAccessibility()
            case .microphone: Task { _ = await AVCaptureDevice.requestAccess(for: .audio) }
            case .speech: Task { _ = await Permissions.speechAuthorization() }
            }
        }
    }

    /// From macOS 27.3 the user may let Kitte control only some apps. True when
    /// it may control this one (or every app). Access can change at any time,
    /// so it is asked before every action.
    static func mayControl(_ bundleID: String) -> Bool {
        guard #available(macOS 27.3, *) else { return AXIsProcessTrusted() }
        return AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionTargetBundleIdentifier: kAXTrustedCheckTargetAllApplications] as CFDictionary)
            || AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionTargetBundleIdentifier: bundleID as CFString] as CFDictionary)
    }

    /// Has macOS ask the user about this one app.
    static func requestControl(of bundleID: String) {
        guard #available(macOS 27.3, *) else { return requestAccessibility() }
        _ = AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionTargetBundleIdentifier: bundleID as CFString,
                                           "AXTrustedCheckOptionPrompt" as CFString: kCFBooleanTrue!] as CFDictionary)
    }

    static func requestAccessibility() {
        let options = ["AXTrustedCheckOptionPrompt": true] as CFDictionary
        _ = AXIsProcessTrustedWithOptions(options)
    }

    #if KITTE_TEST_HOOKS
    /// Only for drawing the end of the first run in checks.
    static var drawAllGiven = false
    #endif

    /// In this run: macOS closes Kitte when the person allows it.
    private(set) static var askedForScreen = false

    static func requestScreenRecording() {
        askedForScreen = true
        _ = CGRequestScreenCaptureAccess()
    }

    static func requestMicrophoneAndSpeech() async -> Bool {
        let mic = await AVCaptureDevice.requestAccess(for: .audio)
        let speech = await speechAuthorization()
        return mic && speech
    }

    /// The Speech framework answers on a background queue, so the callback
    /// must not be main-actor isolated (that traps at runtime).
    nonisolated static func speechAuthorization() async -> Bool {
        if SFSpeechRecognizer.authorizationStatus() == .authorized { return true }
        return await withCheckedContinuation { (cont: CheckedContinuation<Bool, Never>) in
            SFSpeechRecognizer.requestAuthorization { @Sendable status in
                cont.resume(returning: status == .authorized)
            }
        }
    }

    static func openSettings(_ anchor: String) {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?\(anchor)") {
            NSWorkspace.shared.open(url)
        }
    }
}

// MARK: - Frontmost app

enum FrontApp {
    static func context() -> RiskContext {
        let app = NSWorkspace.shared.frontmostApplication
        return RiskContext(frontmostBundleID: app?.bundleIdentifier, frontmostAppName: app?.localizedName)
    }
}

#if KITTE_TEST_HOOKS
extension HotKeyCenter {
    /// Registers the shortcuts, sends the event macOS sends for each (no key
    /// is pressed), and prints what ran.
    static func check() -> Never {
        let center = HotKeyCenter.shared
        var ran: [String] = []
        func send(_ id: UInt32) {
            var event: EventRef?
            var hkID = EventHotKeyID(signature: OSType(0x4B49_5445), id: id)
            CreateEvent(nil, OSType(kEventClassKeyboard), UInt32(kEventHotKeyPressed), 0, 0, &event)
            SetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), MemoryLayout<EventHotKeyID>.size, &hkID)
            SendEventToEventTarget(event, GetApplicationEventTarget())
        }
        for (i, action) in ShortcutAction.allCases.enumerated() {
            let ok = center.register(id: UInt32(i + 1), action.original) { ran.append(action.rawValue) }
            print(action.rawValue, action.original.title, ok ? "registered" : "refused")
        }
        let mac = takenByMac()
        print("macOS uses:", mac.count, "of them ⌃⌥Space:", mac.contains(KeyShortcut(KeyShortcut.space, [.control, .option])), "a default of Kitte:", ShortcutAction.allCases.filter { mac.contains($0.original) }.map(\.rawValue))
        for i in ShortcutAction.allCases.indices { send(UInt32(i + 1)) }
        RunLoop.main.run(until: Date().addingTimeInterval(0.3))
        print("ran:", ran)
        ran = []
        center.unregisterAll()
        send(1)
        RunLoop.main.run(until: Date().addingTimeInterval(0.3))
        print("after letting go:", ran)
        exit(0)
    }
}
#endif
