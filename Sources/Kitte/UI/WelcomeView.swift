import AppKit
import KitteKit
import SwiftUI

/// The first run in its window. In the other language it is drawn anew, and
/// goes on from the same step.
struct WelcomeWindow: View {
    let model: AppModel
    let finish: () -> Void
    @State var step: WelcomeView.Step
    var body: some View {
        WelcomeView(model: model, finish: finish, step: step, moved: { step = $0 }).inLanguage(of: model)
    }
}

/// The first time Kitte opens: four pictures, the brain, and the permissions.
/// One button on every screen. It comes back at the step it stopped at
/// (macOS may reopen Kitte in the middle).
struct WelcomeView: View {
    enum Step: Int, CaseIterable { case talk, work, approve, more, brain, permissions }

    @Bindable var model: AppModel
    var finish: () -> Void

    @State var step: Step
    /// Told of every step.
    var moved: (Step) -> Void = { _ in }
    /// (Set from outside only for drawing the screens in checks.)
    @State var brain: Brain = .checking
    @State private var asked: Set<Permissions.Kind> = []
    @State private var tick = 0
    /// The key as it is pasted, until it is kept in the Keychain.
    @State private var pasted = ""
    @State private var problem: String?
    var plan = ChatGPTPlan.shared
    @State private var signIn = PlanSignIn()
    /// Codex with a key, and not with a ChatGPT plan.
    @State var byKey = false

    enum Brain: Equatable { case checking, missing, waiting, noKey, signingIn, trying, ready, failed }

    static let savedStep = "SetupStep"
    static let size = CGSize(width: 500, height: 590)

    var body: some View {
        VStack(spacing: 0) {
            if Self.inWrongPlace {
                page(picture: nil, title: say("קודם מעבירים ליישומים", "First, move it to Applications"),
                     text: say("גוררים את Kitte לתיקיית היישומים ופותחים אותו משם. אחרת macOS לא ישמור את ההרשאות שלו.", "Drag Kitte into the Applications folder and open it from there. Otherwise macOS does not keep its permissions."), note: nil)
                mainButton(say("סגירה", "Close")) { NSApp.terminate(nil) }
            } else {
                switch step {
                case .talk:
                    page(picture: .talk, title: say("לוחצים על העפיפון ומדברים", "Click the kite and talk"),
                         text: say("Kitte יושב למעלה, באמצע המסך. לחיצה מתחילה הקשבה, ועוד לחיצה מפסיקה. אפשר גם לכתוב לו:", "Kitte sits at the top, in the middle of the screen. One click starts listening, another stops. You can also write to it:") + keys(.write),
                         note: say("כשההקשבה פועלת, מה שנאמר נשלח למוח של Kitte כדי להבין אם פונים אליו.", "While it listens, what is said goes to Kitte’s brain, to tell whether you mean Kitte."))
                case .work:
                    page(picture: .work, title: say("Kitte עובד מול העיניים", "Kitte works in front of you"),
                         text: say("הוא רואה את המסך, לוחץ ומקליד עם סמן משלו.", "It sees the screen, and clicks and types with its own cursor."),
                         note: say("בזמן משימה נשלחים צילומי מסך למוח שלו. בוחרים אותו עוד רגע.", "During a task, screenshots go to its brain. You choose it in a moment."))
                case .approve:
                    page(picture: .approve, title: say("ההחלטה נשארת אצלך", "The decision stays yours"),
                         text: say("לפני שליחה, תשלום או מחיקה הוא מבקש אישור. לעצירה מיידית: Esc פעמיים.", "Before sending, paying or deleting, it asks. To stop it at once: Esc twice."),
                         note: say("הוא יכול לטעות, אז קוראים לפני שמאשרים.", "It can make mistakes, so read before you approve."))
                case .more: MoreAbilities()
                case .brain: chooser
                case .permissions: permissions
                }
                button
                ways
            }
        }
        .padding(28)
        .frame(width: Self.size.width, height: Self.size.height)
        .environment(\.layoutDirection, AppLanguage.current.direction)
        .onChange(of: step) { UserDefaults.standard.set(step.rawValue, forKey: Self.savedStep); moved(step) }
        .task(id: step) { await watch() }
    }

