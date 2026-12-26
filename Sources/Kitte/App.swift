import AppKit
import Carbon.HIToolbox
import Observation
import KitteKit
import SwiftUI

@main
enum Main {
    static func main() {
        if CommandLine.arguments.contains("--selftest") {
            exit(SelfTest.run())
        }
        #if KITTE_TEST_HOOKS
        if CommandLine.arguments.contains("--english") { AppLanguage.current = .english }
        // Draws the first-run screen into files, with nothing on the screen.
        if let i = CommandLine.arguments.firstIndex(of: "--welcome-demo"), CommandLine.arguments.indices.contains(i + 1) {
            welcomeDemo(to: CommandLine.arguments[i + 1])
            exit(0)
        }
        // Would this app be accepted as an update? (its path, the team)
        if let i = CommandLine.arguments.firstIndex(of: "--is-ours"), CommandLine.arguments.indices.contains(i + 2) {
            print(Updater.isOurs(URL(fileURLWithPath: CommandLine.arguments[i + 1]), team: CommandLine.arguments[i + 2]) ? "accepted" : "refused")
            exit(0)
        }
        if let i = CommandLine.arguments.firstIndex(of: "--watch-check") {
            let rest = Array(CommandLine.arguments[(i + 1)...])
            ScreenWatcher.check(stride(from: 0, to: rest.count - 1, by: 2).compactMap { n in UInt32(rest[n]).map { ($0, rest[n + 1]) } })
        }
        if CommandLine.arguments.contains("--clipboard-check") {
            Task { await QuietChecks.clipboard(); exit(0) }
            RunLoop.main.run()
        }
        if CommandLine.arguments.contains("--teach-check") {
            _ = NSApplication.shared
            QuietChecks.teach()
            exit(0)
        }
        if let i = CommandLine.arguments.firstIndex(of: "--tour-film"), CommandLine.arguments.indices.contains(i + 1) {
            NSApplication.shared.setActivationPolicy(.prohibited)
            Task { await QuietChecks.tourFilm(to: CommandLine.arguments[i + 1]); exit(0) }
            NSApplication.shared.run()
        }
        if CommandLine.arguments.contains("--tour-check") {
            NSApplication.shared.setActivationPolicy(.prohibited)
            Task { await QuietChecks.tour(); exit(0) }
            NSApplication.shared.run()
        }
        if CommandLine.arguments.contains("--island-check") {
            NSApplication.shared.setActivationPolicy(.accessory)
            Task { await QuietChecks.island(); exit(0) }
            NSApplication.shared.run()
        }
        if CommandLine.arguments.contains("--choose-check") {
            NSApplication.shared.setActivationPolicy(.accessory)
            Task { await QuietChecks.choose(); exit(0) }
            NSApplication.shared.run()
        }
        if let i = CommandLine.arguments.firstIndex(of: "--selection-check"), CommandLine.arguments.indices.contains(i + 1) {
            QuietChecks.selection(of: pid_t(CommandLine.arguments[i + 1]) ?? 0)
            exit(0)
        }
        if CommandLine.arguments.contains("--shortcut-check") {
            _ = NSApplication.shared
            HotKeyCenter.check()
        }
        // Only the welcome, as after an install, and then it quits. (An app made for a look
        // says so in its Info.plist, so that a double click is enough.)
        if CommandLine.arguments.contains("--greeting-demo") || Bundle.main.object(forInfoDictionaryKey: "KitteGreetingDemo") != nil {
            let app = NSApplication.shared
            app.setActivationPolicy(.accessory)
            // Its own empty data, and an island that only shows: clicks go through it.
            let data = FileManager.default.temporaryDirectory.appendingPathComponent("KitteGreetingDemo", isDirectory: true)
            try? FileManager.default.createDirectory(at: data, withIntermediateDirectories: true)
            setenv("KITTE_DATA", data.path, 1)
            setenv("KITTE_VOICE_LOG", data.appendingPathComponent("voice.log").path, 1)
            let model = AppModel()
            let bubble = BubbleController(model: model)
            bubble.asideUntil = .distantFuture
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) {
                print("card", Date().timeIntervalSince1970)
                Greeting.shared.show(sounds: model.sounds, bubble: bubble, opensNotch: {
                    print("notch", Date().timeIntervalSince1970)
                    bubble.setMinimized(false)
                }, closed: { DispatchQueue.main.asyncAfter(deadline: .now() + 1) { bubble.setMinimized(true) { exit(0) } } })
            }
            app.run()
        }
        // Only the settings window, on data of its own, and it quits when it closes.
        if CommandLine.arguments.contains("--settings-demo") || Bundle.main.object(forInfoDictionaryKey: "KitteSettingsDemo") != nil {
            let app = NSApplication.shared
            app.setActivationPolicy(.regular)
            let data = FileManager.default.temporaryDirectory.appendingPathComponent("KitteSettingsDemo", isDirectory: true)
            try? FileManager.default.createDirectory(at: data, withIntermediateDirectories: true)
            setenv("KITTE_DATA", data.path, 1)
            setenv("KITTE_VOICE_LOG", data.appendingPathComponent("voice.log").path, 1)
            let delegate = AppDelegate()
            delegate.showSettings()
            // Goes to the last page by itself, to see the list after a change.
            if CommandLine.arguments.contains("--walk") {
                func table(in view: NSView?) -> NSTableView? { (view as? NSTableView) ?? view?.subviews.lazy.compactMap { table(in: $0) }.first }
                DispatchQueue.main.asyncAfter(deadline: .now() + 1) {
                    guard let list = table(in: app.windows.first { $0.isVisible }?.contentView) else { return print("no list") }
                    list.selectRowIndexes([list.numberOfRows - 1], byExtendingSelection: false)
                }
            }
            NotificationCenter.default.addObserver(forName: NSWindow.willCloseNotification, object: nil, queue: .main) { _ in exit(0) }
            app.run()
        }
        // Its moments as pictures, with nothing on the screen: the folder Intro, and where to.
        if let i = CommandLine.arguments.firstIndex(of: "--greeting-pictures"), CommandLine.arguments.indices.contains(i + 2) {
            _ = NSApplication.shared
            guard let intro = KitteIntro(folder: URL(fileURLWithPath: CommandLine.arguments[i + 1])) else { print("no intro"); exit(1) }
            if CommandLine.arguments.contains("--english") { AppLanguage.current = .english }
            let side: CGFloat = AppLanguage.current == .hebrew ? 115.5 : -115.5
            for (n, time) in [0.9, 2.75, 3.2, 3.3, 3.35, 3.4, 3.45, 3.5, 3.55, 3.6, 3.7, 3.8].enumerated() {
                let r = ImageRenderer(content: GreetingCard(intro: intro, words: false, above: 46, home: CGPoint(x: 210 + side, y: 16), moment: time)
                    .padding(.top, 46).frame(width: 420, height: 270, alignment: .top)
                    .background(alignment: .top) { NotchShape(bottom: 13, flare: 7).fill(.black).frame(width: 291, height: 32) }
                    .background(Color(white: 0.62)).environment(\.layoutDirection, AppLanguage.current.direction))
                r.scale = 2
                guard let image = r.cgImage else { continue }
                print(n, image.width, image.height)
                try? NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: CommandLine.arguments[i + 2]).appendingPathComponent("\(n).png"))
            }
            exit(0)
        }
        if let i = CommandLine.arguments.firstIndex(of: "--notch-demo"), CommandLine.arguments.indices.contains(i + 1) {
            _ = NSApplication.shared
            NotchDemo.render(to: CommandLine.arguments[i + 1])
            exit(0)
        }
        if let i = CommandLine.arguments.firstIndex(of: "--ui-check"), CommandLine.arguments.indices.contains(i + 1) {
            let app = NSApplication.shared
            Task { await UICheck.run(to: CommandLine.arguments[i + 1]); fflush(stdout); exit(0) }
            app.run()
        }
        if let i = CommandLine.arguments.firstIndex(of: "--cards-demo"), CommandLine.arguments.indices.contains(i + 1) {
            _ = NSApplication.shared
            CardsDemo.render(to: CommandLine.arguments[i + 1])
            exit(0)
        }
        if let i = CommandLine.arguments.firstIndex(of: "--save-demo"), CommandLine.arguments.indices.contains(i + 2) {
            _ = NSApplication.shared
            CardsDemo.save(CommandLine.arguments[i + 1], home: CommandLine.arguments[i + 2])
            exit(0)
        }
        if let i = CommandLine.arguments.firstIndex(of: "--draw-demo"), CommandLine.arguments.indices.contains(i + 2) {
            _ = NSApplication.shared
            CardsDemo.draw(CommandLine.arguments[i + 1], to: CommandLine.arguments[i + 2])
            exit(0)
        }
        if let i = CommandLine.arguments.firstIndex(of: "--film"), CommandLine.arguments.indices.contains(i + 3) {
            _ = NSApplication.shared
            let a = CommandLine.arguments, only = a.firstIndex(of: "--only").map { a[$0 + 1] }
            Film.render(wallpaper: a[i + 1], cat: a[i + 2], to: a[i + 3], only: only)
            exit(0)
        }
        if let i = CommandLine.arguments.firstIndex(of: "--reel"), CommandLine.arguments.indices.contains(i + 1) {
            _ = NSApplication.shared
            Reel.render(to: CommandLine.arguments[i + 1])
            exit(0)
        }
        #endif
        let app = NSApplication.shared
        let delegate = AppDelegate()
        AppDelegate.shared = delegate
        app.delegate = delegate
        // A regular Dock app: the Kitte icon lives in the Dock. Kitte still gives
        // the focus back to the user's app after its own clicks.
        app.setActivationPolicy(.regular)
        app.run()
    }

    #if KITTE_TEST_HOOKS
    private static func welcomeDemo(to folder: String) {
        _ = NSApplication.shared
        let model = AppModel()
        model.settings.language = CommandLine.arguments.contains("--english") ? .english : .hebrew
        typealias Shot = (String, NSSize, AnyView)
        let page = NSSize(width: WelcomeView.size.width, height: WelcomeView.size.height)
        func welcome(_ step: WelcomeView.Step, _ brain: WelcomeView.Brain = .ready) -> AnyView {
            AnyView(WelcomeView(model: model, finish: {}, step: step, brain: brain))
        }
        // Codex: with a ChatGPT plan, and with a key.
        let codexModel = AppModel()
        codexModel.settings = model.settings
        codexModel.settings.provider = .codexDefault
        func codex(_ brain: WelcomeView.Brain, on: Bool? = nil, byKey: Bool = false) -> AnyView {
            AnyView(WelcomeView(model: codexModel, finish: {}, step: .brain, brain: brain, plan: on.map(ChatGPTPlan.drawn) ?? .shared, byKey: byKey))
        }
        var shots: [Shot] = WelcomeView.Step.allCases.map { ("step-\($0.rawValue + 1)-\($0)", page, welcome($0)) }
        shots += [("brain-missing", page, welcome(.brain, .missing)), ("brain-noKey", page, welcome(.brain, .noKey)),
                  ("brain-waiting", page, welcome(.brain, .waiting)), ("brain-failed", page, welcome(.brain, .failed))]
        shots += [("brain-plan", page, codex(.noKey)), ("brain-plan-key", page, codex(.noKey, byKey: true)), ("brain-plan-browser", page, codex(.signingIn)),
                  ("brain-plan-ready", page, codex(.ready, on: true)), ("brain-plan-failed", page, codex(.failed, on: true))]
        for (name, plan) in [("none", ChatGPTPlan.shared), ("on", .drawn(on: true)), ("ended", .drawn(on: false))] {
            shots.append(("settings-plan-\(name)", SettingsView.size, AnyView(SettingsView(model: codexModel, page: .brain, plan: plan))))
        }
        shots += WelcomePicture.Kind.allCases.map { ("picture-\($0)", NSSize(width: 444, height: 277), AnyView(WelcomePicture(kind: $0))) }
        shots += Permissions.Kind.allCases.map { ("guide-\($0)", NSSize(width: 320, height: PermissionGuideView.height($0)), AnyView(PermissionGuideView(kind: $0, done: false, close: {}))) }
        shots += SettingsView.Page.allCases.map { ("settings-\($0)", SettingsView.size, AnyView(SettingsView(model: model, page: $0))) }
        shots.append(("update", NSSize(width: UpdatePromptView.width, height: 102), AnyView(UpdatePromptView(model: model, version: "1.1.0", notes: say("הדרכה ברורה להרשאות", "Clearer permissions guide"), later: {}, close: {}))))
        let moments: [(String, Updater.Phase)] = [("downloading", .downloading(0.42)), ("installing", .installing), ("failed", .failed(Updater.Problem.download.errorDescription!))]
        for (name, moment) in moments { shots.append(("update-\(name)", NSSize(width: UpdatePromptView.width, height: 102), AnyView(UpdatePromptView(model: model, version: nil, notes: nil, moment: moment, later: {}, close: {})))) }
        shots.append(("update-done", NSSize(width: UpdatePromptView.width, height: 102), AnyView(UpdatePromptView(model: model, version: nil, notes: nil, updated: .init(version: "1.1.0", news: say("הדרכה ברורה להרשאות", "Clearer permissions guide")), later: {}, close: {}))))
        shots.append(("step-7-all-given", page, welcome(.permissions)))
        for a in Ability.allCases {
            let state = TourState()
            state.at = Ability.allCases.firstIndex(of: a)!
            shots.append(("tour-\(a)", TourView.size, AnyView(TourView(state: state, open: true))))
        }
        shots.append(("greeting", GreetingView.size, AnyView(GreetingView(finished: true))))
        shots.append(("panel", NSSize(width: 380, height: 560), AnyView(PanelView(model: model).inLanguage(of: model))))
        shots.append(("kite-in-hebrew-window", NSSize(width: 120, height: 100), AnyView(KiteShape().fill(.blue).environment(\.layoutDirection, AppLanguage.current.direction))))
        for dark in [false, true] {
            for (name, size, view) in shots where !dark || name.hasPrefix("step") || name.hasPrefix("settings") {
                Permissions.drawAllGiven = name == "step-7-all-given"
                let host = NSHostingView(rootView: view.background(Color(nsColor: .windowBackgroundColor)))
                host.frame = NSRect(origin: .zero, size: size)
                let window = NSWindow(contentRect: host.frame, styleMask: [.borderless], backing: .buffered, defer: false)
                window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
                window.contentView = host
                host.layoutSubtreeIfNeeded()
                RunLoop.main.run(until: Date().addingTimeInterval(0.25))
                guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { continue }
                host.cacheDisplay(in: host.bounds, to: rep)
                try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: folder).appendingPathComponent(name + (dark ? "-dark" : "") + ".png"))
            }
        }
    }
    #endif
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    static var shared: AppDelegate?

    let model = AppModel()
    private var panel: PanelController!
    private var bubble: BubbleController!
    private var overlay: OverlayController!
    private var settingsWindow: NSWindow?

    func applicationDidFinishLaunching(_ notification: Notification) {
        OldCopy.putAway()
        panel = PanelController(model: model)
        panel.openSettingsAction = { [weak self] in self?.showSettings() }
        overlay = OverlayController(model: model.overlayModel)
        model.overlay = overlay
        bubble = BubbleController(model: model)
        // Kitte lives in the notch: hiding the app (⌘H, or the system) must
        // not take the notch away. "Hide Kitte" folds it instead.
        NotificationCenter.default.addObserver(forName: NSApplication.didHideNotification, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated { NSApp.unhideWithoutActivation() }
        }
        model.applyLiveSettings()
        setUpDock()
        setUpHotKeys()
        // The microphone stays closed until the user presses the kite (or the hotkey).
        // Opening: the island grows out of the notch. The first time, only when the
        // greeting has written Kitte's name.
        let missing = Permissions.Kind.allCases.filter { $0.state != .granted }
        let greets = model.settings.setupDone && missing.isEmpty && Greeting.shared.isDue
        if model.pillMinimized || greets {
        } else {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in self?.playMinimize(false) }
        }
        giveFocusBack(after: 0.2)
        if !greets { model.sounds.play(.open) }
        if model.settings.showPanelOnLaunch { panel.show() }
        UpdatePrompt.shared.showDone(model: model)
        Updater.shared.watch { [weak self] release in if let self { UpdatePrompt.shared.offer(release, model: self.model) } }
        if !model.settings.setupDone { showWelcome(at: WelcomeView.Step(rawValue: UserDefaults.standard.integer(forKey: WelcomeView.savedStep))) } else if !missing.isEmpty { model.tellMissing(missing) } else { greet(after: 0.6) }
        model.watchPasswordFields()
        ClaudeCodeSession.onRenew = { VoiceLog.write("new conversation with the brain after \($0) pictures") }
        ClaudeCodeProcess.onLaunch = { warm in VoiceLog.write(warm ? "model process: ready (started ahead)" : "model process: started now") }
        DispatchQueue.main.asyncAfter(deadline: .now() + 2) { [weak self] in self?.model.startPrewarming() }
        #if KITTE_TEST_HOOKS
        runLaunchTask()
        #endif
    }

    #if KITTE_TEST_HOOKS
    /// Only in test builds (`./build.sh --test-hooks`): in the app people use,
    /// no other program can hand Kitte a task through its launch arguments.
    /// `--dry-run` shows actions without performing them for this launch only;
    /// `--task "<text>"` starts a task right away (for scripts and checks);
    /// `--listen` starts listening right away, as if the shortcut was pressed
    /// (`--hands-free` keeps the conversation going).
    private func runLaunchTask() {
        let args = CommandLine.arguments
        // Shows the permission guide although nothing is missing.
        if args.contains("--guide-demo") { PermissionGuide.shared.show(.screen, demo: true) }
        if args.contains("--dry-run") { model.dryRunOverride = true }
        if args.contains("--no-takeover") { model.takeoverPauseDisabled = true }
        // `--settings memory` opens Settings on that tab.
        if args.contains("--settings") {
            DispatchQueue.main.asyncAfter(deadline: .now() + 1) { [weak self] in self?.showSettings() }
        }
        if let i = args.firstIndex(of: "--spoken"), args.indices.contains(i + 3) {
            let first = args[i + 1], sec = Double(args[i + 2]) ?? 2, full = args[i + 3]
            Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: 800_000_000)
                self?.model.testSpoken(first: first, full: full, after: sec)
            }
        }
        if args.contains("--look-demo") {
            Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: 3_000_000_000)
                self?.model.testLook()
            }
        }
        if args.contains("--glide-demo") {
            Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: 1_000_000_000)
                self?.model.testGlide()
            }
        }
        for i in args.indices where args[i] == "--heard" && args.indices.contains(i + 2) {
            let sec = Double(args[i + 1]) ?? 2, text = args[i + 2]
            Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: UInt64(sec * 1_000_000_000))
                self?.model.testHeard(text)
            }
        }
        if let i = args.firstIndex(of: "--asr-compare"), args.indices.contains(i + 1) {
            let folder = args[i + 1]
            Task.detached { await ASRCompare.run(folder: folder) }
        }
        // Test hook: `--then 6 "<text>"` says something more while the task runs.
        for i in args.indices where args[i] == "--then" && args.indices.contains(i + 2) {
            guard let after = Double(args[i + 1]) else { continue }
            let text = args[i + 2]
            Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: UInt64((0.8 + after) * 1_000_000_000))
                VoiceLog.write("test: said more while running")
                self?.model.handleUserText(text)
            }
        }
        // Test hook: `--task-inbox <file>`: a request written to this file runs
        // when Kitte is free (the file is emptied), so one Kitte can take many.
        if let i = args.firstIndex(of: "--task-inbox"), args.indices.contains(i + 1) {
            let url = URL(fileURLWithPath: args[i + 1])
            Task { @MainActor [weak self] in
                while true {
                    try? await Task.sleep(nanoseconds: 1_000_000_000)
                    guard let self, !self.model.isRunning,
                          let text = try? String(contentsOf: url, encoding: .utf8)
                            .trimmingCharacters(in: .whitespacesAndNewlines), !text.isEmpty else { continue }
                    try? "".write(to: url, atomically: true, encoding: .utf8)
                    VoiceLog.write("test: request from the inbox")
                    self.model.handleUserText(text)
                }
            }
        }
        if let i = args.firstIndex(of: "--task"), args.indices.contains(i + 1) {
            let task = args[i + 1]
            // `--task-delay 4`: as if Kitte had been running (models ready).
            let delay = args.firstIndex(of: "--task-delay").flatMap { args.indices.contains($0 + 1) ? Double(args[$0 + 1]) : nil } ?? 0.8
            Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: UInt64(delay * 1_000_000_000))
                self?.model.handleUserText(task)
            }
        }
        if args.contains("--dump-elements") {
            // Writes what Accessibility reports for the front app (for checks).
            Task { @MainActor in
                try? await Task.sleep(nanoseconds: 1_500_000_000)
                _ = await AXElementReader().snapshot() // first read wakes Chromium/Electron trees
                try? await Task.sleep(nanoseconds: 700_000_000)
                let snap = await AXElementReader().snapshot()
                let lines = (snap?.elements ?? []).map { "\($0.role) \"\($0.label)\" \(Int($0.frame.midX)),\(Int($0.frame.midY))\($0.value.map { " value=" + $0 } ?? "")" }
                let head = "app=\(snap?.app ?? "-") window=\(snap?.window ?? "-") url=\(snap?.url ?? "-") count=\(lines.count)\n"
                try? (head + lines.joined(separator: "\n")).write(to: VoiceLog.url.deletingLastPathComponent().appendingPathComponent("elements.txt"), atomically: true, encoding: .utf8)
            }
        }
        if args.contains("--listen") {
            let handsFree = args.contains("--hands-free")
            Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: 1_000_000_000)
                self?.model.toggleListening()
                if handsFree { self?.model.conversationActive = true }
            }
        }
    }
    #endif

    /// The program that asked for this quit; nil when Kitte quits itself.
    private static func whoAsked() -> String? {
        guard let pid = NSAppleEventManager.shared().currentAppleEvent?.attributeDescriptor(forKeyword: AEKeyword(keySenderPIDAttr))?.int32Value,
              pid > 0, pid != getpid() else { return nil }
        var path = [CChar](repeating: 0, count: 4096)
        return proc_pidpath(pid, &path, UInt32(path.count)) > 0 ? String(decoding: path.prefix { $0 != 0 }.map { UInt8(bitPattern: $0) }, as: UTF8.self) : nil
    }

    /// Kitte folds into the notch, with its closing sound, before quitting.
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        if QuitRequest.comesBack(sender: Self.whoAsked(), askedForScreen: Permissions.askedForScreen) {
            WelcomeView.openAgainAfterQuit()
            return .terminateNow
        }
        var wait = bubble?.leaveForGood() ?? 0
        wait = max(wait, model.sounds.playGoodbye())
        guard wait > 0 else { return .terminateNow }
        // A timer, not a task: while macOS waits here, main-actor tasks may not run.
        let timer = Timer(timeInterval: wait, repeats: false) { _ in MainActor.assumeIsolated { NSApp.reply(toApplicationShouldTerminate: true) } }
        RunLoop.main.add(timer, forMode: .common)
        RunLoop.main.add(timer, forMode: .modalPanel)
        return .terminateLater
    }

    func applicationWillTerminate(_ notification: Notification) {
        SessionFactory.dropWarm(quitting: true)
        model.stop(reason: say("יציאה", "Quit"))
        model.returnClipboard()
        model.saveTasks()
    }

    // MARK: Menu bar

    // MARK: Dock

    private var lastOtherApp: NSRunningApplication?
    private var flying = false

    private func setUpDock() {
        model.minimizeAnimation = { [weak self] minimized in self?.playMinimize(minimized) }
        // Remember the user's app, to hand the focus back after a Dock click.
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [weak self] note in
            let app = note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            MainActor.assumeIsolated {
                if let app, app.processIdentifier != ProcessInfo.processInfo.processIdentifier { self?.lastOtherApp = app }
            }
        }
        lastOtherApp = NSWorkspace.shared.frontmostApplication.flatMap { $0.processIdentifier == ProcessInfo.processInfo.processIdentifier ? nil : $0 }
        buildMenus()
        model.languageChanged = { [weak self] in
            self?.buildMenus()
            self?.settingsWindow?.title = say("הגדרות Kitte", "Kitte Settings")
        }
    }

    private func buildMenus() {
        NSApp.mainMenu = mainMenu()
        let menu = NSMenu()
        menu.addItem(item(say("הצג או מזער את Kitte", "Show or Minimize Kitte"), "", []) { [weak self] in self?.model.pillMinimized.toggle() })
        menu.addItem(item(say("כתוב ל-Kitte", "Write to Kitte"), .write) { [weak self] in self?.model.setBubbleExpanded(true, focus: true) })
        menu.addItem(item(say("פאנל מלא", "Full Panel"), "", []) { [weak self] in self?.panel.toggle() })
        menu.addItem(item(say("הפעל או כבה האזנה", "Turn Listening On or Off"), .listen) { [weak self] in self?.model.switchListening() })
        menu.addItem(item(say("מצב סימון על המסך", "Mark the Screen"), .draw) { [weak self] in
            guard let self else { return }
            self.model.setDrawing(!self.model.overlayModel.drawing)
        })
        menu.addItem(item(say("נקה סימונים", "Clear Marks"), "", []) { [weak self] in self?.model.clearMarks() })
        menu.addItem(.separator())
        menu.addItem(item(say("עצור", "Stop"), .stop) { [weak self] in self?.model.stop(reason: say("נעצר מהתפריט", "Stopped from the menu")) })
        menu.addItem(item(say("משימה חדשה", "New Task"), "", []) { [weak self] in self?.model.newTask(); self?.model.setBubbleExpanded(true, focus: true) })
        menu.addItem(.separator())
        menu.addItem(item(say("הגדרות…", "Settings…"), ",", [.command]) { [weak self] in self?.showSettings() })
        menu.addItem(item(say("איך זה עובד…", "How It Works…"), "", []) { [weak self] in self?.model.openGuideFromMenu() })
        menu.addItem(item(say("צא מ-Kitte", "Quit Kitte"), "q", [.command]) { NSApp.terminate(nil) })
        dockMenu = menu
    }

    private var dockMenu: NSMenu?

    func applicationDockMenu(_ sender: NSApplication) -> NSMenu? { dockMenu }

    /// A click on the Dock icon opens Kitte's settings (Kitte itself lives in
    /// the notch); when Kitte was hidden it comes back into the notch too.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if model.pillMinimized, !flying { model.pillMinimized = false }
        showSettings()
        return false
    }

    private func giveFocusBack(after seconds: Double) {
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds) { [weak self] in
            guard NSApp.isActive, self?.settingsWindow?.isKeyWindow != true, self?.model.bubbleExpanded != true else { return }
            if let app = self?.lastOtherApp, !app.isTerminated { app.activate() } else { NSApp.deactivate() }
        }
    }

    /// The welcome, once: the island opens in the middle of it.
    private func greet(after seconds: Double) {
        Greeting.shared.showOnce(after: seconds, sounds: model.sounds, bubble: bubble) { [weak self] in
            if let self, !self.model.pillMinimized { self.playMinimize(false) }
        }
    }

    /// Show / hide: the island's wings grow out of the notch, or fold back
    /// into it.
    private func playMinimize(_ minimized: Bool) {
        flying = true
        bubble.setMinimized(minimized) { [weak self] in self?.flying = false }
    }

    private func mainMenu() -> NSMenu {
        let main = NSMenu()
        let appItem = NSMenuItem()
        let appMenu = NSMenu(title: "Kitte")
        appMenu.addItem(item(say("אודות Kitte", "About Kitte"), "", []) { About.showPanel() })
        appMenu.addItem(.separator())
        appMenu.addItem(item(say("הגדרות…", "Settings…"), ",", [.command]) { [weak self] in self?.showSettings() })
        appMenu.addItem(.separator())
        appMenu.addItem(item(say("מזער את Kitte", "Minimize Kitte"), "m", [.command]) { [weak self] in self?.model.pillMinimized = true })
        appMenu.addItem(item(say("הסתר את Kitte", "Hide Kitte"), "h", [.command]) { [weak self] in self?.model.pillMinimized = true })
        appMenu.addItem(item(say("צא מ-Kitte", "Quit Kitte"), "q", [.command]) { NSApp.terminate(nil) })
        appItem.submenu = appMenu
        main.addItem(appItem)
        // Edit: copy, paste and undo in the text box.
        let editItem = NSMenuItem()
        let edit = NSMenu(title: say("עריכה", "Edit"))
        edit.addItem(NSMenuItem(title: say("בטל", "Undo"), action: Selector(("undo:")), keyEquivalent: "z"))
        edit.addItem(NSMenuItem(title: say("בצע שוב", "Redo"), action: Selector(("redo:")), keyEquivalent: "Z"))
        edit.addItem(.separator())
        edit.addItem(NSMenuItem(title: say("גזור", "Cut"), action: #selector(NSText.cut(_:)), keyEquivalent: "x"))
        edit.addItem(NSMenuItem(title: say("העתק", "Copy"), action: #selector(NSText.copy(_:)), keyEquivalent: "c"))
        edit.addItem(NSMenuItem(title: say("הדבק", "Paste"), action: #selector(NSText.paste(_:)), keyEquivalent: "v"))
        edit.addItem(NSMenuItem(title: say("בחר הכל", "Select All"), action: #selector(NSText.selectAll(_:)), keyEquivalent: "a"))
        editItem.submenu = edit
        main.addItem(editItem)
        return main
    }

    private func item(_ title: String, _ key: String, _ mods: NSEvent.ModifierFlags, action: @escaping () -> Void) -> NSMenuItem {
        let item = NSMenuItem(title: title, action: #selector(runMenuItem(_:)), keyEquivalent: key)
        item.target = self
        item.representedObject = MenuHandler(action)
        item.keyEquivalentModifierMask = mods
        return item
    }

    private func item(_ title: String, _ shortcut: ShortcutAction, action: @escaping () -> Void) -> NSMenuItem {
        let key = model.settings.shortcut(shortcut)
        return item(title, key.menuKey, key.modifiers.flags, action: action)
    }

    @objc private func runMenuItem(_ sender: NSMenuItem) {
        (sender.representedObject as? MenuHandler)?.action()
    }

    // MARK: Hot keys

    private func setUpHotKeys() {
        model.shortcutsChanged = { [weak self] in
            self?.registerHotKeys()
            self?.buildMenus()
        }
        registerHotKeys()
    }

    private func registerHotKeys() {
        let hk = HotKeyCenter.shared
        hk.unregisterAll()
        guard !model.choosingShortcut else { return }
        for (id, action) in ShortcutAction.allCases.enumerated() {
            hk.register(id: UInt32(id + 1), model.settings.shortcut(action)) { [weak self] in self?.run(action) }
        }
    }

    private func run(_ action: ShortcutAction) {
        switch action {
        case .listen: model.switchListening()
        case .write: model.setBubbleExpanded(!model.bubbleExpanded || !bubble.panel.isKeyWindow, focus: true)
        case .draw: model.setDrawing(!model.overlayModel.drawing)
        case .stop: model.stop(reason: say("נעצר (⌥⌘.)", "Stopped (⌥⌘.)"))
        }
    }

    // MARK: Settings

    private var welcomeWindow: NSWindow?

    /// Closed: its examples stop playing and nothing in it goes on.
    @objc private func welcomeClosed(_ note: Notification) {
        guard let window = note.object as? NSWindow else { return }
        NotificationCenter.default.removeObserver(self, name: NSWindow.willCloseNotification, object: window)
        if welcomeWindow === window { welcomeWindow = nil }
        DispatchQueue.main.async { window.contentViewController = nil }
    }

    func showWelcome(at step: WelcomeView.Step? = nil) {
        welcomeWindow?.close()
        let view = WelcomeWindow(model: model, finish: { [weak self] in
            guard let self else { return }
            self.model.settings.setupDone = true
            self.model.saveSettings()
            UserDefaults.standard.removeObject(forKey: WelcomeView.savedStep)
            self.welcomeWindow?.close()
            guard Greeting.shared.isDue else { return }
            // The island folds into the notch, and opens again when the name is written.
            if !self.model.pillMinimized { self.playMinimize(true) }
            self.greet(after: 0.6)
        }, step: step ?? .talk)
        let window = NSWindow(contentViewController: NSHostingController(rootView: view))
        window.title = "Kitte"
        window.styleMask = [.titled, .closable, .fullSizeContentView]
        window.titleVisibility = .hidden
        window.titlebarAppearsTransparent = true
        window.isMovableByWindowBackground = true
        window.isReleasedWhenClosed = false
        window.center()
        welcomeWindow = window
        NotificationCenter.default.addObserver(self, selector: #selector(welcomeClosed), name: NSWindow.willCloseNotification, object: window)
        model.refreshPermissions()
        NSApp.activate()
        window.makeKeyAndOrderFront(nil)
    }

    func showSettings() {
        if settingsWindow == nil {
            let controller = NSHostingController(rootView: SettingsView(model: model).inLanguage(of: model))
            // The page goes up under the window's own buttons.
            controller.safeAreaRegions = []
            let window = NSWindow(contentViewController: controller)
            window.title = say("הגדרות Kitte", "Kitte Settings")
            window.styleMask = [.titled, .closable, .fullSizeContentView]
            window.titleVisibility = .hidden
            window.titlebarAppearsTransparent = true
            // An empty toolbar: the buttons stand well inside the glass, as in the Mac's own settings.
            window.toolbar = NSToolbar()
            window.toolbarStyle = .unified
            window.isReleasedWhenClosed = false
            window.setContentSize(SettingsView.size)
            // In the very middle the first time (`center()` puts it higher up);
            // afterwards where the user left it.
            if !window.setFrameUsingName("KitteSettings"), let screen = NSScreen.main?.visibleFrame {
                window.setFrameOrigin(NSPoint(x: (screen.midX - window.frame.width / 2).rounded(), y: (screen.midY - window.frame.height / 2).rounded()))
            }
            window.setFrameAutosaveName("KitteSettings")
            settingsWindow = window
        }
        model.refreshPermissions()
        NSApp.activate()
        settingsWindow?.makeKeyAndOrderFront(nil)
        // No field selected on open (the model name used to open selected).
        DispatchQueue.main.async { [weak self] in self?.settingsWindow?.makeFirstResponder(nil) }
    }
}

final class MenuHandler: NSObject {
    let action: () -> Void
    init(_ action: @escaping () -> Void) { self.action = action }
}
