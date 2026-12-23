import AppKit
import ApplicationServices
import AVFoundation
import Carbon.HIToolbox
import Security
import Speech
import KiteKit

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
    private var refs: [EventHotKeyRef] = []
    private var installed = false

    func register(id: UInt32, keyCode: Int, modifiers: Int, handler: @escaping () -> Void) {
        installIfNeeded()
        handlers[id] = handler
        var ref: EventHotKeyRef?
        let hkID = EventHotKeyID(signature: OSType(0x4B49_5445), id: id)
        let status = RegisterEventHotKey(UInt32(keyCode), UInt32(modifiers), hkID, GetApplicationEventTarget(), 0, &ref)
        if status == noErr, let ref { refs.append(ref) }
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

    enum ID: UInt32 { case stop = 1, voice, panel, draw }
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

    /// The four Kite needs, in the order it asks.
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
            case .screen: say("מדליקים את Kite ברשימה, ואז פותחים אותו מחדש", "Turn Kite on in the list, then reopen it")
            case .control:
                if #available(macOS 27.3, *) {
                    say("בוחרים אילו אפליקציות Kite יפעיל. על אחרות הוא יבקש כשיצטרך", "Choose which apps Kite may use. It asks about others when it needs them")
                } else { say("מדליקים את Kite ברשימת הנגישות", "Turn Kite on in the Accessibility list") }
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
            #if KITE_TEST_HOOKS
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

    /// From macOS 27.3 the user may let Kite control only some apps. True when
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

    #if KITE_TEST_HOOKS
    /// Only for drawing the end of the first run in checks.
    static var drawAllGiven = false
    #endif

    /// In this run: macOS closes Kite when the person allows it.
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