    // MARK: Parts

    private func page(picture: WelcomePicture.Kind?, title: String, text: String, note: String?) -> some View {
        VStack(spacing: 10) {
            if let picture { WelcomePicture(kind: picture, chosen: kind, choose: choose).padding(.bottom, 12) }
            Text(AppLanguage.mark + title).font(.title.weight(.bold))
            Text(AppLanguage.mark + text).font(.title3).foregroundStyle(.secondary)
            if let note { Text(AppLanguage.mark + note).font(.callout).foregroundStyle(.tertiary).padding(.top, 2) }
            Spacer(minLength: 0)
        }
        .multilineTextAlignment(.center)
        .fixedSize(horizontal: false, vertical: false)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private func mainButton(_ title: String, action: @escaping () -> Void) -> some View {
        Button(action: action) { Text(title).font(.title3.weight(.semibold)).frame(width: 220, height: 28) }
            .buttonStyle(.borderedProminent)
            .controlSize(.large)
            .keyboardShortcut(.defaultAction)
    }

    /// The way back, where one is, and the other language: on every screen, so
    /// that a wrong choice is never more than a click away.
    private var ways: some View {
        let other: AppLanguage = model.settings.language == .hebrew ? .english : .hebrew
        return ZStack {
            HStack(spacing: 7) {
                ForEach(Step.allCases, id: \.self) { s in
                    Circle().fill(s == step ? Color.accentColor : Color.primary.opacity(0.15)).frame(width: 7, height: 7)
                }
            }
            .accessibilityHidden(true)
            HStack {
                if step != .talk { way("chevron.backward", say("הקודם", "Back"), action: back) }
                Spacer()
                way("globe", other.title) { model.settings.language = other }
            }
        }
        .padding(.top, 10)
        .padding(.bottom, -6)
    }

    private func way(_ symbol: String, _ title: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 5) { Image(systemName: symbol).imageScale(.small); Text(title) }.padding(.vertical, 4).contentShape(.rect)
        }
        .buttonStyle(.plain).foregroundStyle(.secondary).pointerStyle(.link)
    }

    /// The one button, and a quiet one under it where there is a choice.
    private var button: some View {
        VStack(spacing: 8) {
            switch step {
            case .talk, .work, .approve, .more: mainButton(say("המשך", "Continue"), action: next)
            case .brain:
                switch brain {
                case .checking, .trying: ProgressView().controlSize(.small).frame(height: 40)
                case .missing: mainButton(say("התקנה", "Install"), action: install)
                case .waiting: mainButton(say("לפתוח שוב", "Open Again"), action: install)
                case .noKey where offersPlan: mainButton(say("המשך עם ChatGPT", "Continue with ChatGPT"), action: signInWithPlan)
                case .noKey: mainButton(say("חיבור", "Connect")) { Task { await connect() } }.disabled(pasted.isEmpty)
                case .signingIn: mainButton(say("לפתוח שוב", "Open Again"), action: signInWithPlan)
                case .failed: mainButton(pasted.isEmpty ? say("לנסות שוב", "Try Again") : say("חיבור", "Connect")) { Task { if pasted.isEmpty { await check() } else { await connect() } } }
                case .ready: mainButton(say("המשך", "Continue"), action: next)
                }
            case .permissions:
                mainButton(missing == nil ? say("מתחילים", "Start") : say("המשך", "Continue")) { if let missing { ask(missing) } else { finish() } }
            }
            // "Later", where something can wait.
            Button(needsReopen ? say("כבר אישרתי, לפתוח מחדש", "Already Allowed, Reopen") : say("אחר כך", "Not Now")) {
                if needsReopen { Self.reopen() } else { next() }
            }
                .buttonStyle(.plain).foregroundStyle(.secondary)
                .opacity(canWait ? 1 : 0).disabled(!canWait)
        }
    }

    private var canWait: Bool {
        switch step {
        case .brain: brain != .ready
        case .permissions: missing != nil
        default: false
        }
    }

    private func next() {
        guard let after = Step(rawValue: step.rawValue + 1) else { finish(); return }
        go(to: after)
    }

    private func back() {
        if let before = Step(rawValue: step.rawValue - 1) { go(to: before) }
    }

    private func go(to other: Step) {
        // (A sign-in in the browser that was left open is over.)
        signIn.cancel()
        if brain == .signingIn { brain = .noKey }
        // Left in the middle of a check: it is made again when the step is back.
        if brain == .trying { brain = .checking }
        step = other
    }

    // MARK: The brain

    private var kind: ProviderKind { model.settings.provider.kind }
    private var offersPlan: Bool { kind == .codex && !byKey }
    private var onPlan: Bool { kind == .codex && plan.isWanted }

    private var chooser: some View {
        let name = Brand.name(kind), maker = Brand.maker(kind), program = kind == .codex ? "Codex" : "Claude Code"
        let (title, text): (String, String) = switch brain {
        case .checking: (say("בוחרים מוח", "Choose a brain"), say("עוד רגע.", "One moment."))
        case .missing: (say("\(name) עוד לא מותקן", "\(name) is not installed yet"), kind == .codex
            ? say("ייפתח חלון מסוף שמתקין את Codex מהאתר של OpenAI. אחר כך מתחברים.", "A Terminal window installs Codex from OpenAI’s site. Then you sign in.")
            : say("ייפתח חלון מסוף שמתקין את \(program) מהאתר של \(maker). אחר כך מוסיפים מפתח.", "A Terminal window installs \(program) from \(maker)’s site. Then you add a key."))
        case .waiting: (say("ממתין להתקנה", "Waiting for the installation"), say("כשהיא תסתיים, המסך הזה ימשיך לבד.", "When it is done, this window goes on by itself."))
        case .noKey where offersPlan: (say("משתמשים במנוי ChatGPT שלך", "Use your ChatGPT plan"), say("מאשרים בדפדפן, בדף של OpenAI. בלי מפתח, ולפי המגבלות של המנוי. Kitte עצמו חינם.", "You approve it in the browser, on OpenAI’s page. No key, and the limits of your plan apply. Kitte itself is free."))
        case .signingIn: (say("ממשיכים בדפדפן", "Go on in the browser"), say("אחרי האישור בדף של OpenAI, המסך הזה ימשיך לבד.", "After you approve on OpenAI’s page, this window goes on by itself."))
        case .noKey: (say("מדביקים מפתח API", "Paste an API key"), say("יוצרים אותו באתר של \(maker), ומשלמים ישירות להם לפי שימוש.", "Make it on \(maker)’s site. You pay them for what you use."))
        case .trying: (say("בודק ש-\(name) עונה", "Checking that \(name) answers"), say("עוד רגע.", "One moment."))
        case .ready where onPlan: (say("Kitte משתמש במנוי ChatGPT שלך", "You’re using your ChatGPT plan"), PlanRow.meaning)
        case .failed where onPlan: (say("\(name) לא עונה", "\(name) does not answer"), say("ההתחברות תקינה, אבל לא הגיעה תשובה. אולי הגעת למגבלת השימוש במנוי.", "The sign-in is fine, but no answer came. You may have reached your plan’s limit."))
        case .ready: (say("\(name) מחובר", "\(name) is connected"), say("המפתח שמור ב-Keychain של המק. השימוש מחויב בחשבון שלך ב-\(maker).", "The key is kept in your Mac’s Keychain. Use is billed to your \(maker) account."))
        case .failed: (say("\(name) לא עונה", "\(name) does not answer"), say("המפתח תקין, אבל לא הגיעה תשובה. אולי אין קרדיט בחשבון ב-\(maker).", "The key is fine, but no answer came. The \(maker) account may have no credit."))
        }
        let asks = brain == .noKey && !offersPlan || brain == .failed && !onPlan
        return VStack(spacing: 0) {
            page(picture: .brain, title: title, text: text, note: asks ? nil : brain == .noKey || brain == .signingIn
                ? say("Kitte הוא פרויקט עצמאי, ולא מוצר של OpenAI. השימוש במנוי לפי התנאים שלה.", "Kitte is independent, not an OpenAI product. OpenAI’s terms apply.")
                : say("אפשר להחליף בכל רגע בהגדרות.", "You can change it any time in Settings."))
            if asks { KeyField(kind: kind, pasted: $pasted, problem: problem).padding(.bottom, kind == .codex ? 8 : 14) }
            if brain == .noKey, offersPlan, let told = signIn.problem { Text(AppLanguage.mark + told).font(.callout).foregroundStyle(.red).multilineTextAlignment(.center).padding(.bottom, 10) }
            Group {
                if brain == .noKey, kind == .codex {
                    Button(offersPlan ? say("או עם מפתח API", "Or with an API key") : say("או עם מנוי ChatGPT", "Or with your ChatGPT plan")) { byKey.toggle(); problem = nil }.buttonStyle(.link)
                } else if onPlan, brain == .ready || brain == .failed {
                    Link(say("ניהול השימוש ב-ChatGPT", "Manage usage in ChatGPT"), destination: ChatGPTPlan.usagePage)
                }
            }
            .font(.callout).pointerStyle(.link).padding(.bottom, 14)
        }
    }

    private func signInWithPlan() {
        brain = .signingIn
        signIn.begin(plan) {
            PlanRow.wasTold()
            model.brainKeyChanged()
            Task { await check() }
        }
    }

    private func choose(_ kind: ProviderKind) {
        guard kind != self.kind else { return }
        signIn.cancel()
        byKey = false
        model.settings.provider = ProviderConfig.defaults(for: kind)
        pasted = ""
        problem = nil
        Task { await check() }
    }

    private func install() {
        BrainInstaller.open(kind)
        brain = .waiting
    }

    private func connect() async {
        let asked = kind, before = brain
        brain = .trying
        let answer = await BrainKey.take(pasted, for: asked)
        guard asked == kind else { return }
        problem = answer
        guard problem == nil else { brain = before; return }
        pasted = ""
        model.brainKeyChanged()
        await check()
    }

    /// While a step waits for something outside Kitte, look for it.
    private func watch() async {
        if step == .brain, brain == .checking {
            // Only Codex is here: start from it.
            if kind == .claudeCode, !BrainStatus.isInstalled(.claudeCode), BrainStatus.isInstalled(.codex) { choose(.codex) } else { await check() }
        }
        while !Task.isCancelled {
            try? await Task.sleep(for: .seconds(step == .brain ? 2.5 : 1))
            guard !Task.isCancelled else { return }
            if step == .brain, brain == .waiting {
                if BrainStatus.isInstalled(kind) { await check() }
            }
            // (It ended without a sign-in: why is told under the button's page.)
            if step == .brain, brain == .signingIn, !signIn.waiting, signIn.problem != nil { brain = .noKey }
            if step == .permissions { model.refreshPermissions(); tick += 1 }
        }
    }

    private func check() async {
        let asked = kind
        brain = .checking
        let status = await BrainStatus.check(asked)
        // (Another one was chosen meanwhile: this answer is not about it.)
        guard asked == kind else { return }
        switch status {
        case .missing: brain = .missing
        case .noKey: brain = .noKey
        case .ready, .unknown:
            // A real question: the account may lack this model, or credit.
            brain = .trying
            let answered = await BrainStatus.answering(model.settings.provider)
            guard asked == kind else { return }
            if let answered {
                if answered != model.settings.provider.model { model.settings.provider.model = answered }
                brain = .ready
            } else { brain = .failed }
        }
    }

    // MARK: Permissions

    private var missing: Permissions.Kind? {
        _ = tick
        return Permissions.Kind.allCases.first { $0.state != .granted }
    }

    /// Screen recording counts only after Kitte is opened again.
    private var needsReopen: Bool { step == .permissions && missing == .screen && asked.contains(.screen) }

    private var permissionsTitle: String {
        _ = tick
        return switch Permissions.Kind.allCases.count(where: { $0.state != .granted }) {
        case 0: say("כל האישורים ניתנו", "All permissions given")
        case 1: say("עוד אישור אחד", "One permission left")
        case 2: say("עוד שני אישורים", "Two permissions left")
        case 3: say("עוד שלושה אישורים", "Three permissions left")
        default: say("עוד ארבעה אישורים", "Four permissions left")
        }
    }

    private var permissions: some View {
        VStack(spacing: 10) {
            Text(permissionsTitle).font(.title.weight(.bold))
            Text(AppLanguage.mark + (say("macOS ישאל על כל אחד בנפרד. אפשר לבטל אותם בכל רגע בהגדרות המערכת.", "macOS asks about each one. You can take them back any time in System Settings.")))
                .font(.title3).foregroundStyle(.secondary)
            VStack(spacing: 0) {
                ForEach(Permissions.Kind.allCases, id: \.self) { kind in
                    HStack(spacing: 12) {
                        Image(systemName: kind.symbol).font(.title3).frame(width: 26).foregroundStyle(kind == missing ? Color.accentColor : .secondary)
                        VStack(alignment: .leading, spacing: 1) {
                            Text(kind.title).fontWeight(kind == missing ? .semibold : .regular)
                            Text(AppLanguage.mark + (kind == missing ? kind.explained : kind.why)).font(.callout).foregroundStyle(.secondary)
                                .fixedSize(horizontal: false, vertical: true)
                        }
                        Spacer(minLength: 8)
                        Image(systemName: kind.state == .granted ? "checkmark.circle.fill" : "circle")
                            .font(.title3).foregroundStyle(kind.state == .granted ? Color.green : Color.primary.opacity(0.2))
                    }
                    .padding(.vertical, 11)
                    if kind != Permissions.Kind.allCases.last { Divider() }
                }
            }
            .padding(.horizontal, 16)
            .background(Color.primary.opacity(0.05), in: .rect(cornerRadius: 14, style: .continuous))
            .padding(.top, 10)
            // The last choice, once nothing else is waiting.
            if missing == nil {
                LoginItemToggle(wide: true).toggleStyle(.switch)
                    .padding(.horizontal, 16).padding(.vertical, 11)
                    .background(Color.primary.opacity(0.05), in: .rect(cornerRadius: 14, style: .continuous))
            }
            Spacer(minLength: 0)
        }
        .multilineTextAlignment(.center)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    /// The first time macOS asks; after that only its Settings can change it.
    private func ask(_ kind: Permissions.Kind) {
        if asked.insert(kind).inserted, kind.state == .notDetermined || kind == .screen || kind == .control {
            kind.request()
            if kind == .screen || kind == .control { PermissionGuide.shared.show(kind) }
        } else {
            Permissions.openSettings(kind.anchor)
            PermissionGuide.shared.show(kind)
        }
    }

    // MARK: Where Kitte runs from

    /// Opened from the disk image, or moved aside by macOS: permissions would not last.
    static var inWrongPlace: Bool {
        let path = Bundle.main.bundlePath
        return path.hasPrefix("/Volumes/") || path.contains("/AppTranslocation/")
    }

    static func reopen() {
        openAgainAfterQuit()
        // Not from inside a task: quitting waits for the closing sound.
        RunLoop.main.perform { MainActor.assumeIsolated { NSApp.terminate(nil) } }
    }

    static func openAgainAfterQuit() {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/sh")
        // Once this copy is really gone: `open` would only bring it forward.
        // The same if macOS was quicker to open it again.
        p.arguments = ["-c", "while /bin/kill -0 $1 2>/dev/null; do sleep 0.2; done; sleep 0.8; /usr/bin/pgrep -qf \"$0/Contents/MacOS/\" || /usr/bin/open \"$0\"", Bundle.main.bundlePath, String(getpid())]
        try? p.run()
    }
}

