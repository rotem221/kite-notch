import KitteKit
import SwiftUI
import AppKit
import UniformTypeIdentifiers

/// The settings by subject, with the subjects always at the side: one click to
/// each, and nothing hidden behind another page.
struct SettingsView: View {
    enum Page: String, CaseIterable, Identifiable {
        case general, voice, brain, approvals, memory, about
        var id: String { rawValue }

        var title: String {
            switch self {
            case .general: say("כללי", "General")
            case .voice: say("דיבור", "Voice")
            case .brain: say("מוח", "Brain")
            case .approvals: say("אישורים", "Approvals")
            case .memory: say("זיכרון", "Memory")
            case .about: say("אודות", "About")
            }
        }
        /// Plain lines in one colour; the page about Kitte has the kite itself.
        var symbol: String? {
            switch self {
            case .general: "gearshape"
            case .voice: "mic"
            case .brain: "brain"
            case .approvals: "hand.raised"
            case .memory: "book.closed"
            case .about: nil
            }
        }
    }
    /// The kite as a symbol, so that the sidebar colours it like the others.
    private static let kite: NSImage = {
        let image = NSImage(size: CGSize(width: 22, height: 18), flipped: true) { rect in
            guard let context = NSGraphicsContext.current?.cgContext else { return false }
            context.addPath(KiteGlyph.cgPath(in: rect))
            context.fillPath()
            return true
        }
        image.isTemplate = true
        return image
    }()

    static let size = CGSize(width: 680, height: 590)
    private static let side: CGFloat = 178

    @Bindable var model: AppModel
    @State private var page: Page
    private let plan: ChatGPTPlan

    init(model: AppModel, page: Page = .general, plan: ChatGPTPlan = .shared) {
        self.plan = plan
        self.model = model
        _page = State(initialValue: page)
    }

    var body: some View {
        HStack(spacing: 0) {
            sidebar
            VStack(spacing: 0) {
                Text(page.title).font(.system(size: 17, weight: .semibold)).accessibilityAddTraits(.isHeader)
                    .frame(maxWidth: .infinity, minHeight: 52, alignment: .center)
                content.id(page)
            }
        }
        .scrollContentBackground(.hidden)
        .ignoresSafeArea()
        .frame(width: Self.size.width, height: Self.size.height)
        .environment(\.layoutDirection, AppLanguage.current.direction)
    }

    /// One pane of glass, as in the Mac's own settings.
    private var sidebar: some View {
        List(selection: Binding { page } set: { if let new = $0 { page = new } }) {
            ForEach(Page.allCases) { item in
                Label {
                    // Said here: the list leaves the first page bold after another is chosen.
                    Text(item.title).fontWeight(item == page ? .semibold : .regular)
                } icon: {
                    Group {
                        if let symbol = item.symbol { Image(systemName: symbol).font(.system(size: 14)) } else { Image(nsImage: Self.kite) }
                    }
                    .foregroundStyle(Color.primary).frame(width: 22, height: 22)
                }
                .padding(.vertical, 3)
                .tag(item)
            }
        }
        .listStyle(.sidebar)
        // Under the window's own buttons.
        .padding(.top, 34)
        .frame(width: Self.side)
        .glassEffect(.regular, in: .rect(cornerRadius: 18))
        .padding(8)
    }

    @ViewBuilder private var content: some View {
        switch page {
        case .general: GeneralSettings(model: model)
        case .voice: VoiceSettings(model: model)
        case .brain: Form { ModelSection(model: model, plan: plan) }.formStyle(.grouped)
        case .approvals: ApprovalSettings(model: model)
        case .memory: MemorySettings(model: model)
        case .about: AboutView()
        }
    }
}

private func toggle(_ title: String, _ detail: String?, _ isOn: Binding<Bool>) -> some View {
    Toggle(isOn: isOn) {
        Text(title)
        if let detail { Text(detail) }
    }
}

// MARK: - General

private struct GeneralSettings: View {
    @Bindable var model: AppModel

