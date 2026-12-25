import Foundation
import Security

/// Where the keys are kept. (Tests have a place of their own.)
public protocol KeyStore: Sendable {
    func read(_ name: String) -> String?
    /// nil removes it.
    func write(_ key: String?, _ name: String) -> Bool
}

/// The person's own API key for each brain: made at the maker's site, billed
/// there, kept in this Mac's Keychain and handed only to the brain's process
/// that Kitte starts. It is never written to a file, a log or a prompt, and the
/// person's own sign-in to Claude Code or Codex is neither read nor changed.
public enum BrainKey {
    private struct State { var store: any KeyStore = JSONFileStore.isApp ? Keychain() : DeveloperKeys(); var known: [ProviderKind: String?] = [:] }
    private nonisolated static let lock = NSLock()
    private nonisolated(unsafe) static var state = State()

    /// (For tests: a program on this Mac that answers instead of the makers.)
    nonisolated(unsafe) static var standIn: String?

    /// (For tests.)
    public nonisolated static func use(_ store: any KeyStore) { lock.withLock { state = State(store: store) } }

    public nonisolated static func read(_ kind: ProviderKind) -> String? {
        lock.withLock {
            if let known = state.known[kind] { return known }
            let key = state.store.read(kind.rawValue)
            state.known[kind] = .some(key)
            return key
        }
    }

    @discardableResult
    public nonisolated static func save(_ key: String?, for kind: ProviderKind) -> Bool {
        lock.withLock {
            guard state.store.write(key, kind.rawValue) else { return false }
            state.known[kind] = .some(key)
            return true
        }
    }

    /// Another secret in the same place (the sign-in with ChatGPT).
    nonisolated static func kept(_ name: String) -> String? { lock.withLock { state.store.read(name) } }
    nonisolated static func keep(_ secret: String?, _ name: String) -> Bool { lock.withLock { state.store.write(secret, name) } }

    /// Enough to tell two keys apart, and no more.
    public nonisolated static func hint(_ key: String) -> String { "••••" + key.suffix(4) }

    /// The page where the person makes one.
    public nonisolated static func page(_ kind: ProviderKind) -> URL {
        URL(string: kind == .codex ? "https://platform.openai.com/api-keys" : "https://platform.claude.com/settings/keys")!
    }

    // MARK: Checking

    public enum Check: Sendable, Equatable {
        case good
        /// Not a key at all, or one for the other brain.
        case notAKey, otherBrain
        /// The maker does not know it (or no longer).
        case refused
        case noConnection
    }

    /// What was pasted, without what often comes along: spaces, line breaks, quotes.
    public nonisolated static func tidy(_ pasted: String) -> String {
        pasted.trimmingCharacters(in: .whitespacesAndNewlines.union(CharacterSet(charactersIn: "\"'`“”״")))
    }

