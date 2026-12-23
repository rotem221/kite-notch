import AppKit
import KiteKit
import SwiftUI

/// Tells the person there is a new version and offers to install it. A small
/// window in the corner of the screen, at a quiet moment: it never takes the
/// keyboard, never covers a task or a call, and nothing is installed without a
/// click. "Tomorrow" puts it off for a day. It stays while the update comes in
/// and is installed, and once Kite has reopened it says that it is done.
final class UpdatePrompt {
    static let shared = UpdatePrompt()
    private static let later = "UpdateAskAgain"
    private static let done = "UpdatedTo"
    private var panel: NSPanel?

    /// Kept for the copy that opens next, which tells the person it is done.
    static func remember(_ release: AppRelease) {
        UserDefaults.standard.set(["version": release.version.description, "notes": release.notes], forKey: done)
    }

    /// Right after an update: "Kite is up to date", once. It leaves by itself.
    func showDone(model: AppModel, after seconds: Double = 1) {
        guard let saved = UserDefaults.standard.dictionary(forKey: Self.done) else { return }
        UserDefaults.standard.removeObject(forKey: Self.done)
        let version = Updater.shared.version
        guard saved["version"] as? String == version else { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds) { [weak self] in
            guard let self, self.panel == nil else { return }
            self.show(model: model, updated: UpdatePromptView.Updated(version: version, news: AppRelease.headline(saved["notes"] as? String ?? "")))
            NSAccessibility.post(element: NSApp as Any, notification: .announcementRequested, userInfo: [
                .announcement: UpdatePromptView.doneTitle(version), .priority: NSAccessibilityPriorityLevel.high.rawValue])
        }
    }

    /// Waits for a quiet moment, then shows the window.
    func offer(_ release: AppRelease, model: AppModel) {
        Task {
            while !Self.quiet(model) { try? await Task.sleep(for: .seconds(60)) }
            #if KITE_TEST_HOOKS
            if ProcessInfo.processInfo.environment["KITE_UPDATE_TEST"] != nil {
                show(model: model)
                try? await Task.sleep(for: .seconds(8))
                await Updater.shared.install(release, busy: { false }) { WelcomeView.reopen() }
                return
            }
            #endif
            // It may have been installed from Settings, or put off, meanwhile.
            guard Updater.shared.available == release, panel == nil, Self.mayAsk(release) else { return }
            show(model: model)
        }
    }

    static func mayAsk(_ release: AppRelease, now: Date = Date()) -> Bool {
        guard let saved = UserDefaults.standard.dictionary(forKey: later), saved["version"] as? String == release.version.description,
              let until = saved["until"] as? Date else { return true }
        return now >= until
    }

    private static func quiet(_ model: AppModel) -> Bool {
        !model.isEngaged && MicUsage.otherAppsUsingInput().isEmpty
    }

    private func show(model: AppModel, updated: UpdatePromptView.Updated? = nil) {
        let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: UpdatePromptView.width, height: 102), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .floating
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hidesOnDeactivate = false
        panel.collectionBehavior = [.canJoinAllSpaces]
        let host = PromptHost(rootView: UpdatePromptView(model: model, version: nil, notes: nil, updated: updated,
            later: { [weak self] in self?.putOff() }, close: { [weak self] in self?.close() }, resized: { [weak self] in self?.fit($0) }))
        host.sizingOptions = []
        panel.contentView = host
        self.panel = panel
        fit(host.fittingSize)
        panel.orderFrontRegardless()
    }

    /// As tall as its words, in the top corner of the screen.
    private func fit(_ size: CGSize) {
        guard let panel, size.height > 40, let screen = (panel.isVisible ? panel.screen : nil)?.visibleFrame ?? NSScreen.main?.visibleFrame else { return }
        panel.setFrame(NSRect(x: screen.maxX - size.width - 12, y: screen.maxY - size.height - 12, width: size.width, height: size.height), display: true)
        panel.invalidateShadow()
    }

    private func putOff() {
        if let r = Updater.shared.available {
            UserDefaults.standard.set(["version": r.version.description, "until": Date().addingTimeInterval(20 * 3600)] as [String: Any], forKey: Self.later)
        }
        close()
    }

    private func close() {
        panel?.close()
        panel = nil
    }
}

private final class PromptHost: NSHostingView<UpdatePromptView> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

struct UpdatePromptView: View {
    let model: AppModel
    /// (Set only for drawing the window in checks.)
    let version: String?
    let notes: String?
    struct Updated { let version, news: String }
    /// The update is done, and this copy is the new one.
    var updated: Updated?
    /// (A fixed moment of the update, for drawing the window in checks.)
    var moment: Updater.Phase?
    let later: () -> Void
    let close: () -> Void
    var resized: (CGSize) -> Void = { _ in }
    static let width: CGFloat = 270
    private let updater = Updater.shared
    @State private var hovering = false

    static func doneTitle(_ version: String) -> String { say("Kite עודכן לגרסה \(version)", "Kite was updated to \(version)") }

    private var phase: Updater.Phase { moment ?? updater.phase }
    private var working: Bool {
        guard updated == nil else { return false }
        return switch phase {
        case .downloading, .installing, .checking: true
        default: false
        }
    }
    private var problem: String? { if updated == nil, case .failed(let why) = phase { why } else { nil } }