    var body: some View {
        Form {
            if !model.missingPermissions.isEmpty {
                HStack {
                    Label(say("חסר אישור: \(model.missingPermissions.joined(separator: ", "))", "Missing permission: \(model.missingPermissions.joined(separator: ", "))"), systemImage: "exclamationmark.triangle.fill")
                        .symbolRenderingMode(.multicolor)
                    Spacer()
                    Button(say("השלמה", "Finish")) { AppDelegate.shared?.showWelcome(at: .permissions) }
                }
            }
            Section {
                Picker(say("שפה", "Language"), selection: $model.settings.language) {
                    ForEach(AppLanguage.allCases) { Text($0.title).tag($0) }
                }
                LoginItemToggle()
                Toggle(say("צלילים", "Sounds"), isOn: $model.settings.soundsEnabled)
            }
            Section {
                LabeledContent(say("איך זה עובד", "How It Works")) {
                    Button(say("פתיחת המדריך", "Open the Guide")) { model.openGuideFromMenu() }
                }
            }
            Section(say("עדכונים", "Updates")) { UpdateRow(model: model) }
            PermissionSection(model: model)
        }
        .formStyle(.grouped)
    }
}

// MARK: - Voice

private struct VoiceSettings: View {
    @Bindable var model: AppModel

    var body: some View {
        Form {
            Section {
                Picker(say("שפת הדיבור", "Speech language"), selection: $model.settings.voiceLocale) {
                    Text("עברית").tag("he-IL")
                    Text("English").tag("en-US")
                    if model.settings.voiceLocale == "en-GB" { Text("English (UK)").tag("en-GB") }
                }
                Toggle(say("הקשבה רציפה", "Keep listening"), isOn: $model.settings.alwaysListen)
                ListenShortcutRow(model: model)
            }
            MicrophoneSection()
        }
        .formStyle(.grouped)
    }
}

/// How loud the Mac makes the microphone. Other apps turn it down too, so it
/// is read again while it is on the screen.
private struct MicrophoneSection: View {
    @State private var level = MicInput.level

    var body: some View {
        if let level {
            Section {
                LabeledContent(say("עוצמת המיקרופון", "Microphone level")) {
                    HStack(spacing: 10) {
                        Slider(value: Binding { level } set: { MicInput.set($0); self.level = $0 }, in: 0...1)
                            .frame(width: 150).accessibilityLabel(say("עוצמת המיקרופון", "Microphone level"))
                        Text("\(MicVolume.percent(level))%").monospacedDigit().foregroundStyle(.secondary).frame(width: 42, alignment: .trailing)
                    }
                }
            } footer: {
                Text(MicVolume.isLow(level)
                    ? say("המיקרופון מונמך, ו־Kitte עלול לשמוע פחות טוב. מומלץ בערך \(MicVolume.percent(MicVolume.good))%.", "The microphone is turned down, and Kitte may hear you less well. About \(MicVolume.percent(MicVolume.good))% is best.")
                    : say("אפליקציות שיחה והכתבה מנמיכות אותו לפעמים. כשזה מפריע, Kitte יציע להעלות.", "Apps for calls and dictation sometimes turn it down. When that gets in the way, Kitte offers to raise it."))
                    .font(.caption).foregroundStyle(.secondary)
            }
            .task {
                while !Task.isCancelled {
                    try? await Task.sleep(for: .seconds(1))
                    if let now = MicInput.level, abs(now - (self.level ?? 0)) > 0.005 { self.level = now }
                }
            }
        }
    }
}

// MARK: - Approvals

private struct ApprovalSettings: View {
    @Bindable var model: AppModel
    @State private var askingOpen = false

    /// The open mode is turned on only after its warning.
    private var mode: Binding<ConfirmationMode> {
        Binding { model.settings.policy.mode } set: { new in
            if new == .open { askingOpen = true } else { model.settings.policy.mode = new }
        }
    }