    /// Seen without asking anyone: nil when it looks right.
    public nonisolated static func looks(_ key: String, for kind: ProviderKind) -> Check? {
        guard key.count >= 20, key.hasPrefix("sk-"), key.allSatisfy({ $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-" || $0 == "_") }) else { return .notAKey }
        // A claude.ai sign-in token is not a key.
        if key.hasPrefix("sk-ant-oat") || key.hasPrefix("sk-ant-ort") { return .notAKey }
        return key.hasPrefix("sk-ant-") == (kind == .claudeCode) ? nil : .otherBrain
    }

    nonisolated static func request(_ key: String, for kind: ProviderKind) -> URLRequest {
        var r = URLRequest(url: URL(string: kind == .codex ? "https://api.openai.com/v1/models" : "https://api.anthropic.com/v1/models")!,
                           cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 15)
        if kind == .codex { r.setValue("Bearer \(key)", forHTTPHeaderField: "Authorization") } else {
            r.setValue(key, forHTTPHeaderField: "x-api-key")
            r.setValue("2023-06-01", forHTTPHeaderField: "anthropic-version")
        }
        return r
    }

    /// (403: a real key that may not list the models. The first question tells.)
    nonisolated static func meaning(_ status: Int) -> Check { status == 401 ? .refused : status >= 500 ? .noConnection : .good }

    /// Asks the maker for its list of models with this key: free, and at once.
    public nonisolated static func check(_ key: String, for kind: ProviderKind) async -> Check {
        if let wrong = looks(key, for: kind) { return wrong }
        guard let (_, response) = try? await URLSession(configuration: .ephemeral).data(for: request(key, for: kind)) else { return .noConnection }
        return meaning((response as? HTTPURLResponse)?.statusCode ?? 500)
    }

    /// What to tell the person; nil for a good key.
    public nonisolated static func words(_ check: Check, for kind: ProviderKind) -> String? {
        let maker = kind == .codex ? "OpenAI" : "Anthropic"
        return switch check {
        case .good: nil
        case .notAKey: say("זה לא נראה כמו מפתח API. הוא מתחיל ב-\(kind == .codex ? "sk-" : "sk-ant-").", "This does not look like an API key. It starts with \(kind == .codex ? "sk-" : "sk-ant-").")
        case .otherBrain: say("המפתח הזה שייך למוח השני. כאן צריך מפתח של \(maker).", "This key belongs to the other brain. Here goes a key from \(maker).")
        case .refused: say("\(maker) לא מכירה את המפתח הזה. אולי הוא נמחק, או לא הועתק עד הסוף.", "\(maker) does not know this key. It may have been deleted, or not copied whole.")
        case .noConnection: say("אין חיבור ל-\(maker). כדאי לבדוק את האינטרנט ולנסות שוב.", "No connection to \(maker). Check the internet and try again.")
        }
    }

    nonisolated static func missing(_ kind: ProviderKind) -> ProviderError {
        .plain(say("חסר מפתח API. מוסיפים אותו בהגדרות › מתקדם › מוח.", "The API key is missing. Add it in Settings › Advanced › Brain."))
    }
    nonisolated static func refused(_ kind: ProviderKind) -> ProviderError {
        .plain(say("מפתח ה-API לא מתקבל. מחליפים אותו בהגדרות › מתקדם › מוח.", "The API key is not accepted. Replace it in Settings › Advanced › Brain."))
    }
    nonisolated static func empty(_ kind: ProviderKind) -> ProviderError {
        let maker = kind == .codex ? "OpenAI" : "Anthropic"
        return .plain(say("נגמר הקרדיט בחשבון ה-API של \(maker). מוסיפים קרדיט באתר שלהם, או בוחרים מוח אחר בהגדרות.", "The \(maker) API account has run out of credit. Add some on their site, or choose another brain in Settings."))
    }
}

/// Outside the app (tests, `swift run`) the Keychain is left alone, and a
/// developer gives a key of theirs in the environment.
struct DeveloperKeys: KeyStore {
    func read(_ name: String) -> String? {
        guard let kind = ProviderKind(rawValue: name) else { return nil }
        return ProcessInfo.processInfo.environment[kind == .codex ? "OPENAI_API_KEY" : "ANTHROPIC_API_KEY"].flatMap { $0.isEmpty ? nil : $0 }
    }
    func write(_ key: String?, _ name: String) -> Bool { false }
}

/// This Mac's Keychain, for this user, never copied to other devices.
struct Keychain: KeyStore {
    var service = Keychain.ours

    private static var ours: String {
        #if KITTE_TEST_HOOKS
        // Checks with a folder of their own have keys of their own.
        if ProcessInfo.processInfo.environment["KITTE_DATA"]?.isEmpty == false { return "app.kitenotch.kite.test" }
        #endif
        return "app.kitenotch.kite.key"
    }

    private func item(_ name: String) -> [CFString: Any] {
        [kSecClass: kSecClassGenericPassword, kSecAttrService: service, kSecAttrAccount: name]
    }

    func read(_ name: String) -> String? {
        var query = item(name), found: CFTypeRef?
        query[kSecReturnData] = true
        guard SecItemCopyMatching(query as CFDictionary, &found) == errSecSuccess, let data = found as? Data else { return nil }
        return String(data: data, encoding: .utf8).flatMap { $0.isEmpty ? nil : $0 }
    }

    func write(_ key: String?, _ name: String) -> Bool {
        let query = item(name) as CFDictionary
        guard let key else { return [errSecSuccess, errSecItemNotFound].contains(SecItemDelete(query)) }
        let value = [kSecValueData: Data(key.utf8)] as CFDictionary
        let status = SecItemUpdate(query, value)
        guard status == errSecItemNotFound else { return status == errSecSuccess }
        var new = item(name)
        new[kSecValueData] = Data(key.utf8)
        new[kSecAttrLabel] = name == ChatGPTPlan.name ? "Kitte: ChatGPT sign-in" : "Kitte: \(name == ProviderKind.codex.rawValue ? "OpenAI" : "Anthropic") API key"
        new[kSecAttrSynchronizable] = false
        return SecItemAdd(new as CFDictionary, nil) == errSecSuccess
    }
}

extension BrainKey {
    /// Checks what was pasted and keeps it when it works. What went wrong, or
    /// nil when all is well.
    public nonisolated static func take(_ pasted: String, for kind: ProviderKind) async -> String? {
        let key = tidy(pasted)
        if let problem = words(await check(key, for: kind), for: kind) { return problem }
        return save(key, for: kind) ? nil : say("ה-Keychain של המק לא שמר את המפתח. אפשר לנסות שוב.", "The Mac’s Keychain did not keep the key. You can try again.")
    }
}