/// Installs Claude Code or Codex when it is missing: a Terminal window runs
/// the maker's own installer. Kitte works with it through an API key, so there
/// is nothing to sign in to.
enum BrainInstaller {
    static func script(_ kind: ProviderKind) -> String {
        let (name, from, installer) = kind == .codex
            ? ("Codex", "chatgpt.com", "curl -fsSL https://chatgpt.com/codex/install.sh | sh")
            : ("Claude Code", "claude.ai", "curl -fsSL https://claude.ai/install.sh | bash")
        return """
        #!/bin/bash
        set -o pipefail
        clear
        echo "Installing \(name) from \(from) ..."
        \(installer) || { echo; echo "The installation did not finish. Check the internet connection and try again."; exit 1; }
        echo
        echo "Done. No need to sign in here: close this window and go back to Kitte."
        """
    }

    static func open(_ kind: ProviderKind) {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("Install \(Brand.name(kind)).command")
        do {
            try script(kind).write(to: url, atomically: true, encoding: .utf8)
            try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: url.path)
        } catch { return }
        let terminal = URL(fileURLWithPath: "/System/Applications/Utilities/Terminal.app")
        NSWorkspace.shared.open([url], withApplicationAt: terminal, configuration: NSWorkspace.OpenConfiguration())
    }
}