    var body: some View {
        VStack(spacing: 10) {
            HStack(spacing: 10) {
                KiteScene.icon(34).overlay(alignment: .bottomTrailing) {
                    if updated != nil {
                        Image(systemName: "checkmark.circle.fill").font(.system(size: 15)).symbolRenderingMode(.palette).foregroundStyle(.white, .green)
                            .offset(x: 4, y: 4).accessibilityHidden(true)
                    }
                }
                VStack(alignment: .leading, spacing: 1) {
                    Text(AppLanguage.mark + title).fontWeight(.semibold)
                    Text(AppLanguage.mark + (problem ?? detail)).font(.callout).foregroundStyle(.secondary)
                        .lineLimit(problem == nil ? 1 : 3).fixedSize(horizontal: false, vertical: true)
                }
                Spacer(minLength: 0)
            }
            if working {
                Group { if case .downloading(let part) = phase { DownloadBar(part: part) } else { InstallingBar() } }
                    .frame(maxWidth: .infinity).frame(height: 24)
            } else if updated != nil {
                Button(action: close) { Text(say("מעולה", "Great")).frame(maxWidth: .infinity) }.frame(height: 24)
            } else if problem != nil {
                Button(action: close) { Text(say("סגירה", "Close")).frame(maxWidth: .infinity) }.frame(height: 24)
            } else {
                HStack(spacing: 8) {
                    Button { if let r = updater.available { Task { await updater.install(r, busy: { model.isRunning }) { WelcomeView.reopen() } } } } label: {
                        // (Drawn here: macOS turns a prominent button gray in a window without the keyboard.)
                        Text(say("עדכון עכשיו", "Update Now")).fontWeight(.medium).foregroundStyle(.white).frame(maxWidth: .infinity).frame(height: 24)
                            .background(Color(hex: "#2F6BFF"), in: .rect(cornerRadius: 7, style: .continuous))
                    }
                    .buttonStyle(.plain)
                    Button(action: later) { Text(say("מחר", "Later")).frame(width: 48) }
                }
                .frame(height: 24)
            }
        }
        .padding(12)
        .frame(width: Self.width)
        .background(Color(nsColor: .windowBackgroundColor), in: .rect(cornerRadius: 16, style: .continuous))
        .overlay { RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Color.primary.opacity(0.12)) }
        .fixedSize(horizontal: false, vertical: true)
        .onGeometryChange(for: CGSize.self) { $0.size } action: { resized($0) }
        .environment(\.layoutDirection, AppLanguage.current.direction)
        .onHover { hovering = $0 }
        .task {
            guard updated != nil else { return }
            // Long enough to read, and longer while the pointer is on it.
            var left = 9.0
            while left > 0 {
                try? await Task.sleep(for: .seconds(0.25))
                if Task.isCancelled { return }
                if !hovering { left -= 0.25 }
            }
            close()
        }
    }

    private var title: String {
        if let updated { return Self.doneTitle(updated.version) }
        if problem != nil { return say("Kite לא עודכן", "Kite was not updated") }
        switch phase {
        case .downloading: return say("מוריד את העדכון", "Downloading the update")
        case .installing: return say("מתקין את העדכון", "Installing the update")
        default: return say("יש גרסה חדשה: \(version ?? updater.available?.version.description ?? "")", "New version: \(version ?? updater.available?.version.description ?? "")")
        }
    }
    private var detail: String {
        if let updated { return updated.news.isEmpty ? say("הכול מוכן", "Everything is ready") : updated.news }
        switch phase {
        case .downloading(let part): return say("\(Int(part * 100))% · אפשר להמשיך לעבוד", "\(Int(part * 100))% · You can keep working")
        case .installing: return say("Kite ייסגר לרגע וייפתח מחדש", "Kite will reopen in a moment")
        default: return offered
        }
    }
    private var offered: String { notes ?? (updater.available.map { AppRelease.headline($0.notes) } ?? say("כמה שניות", "A few seconds")) }
}

/// How much has come in: blue also in a window without the keyboard, where
/// macOS draws its own bar in gray.
private struct DownloadBar: View {
    let part: Double
    var body: some View {
        Capsule().fill(Color.primary.opacity(0.14))
            .overlay(alignment: .leading) {
                GeometryReader { g in
                    Capsule().fill(Color(hex: "#2F6BFF")).frame(width: max(6, g.size.width * min(1, max(0, part))))
                }
            }
            .frame(height: 6)
            .animation(.easeOut(duration: 0.3), value: part)
            .accessibilityElement()
            .accessibilityLabel(say("הורדה", "Download"))
            .accessibilityValue("\(Int(part * 100))%")
    }
}

/// The bar once all of it is here: it breathes until Kite closes.
private struct InstallingBar: View {
    @Environment(\.accessibilityReduceMotion) private var still
    @State private var on = false
    var body: some View {
        Capsule().fill(Color(hex: "#2F6BFF")).opacity(on ? 0.35 : 1).frame(height: 6)
            .onAppear { if !still { withAnimation(.easeInOut(duration: 0.6).repeatForever(autoreverses: true)) { on = true } } }
            .accessibilityLabel(say("התקנה", "Installing"))
    }
}
