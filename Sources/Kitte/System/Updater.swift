import AppKit
import CryptoKit
import Security
import KitteKit

/// Finds and installs new versions of Kitte from its public GitHub releases,
/// without an account. A download is installed only when its checksum matches
/// and it is signed by the same team as the running copy.
@Observable
final class Updater {
    static let shared = Updater()
    static let repo = "rotem221/kite-notch"
    /// Set by tools/release.sh. A copy built from the code is updated from the code.
    static let isRelease = Bundle.main.object(forInfoDictionaryKey: "KitteRelease") as? Bool ?? false

    enum Phase: Equatable {
        case idle, checking, current, installing
        case available(AppRelease)
        case downloading(Double)
        case failed(String)
    }
    private(set) var phase = Phase.idle

    let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0"

    var available: AppRelease? { if case .available(let r) = phase { r } else { nil } }

    // MARK: Looking

    /// Not in the middle of looking or installing.
    private var canLookAgain: Bool {
        switch phase {
        case .checking, .installing, .downloading: false
        default: true
        }
    }

    /// Quietly, at launch and every hour. `found` is told only when
    /// there is a new version. Only in a released copy.
    func watch(found: @escaping (AppRelease) -> Void) {
        guard Self.isRelease else { return }
        Task {
            try? await Task.sleep(for: .seconds(15))
            while !Task.isCancelled {
                if canLookAgain {
                    await check(quietly: true)
                    if let r = available { found(r) }
                }
                try? await Task.sleep(for: .seconds(3600))
            }
        }
    }

    private var installing: Bool {
        switch phase { case .downloading, .installing: true; default: false }
    }

    func check(quietly: Bool = false) async {
        guard !installing else { return }
        // A look that fails says nothing by itself, and an update that was found stays found.
        func trouble(_ words: String) {
            if !quietly { phase = .failed(words) } else if case .available = phase {} else { phase = .idle }
        }
        if !quietly { phase = .checking }
        do {
            let (data, status) = try await get(URL(string: "https://api.github.com/repos/\(Self.repo)/releases/latest")!)
            // (The person may have pressed Update while this was asked.)
            guard !installing else { return }
            switch status {
            case 200:
                guard let r = AppRelease(json: data), let mine = AppVersion(version) else { trouble(say("הגרסה האחרונה ב-GitHub לא מוכנה לעדכון.", "The latest version on GitHub is not ready to install.")); return }
                phase = r.version > mine ? .available(r) : .current
            case 404: trouble(say("עוד לא פורסמה גרסה.", "No version has been published yet."))
            default: trouble(say("GitHub לא ענה כרגע (\(status)). אפשר לנסות שוב מאוחר יותר.", "GitHub did not answer (\(status)). Try again later."))
            }
        } catch { guard !installing else { return }; trouble(say("אין חיבור ל-GitHub. צריך אינטרנט.", "No connection to GitHub. Kitte needs the internet for this.")) }
    }

    private func get(_ url: URL, accept: String = "application/vnd.github+json") async throws -> (Data, Int) {
        let (data, response) = try await URLSession.shared.data(for: Self.request(url, accept: accept))
        return (data, (response as? HTTPURLResponse)?.statusCode ?? 0)
    }