    var body: some View {
        Form {
            Section {
                Picker(selection: mode) {
                    Text(say("תמיד", "Always")).tag(ConfirmationMode.everyAction)
                    Text(say("רק ברגישות", "Only for sensitive ones")).tag(ConfirmationMode.riskyOnly)
                    Text(say("רק במסוכנות", "Only for dangerous ones")).tag(ConfirmationMode.autonomous)
                    Divider()
                    Text(say("אף פעם (מצב פתוח)", "Never (open mode)")).tag(ConfirmationMode.open)
                } label: {
                    Text(say("אישור לפני פעולה", "Ask before acting"))
                    if model.settings.policy.mode == .open { Text(say("לא שואל לפני שום פעולה", "Does not ask before any action")) }
                }
                // Kitte itself must not be able to turn approvals off while it works.
                .disabled(model.isRunning)
                .alert(say("להפעיל מצב פתוח?", "Turn on open mode?"), isPresented: $askingOpen) {
                    Button(say("הפעלה", "Turn On"), role: .destructive) { if !model.isRunning { model.settings.policy.mode = .open } }
                    Button(say("ביטול", "Cancel"), role: .cancel) {}
                } message: {
                    Text(say("כל מה שתבקש יבוצע בלי לשאול: גם שליחה, מחיקה, תשלום ופקודות. Kitte יכול לטעות, ולא הכול אפשר לבטל.", "Everything you ask for is done without asking: sending, deleting, paying and commands too. Kitte can make mistakes, and not everything can be undone."))
                }
                toggle(say("שמירה, סגירת חלון וביטול בלי אישור", "Save, close a window and undo without asking"), nil, $model.settings.policy.everydayWithoutAsking)
                toggle(say("מצב הדמיה", "Simulation"), say("רק מראה מה היה קורה, בלי לבצע", "Only shows what would happen"), $model.settings.dryRun)
            }
            SafetySections(model: model)
        }
        .formStyle(.grouped)
    }
}

/// The version, and one button that fits the moment.
private struct UpdateRow: View {
    let model: AppModel
    private let updater = Updater.shared

    var body: some View {
        HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                if let detail { Text(AppLanguage.mark + detail).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true) }
            }
            Spacer(minLength: 8)
            switch updater.phase {
            case .checking, .installing: ProgressView().controlSize(.small)
            case .downloading(let part): ProgressView(value: part).frame(width: 90)
            case .available(let release):
                Button(say("עדכון", "Update")) { Task { await updater.install(release, busy: { model.isRunning }) { WelcomeView.reopen() } } }.buttonStyle(.borderedProminent)
            default: Button(say("בדיקת עדכון", "Check for Updates")) { Task { await updater.check() } }
            }
        }
    }

    private var title: String {
        switch updater.phase {
        case .available(let r): say("יש גרסה חדשה: \(r.version)", "New version: \(r.version)")
        case .downloading: say("מוריד את העדכון", "Downloading the update")
        case .installing: say("מתקין", "Installing")
        default: say("גרסה \(updater.version)", "Version \(updater.version)")
        }
    }

    private var detail: String? {
        switch updater.phase {
        case .current: say("זו הגרסה האחרונה.", "This is the latest version.")
        case .available: Updater.isRelease ? say("Kitte ייסגר לרגע וייפתח מחדש.", "Kitte closes for a moment and reopens.") : say("העותק הזה נבנה מהקוד. ייפתח דף הגרסה.", "This copy was built from the code. The version's page will open.")
        case .failed(let why): why
        default: nil
        }
    }
}

// MARK: - Brain

private struct ModelSection: View {
    @Bindable var model: AppModel
    @State private var status: BrainStatus?
    @State private var codexModels: [CodexServer.Model] = []
    let plan: ChatGPTPlan

    private var kind: ProviderKind { model.settings.provider.kind }

