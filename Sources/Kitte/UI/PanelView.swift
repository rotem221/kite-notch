import KitteKit
import SwiftUI

struct PanelView: View {
    @Bindable var model: AppModel

    var body: some View {
        VStack(spacing: 0) {
            header
            Divider().opacity(0.4)
            if model.showHistory {
                HistoryList(model: model)
            } else {
                if !model.missingPermissions.isEmpty { permissionBanner }
                if !model.plan.isEmpty { PlanView(steps: model.plan).padding(.horizontal, 12).padding(.top, 8) }
                TranscriptView(entries: model.transcript)
                if let request = model.pendingConfirmation {
                    ConfirmationCard(request: request, model: model)
                        .padding(.horizontal, 12).padding(.bottom, 8)
                } else if let question = model.pendingQuestion {
                    QuestionCard(question: question)
                        .padding(.horizontal, 12).padding(.bottom, 8)
                }
                footer
            }
        }
        .frame(minWidth: 320, minHeight: 220)
        .background(.regularMaterial)
        .clipShape(.rect(cornerRadius: 16))
        .onAppear { model.refreshPermissions() }
    }

    // MARK: Header

    private var header: some View {
        HStack(spacing: 8) {
            KiteShape().fill(Color.accentColor).frame(width: 24, height: 20)
            VStack(alignment: .leading, spacing: 0) {
                Text("Kitte").font(.headline)
                HStack(spacing: 4) {
                    Circle().fill(statusColor).frame(width: 7, height: 7)
                    Text(model.statusText).font(.caption).foregroundStyle(.secondary)
                    if model.isDryRun { Text(say("· הדמיה", "· Simulation")).font(.caption).foregroundStyle(.orange) }
                }
            }
            Spacer()
            iconButton("mic.fill", help: say("דבר", "Talk") + keys(.listen), active: model.voice.isListening) { model.toggleListening() }
            iconButton("pencil.tip.crop.circle", help: say("סמן על המסך", "Mark the screen") + keys(.draw), active: model.overlayModel.drawing) {
                model.setDrawing(!model.overlayModel.drawing)
            }
            iconButton("clock.arrow.circlepath", help: say("היסטוריית משימות", "Task history"), active: model.showHistory) { model.showHistory.toggle() }
            iconButton("plus.bubble", help: say("משימה חדשה", "New Task")) { model.newTask() }
            iconButton("gearshape", help: say("הגדרות", "Settings")) { model.panel?.openSettings() }
        }
        .padding(.horizontal, 12)
        .padding(.top, 10)
        .padding(.bottom, 8)
    }

    private var statusColor: Color {
        switch model.phase {
        case .idle: return model.isRunning ? .blue : .green
        case .thinking: return .blue
        case .acting: return .purple
        case .paused: return .yellow
        case .awaitingConfirmation, .awaitingAnswer: return .orange
        }
    }

    private func iconButton(_ symbol: String, help: String, active: Bool = false, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .frame(width: 26, height: 26)
                .foregroundStyle(active ? Color.accentColor : .primary)
                .background(active ? Color.accentColor.opacity(0.18) : .clear, in: .circle)
                .contentShape(.circle)
        }
        .buttonStyle(.plain)
        .help(help).accessibilityLabel(help)
        .accessibilityAddTraits(active ? .isSelected : [])
    }

    private var permissionBanner: some View {
        HStack {
            Image(systemName: "exclamationmark.shield.fill").foregroundStyle(.orange)
            Text(say("חסרות הרשאות: \(model.missingPermissions.joined(separator: ", "))", "Missing permissions: \(model.missingPermissions.joined(separator: ", "))"))
                .font(.caption)
            Spacer()
            Button(say("הגדרות", "Settings")) { model.panel?.openSettings() }.controlSize(.small)
        }
        .padding(8)
        .background(Color.orange.opacity(0.12), in: .rect(cornerRadius: 8))
        .padding(.horizontal, 12).padding(.top, 8)
    }

    // MARK: Footer

    private var footer: some View {
        VStack(spacing: 8) {
            if model.isRunning {
                HStack(spacing: 8) {
                    Button(role: .destructive) {
                        model.stop(reason: say("נעצר לבקשתך", "Stopped, as you asked"))
                    } label: {
                        Label(say("עצור", "Stop") + keys(.stop), systemImage: "stop.fill")
                    }
                    .buttonStyle(SolidButton(fill: SolidButton.red, wide: true))
                    Button {
                        model.togglePause()
                    } label: {
                        Image(systemName: model.phase == .paused ? "play.fill" : "pause.fill")
                    }
                    .buttonStyle(SolidButton())
                    .help(model.phase == .paused ? say("המשך", "Continue") : say("השהה", "Pause"))
                    .accessibilityLabel(model.phase == .paused ? say("המשך", "Continue") : say("השהה", "Pause"))
                }
            }
            HStack(spacing: 6) {
                TextField(placeholder, text: $model.draft, axis: .vertical)
                    .textFieldStyle(.plain)
                    .typedByLanguage()
                    .accessibilityLabel(placeholder)
                    .lineLimit(1...4)
                    .onSubmit { model.submitDraft() }
                    .padding(.horizontal, 10).padding(.vertical, 7)
                    .background(.background.opacity(0.6), in: .rect(cornerRadius: 10))
                Button {
                    model.submitDraft()
                } label: {
                    Image(systemName: "arrow.up.circle.fill").font(.title2).frame(width: 24, height: 24).contentShape(.circle)
                }
                .buttonStyle(.plain)
                .help(say("שליחה", "Send")).accessibilityLabel(say("שליחה", "Send"))
                .disabled(model.draft.trimmingCharacters(in: .whitespaces).isEmpty)
                .keyboardShortcut(.return, modifiers: .command)
            }
            if model.voice.isListening {
                Text(model.voice.partial.isEmpty ? say("מאזין… דבר עכשיו", "Listening… speak now") : say("מקשיב…", "Hearing you…"))
                    .font(.caption).foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
        }
        .padding(12)
    }

    private var placeholder: String {
        if model.pendingQuestion != nil { return say("התשובה שלך…", "Your answer…") }
        if model.pendingConfirmation != nil { return say("כן / לא / או הוראה אחרת…", "Yes / no / or something else…") }
        if model.isRunning { return say("תיקון או הוראה נוספת…", "A correction or another instruction…") }
        return model.transcript.isEmpty ? say("מה לעשות? למשל: פתח את ההגדרות והפעל מצב כהה", "What should I do? For example: open Settings and turn on Dark Mode") : say("המשך את השיחה…", "Continue the conversation…")
    }
}