    private static func request(_ url: URL, accept: String) -> URLRequest {
        var r = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 20)
        r.setValue(accept, forHTTPHeaderField: "Accept")
        r.setValue("Kitte", forHTTPHeaderField: "User-Agent")
        return r
    }

    // MARK: Installing

    enum Problem: LocalizedError {
        case busy, place, download, checksum, unpack, signature, replace
        var errorDescription: String? {
            switch self {
            case .busy: say("Kitte באמצע משימה. אפשר לעדכן כשהיא תיגמר.", "Kitte is in the middle of a task. Update when it is done.")
            case .place: say("כדי לעדכן, Kitte צריך להיות בתיקיית היישומים.", "To update, Kitte must be in the Applications folder.")
            case .download: say("ההורדה לא הושלמה. אפשר לנסות שוב.", "The download did not finish. You can try again.")
            case .checksum: say("הקובץ שהגיע לא זהה לקובץ שפורסם, אז הוא לא הותקן.", "The file that arrived is not the one that was published, so it was not installed.")
            case .unpack: say("לא הצלחתי לפתוח את קובץ העדכון.", "Could not open the update file.")
            case .signature: say("העדכון לא חתום כמו העותק הזה, אז הוא לא הותקן.", "The update is not signed like this copy, so it was not installed.")
            case .replace: say("אין הרשאה להחליף את Kitte בתיקייה שלו.", "No permission to replace Kitte in its folder.")
            }
        }
    }

    /// Downloads, checks, swaps the app and opens the new one. The running copy
    /// stays as it was if anything fails.
    func install(_ release: AppRelease, busy: () -> Bool, reopen: () -> Void) async {
        guard Self.isRelease else { NSWorkspace.shared.open(URL(string: "https://github.com/\(Self.repo)/releases/latest")!); return }
        do {
            let app = Bundle.main.bundleURL
            guard !installing else { return }
            guard !busy() else { throw Problem.busy }
            guard app.pathExtension == "app", !WelcomeView.inWrongPlace else { throw Problem.place }
            // Every stage stays long enough to be read, however fast the internet is.
            let start = ContinuousClock.now
            phase = .downloading(0)
            let file = try await download(release)
            defer { try? FileManager.default.removeItem(at: file) }
            phase = .downloading(1)
            try await Task.sleep(until: max(start + .seconds(2), .now + .seconds(0.4)), clock: .continuous)
            let unpacking = ContinuousClock.now
            phase = .installing
            guard let team = Self.team(), let folder = try? FileManager.default.url(for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: app, create: true)
            else { throw Problem.signature }
            defer { try? FileManager.default.removeItem(at: folder) }
            let new = try await Task.detached { try Self.unpack(file, into: folder, sha256: release.sha256, version: release.version, team: team) }.value
            try await Task.sleep(until: unpacking + .seconds(1.8), clock: .continuous)
            // A task that began during the download is finished first.
            while busy() { try await Task.sleep(for: .seconds(1)) }
            guard (try? FileManager.default.replaceItemAt(app, withItemAt: new)) != nil else { throw Problem.replace }
            VoiceLog.write("updated to \(release.version)")
            UpdatePrompt.remember(release)
            reopen()
        } catch {
            VoiceLog.write("update stopped: \(error)")
            phase = .failed((error as? Problem)?.errorDescription ?? Problem.download.errorDescription!)
        }
    }

    private func download(_ release: AppRelease) async throws -> URL {
        let watcher = DownloadWatcher { [weak self] part in Task { @MainActor in if case .downloading(let now) = self?.phase, part > now { self?.phase = .downloading(part) } } }
        let (temporary, response) = try await URLSession.shared.download(for: Self.request(release.file, accept: "application/octet-stream"), delegate: watcher)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw Problem.download }
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("Kitte-\(UUID().uuidString).zip")
        try FileManager.default.moveItem(at: temporary, to: file)
        return file
    }

    private nonisolated static func unpack(_ file: URL, into folder: URL, sha256: String, version: AppVersion, team: String) throws -> URL {
        guard let data = try? Data(contentsOf: file, options: .mappedIfSafe) else { throw Problem.download }
        guard SHA256.hash(data: data).map({ String(format: "%02x", $0) }).joined() == sha256 else { throw Problem.checksum }
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
        p.arguments = ["-x", "-k", file.path, folder.path]
        guard (try? p.run()) != nil else { throw Problem.unpack }
        p.waitUntilExit()
        let app = folder.appendingPathComponent("Kitte.app")
        guard p.terminationStatus == 0, let info = NSDictionary(contentsOf: app.appendingPathComponent("Contents/Info.plist")),
              let found = (info["CFBundleShortVersionString"] as? String).flatMap(AppVersion.init), found == version else { throw Problem.unpack }
        guard isOurs(app, team: team) else { throw Problem.signature }
        return app
    }

    /// The team that signed the running copy (nil when it was built without a certificate).
    private nonisolated static func team() -> String? {
        var code: SecCode?, still: SecStaticCode?, info: CFDictionary?
        guard SecCodeCopySelf([], &code) == errSecSuccess, let code, SecCodeCopyStaticCode(code, [], &still) == errSecSuccess, let still,
              SecCodeCopySigningInformation(still, SecCSFlags(rawValue: kSecCSSigningInformation), &info) == errSecSuccess else { return nil }
        guard let team = (info as? [String: Any])?[kSecCodeInfoTeamIdentifier as String] as? String, team.allSatisfy({ $0.isASCII && ($0.isLetter || $0.isNumber) }) else { return nil }
        return team
    }

    nonisolated static func isOurs(_ app: URL, team: String) -> Bool {
        var code: SecStaticCode?, rule: SecRequirement?
        let text = "identifier \"\(Bundle.main.bundleIdentifier ?? "app.kitenotch.kite")\" and anchor apple generic and certificate leaf[subject.OU] = \"\(team)\""
        guard SecStaticCodeCreateWithPath(app as CFURL, [], &code) == errSecSuccess, let code,
              SecRequirementCreateWithString(text as CFString, [], &rule) == errSecSuccess, let rule else { return false }
        return SecStaticCodeCheckValidity(code, SecCSFlags(rawValue: kSecCSStrictValidate | kSecCSCheckAllArchitectures | kSecCSCheckNestedCode), rule) == errSecSuccess
    }
}

/// Reports progress, and follows GitHub to its file server only over HTTPS.
private final class DownloadWatcher: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    private let progress: @Sendable (Double) -> Void
    private nonisolated(unsafe) var counting: NSKeyValueObservation?
    init(progress: @escaping @Sendable (Double) -> Void) { self.progress = progress }

    /// (An awaited download never calls the delegate's own progress method, so
    /// the bytes are counted on the task itself.)
    nonisolated func urlSession(_ session: URLSession, didCreateTask task: URLSessionTask) {
        counting = task.observe(\.countOfBytesReceived) { [progress] task, _ in
            let all = task.countOfBytesExpectedToReceive
            if all > 0 { progress(min(1, Double(task.countOfBytesReceived) / Double(all))) }
        }
    }
    nonisolated func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest, completionHandler: @escaping @Sendable (URLRequest?) -> Void) {
        completionHandler(request.url?.scheme == "https" ? request : nil)
    }
}