    var body: some View {
        Section {
            Picker(say("מוח", "Brain"), selection: $model.settings.provider.kind) {
                ForEach(ProviderKind.allCases) { kind in
                    Label { Text(Brand.name(kind)) } icon: { Brand.icon(kind) }.tag(kind)
                }
            }
            .onChange(of: kind) { _, kind in model.settings.provider = ProviderConfig.defaults(for: kind) }
            if status == .missing { Button(say("התקנה", "Install")) { BrainInstaller.open(kind) } }
            if kind == .codex { PlanRow(model: model, plan: plan) { Task { await look() } } }
            // (On a plan no key is used, so none is asked for.)
            if kind != .codex || !plan.isWanted { KeyRow(model: model, kind: kind) { Task { await look() } }.id(kind) }
            Picker(say("מודל", "Model"), selection: $model.settings.provider.model) {
                ForEach(models, id: \.id) { Text($0.name).tag($0.id) }
                let mine = model.settings.provider.model
                if !models.contains(where: { $0.id == mine }) { Text(mine).tag(mine) }
            }
            toggle(say("מודל לפי הבקשה", "Model by request"), say("פעולה קצרה: מודל מהיר. משימה גדולה: המודל שלמעלה, עם יותר חשיבה", "A short action: a fast model. A big task: the model above, with more thinking"), $model.settings.smartModel)
            Picker(say("עומק חשיבה", "Thinking"), selection: $model.settings.provider.effort) {
                Text(say("נמוך", "Low")).tag("low")
                Text(say("בינוני", "Medium")).tag("medium")
                Text(say("גבוה", "High")).tag("high")
                Text(say("גבוה מאוד", "Very High")).tag("xhigh")
                Text(say("מקסימלי", "Maximum")).tag("max")
            }
        } footer: {
            Text(footer).font(.caption).foregroundStyle(.secondary)
        }
        .task(id: kind) {
            status = nil
            await look()
            // Its installer runs in a window of its own: looked for until it is here.
            while status == .missing, !Task.isCancelled {
                try? await Task.sleep(for: .seconds(3))
                guard !Task.isCancelled else { return }
                await look()
            }
        }
    }

    private func look() async {
        let asked = kind
        let now = await BrainStatus.check(asked)
        guard asked == kind else { return }
        status = now
        if asked == .codex, now == .ready { codexModels = await CodexServer.shared.models() }
    }

    private var models: [(id: String, name: String)] {
        kind == .codex
            ? [("", say("אוטומטי", "Automatic"))] + codexModels.map { ($0.id, $0.name) }
            : [("claude-opus-5-6", "Opus 5.6"), ("claude-sonnet-5-6", "Sonnet 5.6"), ("claude-fable-5-2", "Fable 5.2")]
    }

    private var footer: String {
        kind == .codex
            ? (plan.isWanted ? say("דרך Codex שבמחשב, עם מנוי ChatGPT שלך. Kitte עצמו חינם. ", "Through Codex on this Mac, with your ChatGPT plan. Kitte itself is free. ")
                : say("דרך Codex שבמחשב, עם מנוי ChatGPT או מפתח API שלך. במפתח התשלום לפי שימוש, ישירות ל-OpenAI. ", "Through Codex on this Mac, with your ChatGPT plan or your API key. With a key you pay OpenAI directly for what you use. "))
                + say("הכלים של Codex עצמו כבויים, ו-Kitte פועל באותם גבולות. שינויים חלים מהמשימה הבאה.", "Codex’s own tools are off, and Kitte keeps the same limits. Changes apply from the next task.")
            : say("דרך Claude Code שבמחשב, עם מפתח ה-API שלך. התשלום לפי שימוש, ישירות ל-Anthropic. שינויים חלים מהמשימה הבאה.", "Through Claude Code on this Mac, with your API key. You pay Anthropic directly for what you use. Changes apply from the next task.")
    }
}

/// The key of the chosen brain: there is one (its end is shown), or a place
/// to paste it.
private struct KeyRow: View {
    let model: AppModel
    let kind: ProviderKind
    let changed: () -> Void
    @State private var hint: String?
    @State private var replacing = false
    @State private var pasted = ""
    @State private var problem: String?
    @State private var checking = false