// MARK: - Plan

struct PlanView: View {
    let steps: [PlanStep]

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            ForEach(steps) { step in
                HStack(spacing: 6) {
                    Image(systemName: symbol(step.status))
                        .foregroundStyle(color(step.status))
                        .font(.caption)
                    Text(step.title)
                        .font(.caption)
                        .strikethrough(step.status == .done || step.status == .skipped)
                        .foregroundStyle(step.status == .done ? .secondary : .primary)
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(10)
        .background(.quaternary.opacity(0.5), in: .rect(cornerRadius: 10))
    }

    private func symbol(_ s: PlanStep.Status) -> String {
        switch s {
        case .pending: return "circle"
        case .inProgress: return "circle.dotted.circle"
        case .done: return "checkmark.circle.fill"
        case .skipped: return "minus.circle"
        }
    }

    private func color(_ s: PlanStep.Status) -> Color {
        switch s {
        case .pending: return .secondary
        case .inProgress: return .blue
        case .done: return .green
        case .skipped: return .secondary
        }
    }
}

// MARK: - Transcript

struct TranscriptView: View {
    let entries: [TranscriptEntry]

    var body: some View {
        ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 6) {
                    if entries.isEmpty { emptyState }
                    ForEach(entries) { entry in
                        EntryRow(entry: entry).id(entry.id)
                    }
                }
                .padding(12)
            }
            .onChange(of: entries.last?.id) { _, id in
                guard let id else { return }
                withAnimation(.easeOut(duration: 0.2)) { proxy.scrollTo(id, anchor: .bottom) }
            }
        }
    }

    private var emptyState: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(say("היי! אני רואה את המסך ויכול לעבוד עליו בשבילך.", "Hi! I see the screen and can work on it for you.")).font(.callout.weight(.medium))
            Group {
                Text(say("• כתוב או אמור מה לעשות. האזנה:", "• Write or say what to do. Listening:") + keys(.listen))
                Text(AppLanguage.mark + say("• Esc פעמיים עוצר אותי מיד. גם:", "• Esc twice stops me at once. Also:") + keys(.stop))
                Text(say("• אם תזיז את העכבר או תקליד – אשהה", "• If you move the mouse or type, I pause"))
                Text(say("• סמן על המסך כדי להראות לי משהו:", "• Mark the screen to show me something:") + keys(.draw))
                Text(say("• לפני פעולות רגישות אבקש אישור", "• I ask before sensitive actions"))
            }
            .font(.caption).foregroundStyle(.secondary)
        }
        .padding(.top, 8)
    }
}

struct EntryRow: View {
    let entry: TranscriptEntry
    @State private var expanded = false