/// Where a key is pasted, what is wrong with it, and where to get one.
struct KeyField: View {
    let kind: ProviderKind
    @Binding var pasted: String
    var problem: String?
    var submit: () -> Void = {}

    var body: some View {
        VStack(spacing: 7) {
            SecureField(say("מפתח API", "API key"), text: $pasted, prompt: Text(verbatim: kind == .codex ? "sk-…" : "sk-ant-…"))
                .labelsHidden().textFieldStyle(.roundedBorder).controlSize(.large)
                .environment(\.layoutDirection, .leftToRight)
                .onSubmit(submit)
            if let problem { Text(AppLanguage.mark + problem).font(.callout).foregroundStyle(.red).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true) }
            Link(say("יצירת מפתח באתר של \(Brand.maker(kind))", "Make a key on \(Brand.maker(kind))’s site"), destination: BrainKey.page(kind)).font(.callout).pointerStyle(.link)
        }
        .frame(maxWidth: 380)
    }
}

/// What else it can do: three examples, one after another. A click on a
/// sentence shows its own.
struct MoreAbilities: View {
    static let shown: [Ability] = [.text, .tell, .teach]
    @State var at = 0
    @Environment(\.accessibilityReduceMotion) private var still

    var body: some View {
        VStack(spacing: 10) {
            ZStack { KitteScenePlayer(kind: Self.shown[at].scene, width: WelcomePicture.size.width).id(at).transition(.opacity) }.padding(.bottom, 12)
            Text(AppLanguage.mark + say("ועוד דברים שאפשר להגיד", "More things to say")).font(.title.weight(.bold))
            VStack(spacing: 5) {
                ForEach(Self.shown.indices, id: \.self) { i in
                    let a = Self.shown[i]
                    Button { at = i } label: {
                        Text(AppLanguage.mark + say("״\(a.example)״", "“\(a.example)”") + (a == .text ? say(" · על טקסט מסומן", " · on selected text") : ""))
                            .font(.title3.weight(i == at ? .semibold : .regular))
                            .foregroundStyle(i == at ? .primary : .secondary)
                            .contentShape(.rect)
                    }
                    .buttonStyle(.plain)
                    .accessibilityHint(Text(a.line))
                    .accessibilityAddTraits(i == at ? .isSelected : [])
                }
            }
            Text(AppLanguage.mark + say("לכל הדוגמאות, בכל רגע: ״מה אתה יודע לעשות?״", "For all the examples, at any time: “What can you do?”")).font(.callout).foregroundStyle(.tertiary).padding(.top, 2)
            Spacer(minLength: 0)
        }
        .multilineTextAlignment(.center)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .animation(.easeInOut(duration: 0.35), value: at)
        .task(id: at) {
            guard !still else { return }
            try? await Task.sleep(for: .seconds(Self.shown[at].scene.seconds))
            if !Task.isCancelled { at = (at + 1) % Self.shown.count }
        }
    }
}