    var body: some View {
        Group {
            if let hint, !replacing {
                LabeledContent(say("מפתח API", "API key")) {
                    HStack(spacing: 8) {
                        Text(verbatim: hint).foregroundStyle(.secondary).environment(\.layoutDirection, .leftToRight)
                        Button(say("החלפה", "Replace")) { replacing = true }
                        Button(say("הסרה", "Remove")) { BrainKey.save(nil, for: kind); done() }
                    }
                }
            } else {
                VStack(spacing: 10) {
                    KeyField(kind: kind, pasted: $pasted, problem: problem, submit: keep)
                    HStack {
                        if hint != nil { Button(say("ביטול", "Cancel")) { replacing = false; pasted = ""; problem = nil } }
                        Button(say("שמירת המפתח", "Save Key"), action: keep).buttonStyle(.borderedProminent).disabled(pasted.isEmpty)
                        if checking { ProgressView().controlSize(.small) }
                    }
                }
                .frame(maxWidth: .infinity).padding(.vertical, 4)
            }
        }
        // (A task that is running keeps the key it began with.)
        .disabled(model.isRunning || checking)
        .onAppear { hint = BrainKey.read(kind).map(BrainKey.hint) }
    }

    private func keep() {
        guard !pasted.isEmpty, !checking else { return }
        checking = true
        Task {
            problem = await BrainKey.take(pasted, for: kind)
            checking = false
            if problem == nil { done() }
        }
    }

    private func done() {
        hint = BrainKey.read(kind).map(BrainKey.hint)
        replacing = false
        pasted = ""
        problem = nil
        model.brainKeyChanged()
        changed()
    }
}

private struct SafetySections: View {
    @Bindable var model: AppModel

    var body: some View {
        Group {
            Section {
                AppList(ids: $model.settings.policy.sensitiveApps)
            } header: {
                Text(say("אפליקציות רגישות", "Sensitive apps"))
            } footer: {
                Text(AppLanguage.mark + say("Kitte שואל פעם אחת לפני שהוא עובד בהן, ושוב לפני שליחה, מחיקה או תשלום.", "Kitte asks once before it works in them, and again before sending, deleting or paying.")).font(.caption).foregroundStyle(.secondary)
            }
            Section {
                AppList(ids: $model.settings.policy.blockedApps)
            } header: {
                Text(say("אפליקציות חסומות", "Blocked apps"))
            } footer: {
                Text(AppLanguage.mark + say("Kitte לא פועל בהן בכלל.", "Kitte does not act in them at all.")).font(.caption).foregroundStyle(.secondary)
            }
        }
    }
}

/// Apps shown by name and icon; added from the running apps or from the
/// Applications folder (no bundle IDs to type).
private struct AppList: View {
    @Binding var ids: [String]

    var body: some View {
        ForEach(ids.filter(Self.isShown), id: \.self) { id in
            HStack(spacing: 8) {
                Image(nsImage: Self.icon(id)).resizable().frame(width: 18, height: 18)
                Text(Self.name(id))
                Spacer()
                Button { ids.removeAll { $0 == id } } label: { Image(systemName: "minus.circle").roomToHit() }
                    .buttonStyle(.plain).foregroundStyle(.secondary).help(say("הסר", "Remove")).accessibilityLabel(say("הסר", "Remove") + " " + Self.name(id))
            }
        }
        Menu(say("הוסף אפליקציה", "Add App")) {
            ForEach(Self.runningApps().filter { !ids.contains($0.id) }, id: \.id) { app in
                Button(app.name) { ids.append(app.id) }
            }
            Divider()
            Button(say("בחר מתיקיית היישומים…", "Choose from Applications…")) { pick() }
        }
        .fixedSize()
    }

    private func pick() {
        let panel = NSOpenPanel()
        panel.directoryURL = URL(fileURLWithPath: "/Applications")
        panel.allowedContentTypes = [.application]
        panel.allowsMultipleSelection = true
        guard panel.runModal() == .OK else { return }
        for url in panel.urls {
            if let id = Bundle(url: url)?.bundleIdentifier, !ids.contains(id) { ids.append(id) }
        }
    }

    /// Apps that are not on this Mac stay in the list (they still apply)
    /// but are not shown.
    static func isShown(_ id: String) -> Bool {
        guard NSWorkspace.shared.urlForApplication(withBundleIdentifier: id) != nil else { return false }
        return !name(id).contains("Placeholder")
    }

    static func runningApps() -> [(id: String, name: String)] {
        NSWorkspace.shared.runningApplications
            .filter { $0.activationPolicy == .regular && $0.bundleIdentifier != Bundle.main.bundleIdentifier }
            .compactMap { app in app.bundleIdentifier.map { ($0, app.localizedName ?? $0) } }
            .sorted { $0.name.localizedCompare($1.name) == .orderedAscending }
    }