    var body: some View {
        switch entry.kind {
        case .user:
            HStack {
                Spacer(minLength: 40)
                Text(entry.text)
                    .textSelection(.enabled)
                    .padding(.horizontal, 10).padding(.vertical, 7)
                    .background(Color.accentColor.opacity(0.22), in: .rect(cornerRadius: 12))
            }
        case .assistant:
            Text(LocalizedStringKey(entry.text))
                .textSelection(.enabled)
                .padding(.horizontal, 10).padding(.vertical, 7)
                .background(.quaternary.opacity(0.6), in: .rect(cornerRadius: 12))
                .frame(maxWidth: .infinity, alignment: .leading)
        case .thinking:
            Button {
                expanded.toggle()
            } label: {
                HStack(alignment: .top, spacing: 4) {
                    Image(systemName: "brain").font(.caption2)
                    Text(entry.text).font(.caption2).lineLimit(expanded ? nil : 1)
                }
                .foregroundStyle(.secondary)
            }
            .buttonStyle(.plain)
        case .action:
            HStack(spacing: 6) {
                Image(systemName: entry.symbol ?? "cursorarrow").frame(width: 16)
                Text(entry.text).font(.caption).lineLimit(2)
                Spacer(minLength: 0)
                if (entry.risk ?? 0) > 0 {
                    Image(systemName: "exclamationmark.triangle.fill").font(.caption2)
                        .foregroundStyle((entry.risk ?? 0) > 1 ? .red : .orange)
                }
                switch entry.success {
                case .some(true): Image(systemName: "checkmark").font(.caption2).foregroundStyle(.green)
                case .some(false): Image(systemName: "xmark").font(.caption2).foregroundStyle(.red)
                case .none: ProgressView().controlSize(.mini)
                }
            }
            .foregroundStyle(.secondary)
            .padding(.horizontal, 6)
        case .notice:
            Text(entry.text).font(.caption).foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, alignment: .center)
        case .error:
            Label(entry.text, systemImage: "exclamationmark.octagon.fill")
                .font(.caption)
                .foregroundStyle(.red)
                .textSelection(.enabled)
            if ChatGPTPlan.isLimit(entry.text) {
                Button(say("ניהול השימוש ב-ChatGPT", "Manage usage in ChatGPT")) { NSWorkspace.shared.open(ChatGPTPlan.usagePage) }
                    .controlSize(.small).buttonStyle(.borderedProminent)
            }
        }
    }
}

// MARK: - Cards

struct ConfirmationCard: View {
    let request: ConfirmationRequest
    let model: AppModel

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Label { Text(request.risk == .dangerous ? say("פעולה מסוכנת – לאשר?", "A dangerous action. Approve?") : say("לאשר את הפעולה?", "Approve this action?")) } icon: {
                Image(systemName: "hand.raised.fill").foregroundStyle(request.risk == .dangerous ? .red : .orange)
            }
                .font(.callout.weight(.semibold))
            Text(request.title).font(.callout)
            if !request.detail.isEmpty { Text(request.detail).font(.caption).foregroundStyle(.secondary) }
            ForEach(request.reasons, id: \.self) { r in
                Text("• " + r).font(.caption).foregroundStyle(.secondary)
            }
            HStack {
                Button(say("אשר", "Approve")) { model.resolveConfirmation(.approve) }
                    .buttonStyle(SolidButton(fill: request.risk == .dangerous ? SolidButton.red : SolidButton.blue))
                    .keyboardShortcut(.return, modifiers: [.command, .shift])
                Button(say("דחה", "Deny")) { model.resolveConfirmation(.deny(reason: nil)) }
                    .buttonStyle(SolidButton())
                    .keyboardShortcut(.escape, modifiers: [])
                Spacer()
                Text(request.source == .model ? say("בקשת העוזר", "Kitte asks") : say("כלל בטיחות", "Safety rule")).font(.caption2).foregroundStyle(.secondary)
            }
        }
        .padding(12)
        .background(Color.orange.opacity(0.12), in: .rect(cornerRadius: 12))
        .overlay(RoundedRectangle(cornerRadius: 12).strokeBorder(Color.orange.opacity(0.5)))
    }
}

struct QuestionCard: View {
    let question: String

    var body: some View {
        Label(question, systemImage: "questionmark.bubble.fill")
            .font(.callout)
            .padding(10)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(Color.blue.opacity(0.12), in: .rect(cornerRadius: 12))
    }
}

// MARK: - History

struct HistoryList: View {
    let model: AppModel

    var body: some View {
        List {
            ForEach(model.tasks) { task in
                Button {
                    model.selectTask(task.id)
                } label: {
                    HStack {
                        Image(systemName: icon(task.status)).foregroundStyle(color(task.status))
                        VStack(alignment: .leading) {
                            Text(task.title).lineLimit(1)
                            Text(task.created, style: .relative).font(.caption2).foregroundStyle(.secondary)
                        }
                    }
                }
                .buttonStyle(.plain)
                .contextMenu {
                    Button(say("מחק", "Delete"), role: .destructive) { model.deleteTask(task.id) }
                }
            }
        }
        .listStyle(.plain)
        .scrollContentBackground(.hidden)
        .overlay {
            if model.tasks.isEmpty { Text(say("אין עדיין משימות", "No tasks yet")).foregroundStyle(.secondary) }
        }
    }

    private func icon(_ s: TaskRecord.Status) -> String {
        switch s {
        case .running: return "play.circle"
        case .completed: return "checkmark.circle.fill"
        case .stopped: return "stop.circle"
        case .failed: return "exclamationmark.circle"
        }
    }

    private func color(_ s: TaskRecord.Status) -> Color {
        switch s {
        case .running: return .blue
        case .completed: return .green
        case .stopped: return .secondary
        case .failed: return .red
        }
    }
}