    static func name(_ id: String) -> String {
        guard let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: id) else { return id }
        return FileManager.default.displayName(atPath: url.path).replacingOccurrences(of: ".app", with: "")
    }

    static func icon(_ id: String) -> NSImage {
        guard let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: id) else {
            return NSImage(systemSymbolName: "app", accessibilityDescription: nil) ?? NSImage()
        }
        return NSWorkspace.shared.icon(forFile: url.path)
    }
}

private struct NotesSection: View {
    @Bindable var model: AppModel
    @State private var draft = ""

    var body: some View {
        Section {
            ForEach($model.settings.contextNotes) { $note in
                HStack {
                    Toggle(note.text, isOn: $note.enabled).labelsHidden()
                    TextField(say("מה לזכור", "What to remember"), text: $note.text).labelsHidden().typedByLanguage()
                    Button { model.settings.contextNotes.removeAll { $0.id == note.id } } label: { Image(systemName: "trash").roomToHit() }
                        .buttonStyle(.plain).foregroundStyle(.secondary).help(say("מחק", "Delete")).accessibilityLabel(say("מחק", "Delete") + ": " + note.text)
                }
            }
            HStack {
                TextField(say("מה לזכור", "What to remember"), text: $draft, prompt: Text(say("למשל: הדפדפן המועדף שלי הוא Safari", "For example: my preferred browser is Safari")))
                    .labelsHidden().typedByLanguage()
                    .onSubmit(add)
                Button(say("הוסף", "Add"), action: add).disabled(draft.trimmingCharacters(in: .whitespaces).isEmpty)
            }
        } header: {
            Text(say("דברים שתמיד לזכור", "Always remember"))
        } footer: {
            Text(say("בכל משימה Kitte קורא אותם. לא לשמור כאן סיסמאות.", "Kitte reads these in every task. Do not keep passwords here.")).font(.caption).foregroundStyle(.secondary)
        }
    }

    private func add() {
        let t = draft.trimmingCharacters(in: .whitespaces)
        guard !t.isEmpty else { return }
        model.settings.contextNotes.append(ContextNote(text: t))
        draft = ""
    }
}

/// What Kitte learned: about the user, from its mistakes, the paths it
/// repeats, the recent conversation, and when it is being spoken to.
/// Everything stays on this Mac; any of it can be deleted here.
private struct MemorySettings: View {
    @Bindable var model: AppModel

    private var about: [MemoryItem] { model.memory.items.filter { $0.kind != .lesson } }
    /// What the user showed is always listed; of the rest, the newest.
    private var routines: [Routine] {
        let all = model.memory.routines
        return all.filter(\.isTaught).reversed() + all.filter { !$0.isTaught }.suffix(8).reversed()
    }
    private var lessons: [MemoryItem] { model.memory.items.filter { $0.kind == .lesson } }

    var body: some View {
        Form {
            NotesSection(model: model)
            Section {
                if about.isEmpty { empty(say("עוד לא. Kitte ילמד תוך כדי עבודה, או תגיד לו \"תזכור ש…\".", "Nothing yet. Kitte learns as it works, or tell it “remember that…”.")) }
                ForEach(about) { item in row(item.text, detail: item.kind == .preference ? say("העדפה", "Preference") : say("עובדה", "Fact")) { delete(item) } }
            } header: { Text(say("מה Kitte יודע עליך", "What Kitte knows about you")) }

            Section {
                if lessons.isEmpty { empty(say("אין עדיין. כשתתקן אותו, הוא ירשום כאן מה ללמוד.", "Nothing yet. When you correct Kitte, it writes here what to learn.")) }
                ForEach(lessons) { item in row(item.text, detail: nil) { delete(item) } }
            } header: { Text(say("לקחים מטעויות", "Lessons from mistakes")) }

            Section {
                if model.memory.routines.isEmpty { empty(say("כשתבקש משהו שוב, Kitte ילך בדרך שכבר עבדה.", "When you ask for something again, Kitte takes the way that worked.")) }
                ForEach(routines) { r in
                    row(r.request, detail: r.isTaught ? say("הראית לי · \(r.steps.count) צעדים", "You showed me · \(r.steps.count) steps") : say("\(r.runs == 1 ? "פעם אחת" : "\(r.runs) פעמים") · \(Int(r.seconds.rounded())) שנ׳", "\(r.runs == 1 ? "once" : "\(r.runs) times") · \(Int(r.seconds.rounded())) sec")) {
                        model.memory.routines.removeAll { $0.id == r.id }
                        model.saveMemory()
                    }
                }
                if model.memory.routines.count > routines.count {
                    Text(say("ועוד \(model.memory.routines.count - routines.count) ישנות יותר", "and \(model.memory.routines.count - routines.count) older ones")).font(.caption).foregroundStyle(.secondary)
                }
            } header: { Text(say("דרכים שעבדו", "Ways that worked")) } footer: {
                Text(say("בקשה דומה בפעם הבאה הולכת בדרך שכבר עבדה, ומהר יותר.", "A similar request next time takes the way that worked, faster.")).font(.caption).foregroundStyle(.secondary)
            }

            Section {
                LabeledContent(say("שיחה אחרונה (30 דק׳)", "Recent conversation (30 min)")) {
                    HStack {
                        Text(say("\(model.shortTerm.entries.count) בקשות", "\(model.shortTerm.entries.count) requests")).foregroundStyle(.secondary)
                        Button(say("נקה", "Clear")) { model.clearShortTerm() }.disabled(model.shortTerm.entries.isEmpty)
                    }
                }
                LabeledContent(say("זיהוי מתי מדברים אליו", "Knowing when you talk to it")) {
                    HStack {
                        Text(model.addressLearning.examples == 0 ? say("עוד לא למד", "Nothing learned yet") : say("למד מ־\(model.addressLearning.examples) תשובות", "Learned from \(model.addressLearning.examples) answers")).foregroundStyle(.secondary)
                        Button(say("אפס", "Reset")) { model.resetAddressLearning() }.disabled(model.addressLearning.examples == 0)
                    }
                }
            } footer: {
                Text(say("הכול נשמר רק במחשב הזה. סיסמאות, קודים ומספרי כרטיס לא נשמרים לעולם.", "Everything stays on this Mac. Passwords, codes and card numbers are never kept."))
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }

    private func empty(_ text: String) -> some View {
        Text(text).font(.callout).foregroundStyle(.secondary)
    }

    private func row(_ text: String, detail: String?, delete: @escaping () -> Void) -> some View {
        HStack(alignment: .firstTextBaseline) {
            VStack(alignment: .leading, spacing: 2) {
                Text(text).lineLimit(2)
                if let detail { Text(detail).font(.caption).foregroundStyle(.secondary) }
            }
            Spacer()
            Button(action: delete) { Image(systemName: "trash").roomToHit() }
                .buttonStyle(.plain).foregroundStyle(.secondary).help(say("מחק", "Delete")).accessibilityLabel(say("מחק", "Delete") + ": " + text)
        }
    }

    private func delete(_ item: MemoryItem) {
        model.memory.items.removeAll { $0.id == item.id }
        model.saveMemory()
    }
}

private struct PermissionSection: View {
    @Bindable var model: AppModel

    var body: some View {
        Section {
            PermissionRows(model: model)
        } header: {
            Text(say("הרשאות", "Permissions"))
        }
        .id(model.permissionsVersion)
    }
}

/// The four permissions, each with its state and the way to grant it.
private struct PermissionRows: View {
    @Bindable var model: AppModel

    var body: some View {
        ForEach(Permissions.Kind.allCases, id: \.self) { kind in
            HStack {
                Image(systemName: kind.state == .granted ? "checkmark.circle.fill" : "exclamationmark.circle.fill")
                    .foregroundStyle(kind.state == .granted ? .green : .orange)
                Text(kind.title)
                Spacer()
                if kind.state != .granted { Button(say("השלמה", "Finish")) { AppDelegate.shared?.showWelcome(at: .permissions) } }
            }
        }
        .id(model.permissionsVersion)
    }
}
