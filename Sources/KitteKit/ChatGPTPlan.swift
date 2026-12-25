import CryptoKit
import Foundation
import Network
import Observation
import Security

/// The person's own ChatGPT plan, for Codex, through OpenAI's "Sign in with
/// ChatGPT" for open-source apps that run on the person's own computer:
/// https://developers.openai.com/siwc/token-sharing-open-source
///
/// They approve it in their browser, on OpenAI's page. What comes back is kept
/// in this Mac's Keychain and handed only to the Codex that Kitte starts; it is
/// never written to a file, a log or a prompt. Their password is never seen,
/// and the sign-in of a Codex of their own is neither read nor changed.
@MainActor @Observable
public final class ChatGPTPlan {
    public static let shared = ChatGPTPlan()

    /// What OpenAI gave for one account. The registration (client, person)
    /// stays after signing out, for the next time; the tokens do not.
    struct Record: Codable, Equatable {
        /// This Mac, as OpenAI sees it: a random name that says nothing about anyone.
        var host = "urn:uuid:" + UUID().uuidString.lowercased()
        var client: String?
        var subject: String?
        var email: String?
        var idToken: String?
        var access: String?
        var refresh: String?
        var ends = Date.distantPast
        /// They signed in without allowing their plan: ask for it again.
        var askAgain = false
        /// The plan is what Codex works on. It stays so when the sign-in ends
        /// by itself: Kitte never goes over to a paid key without being told.
        var wanted = false
    }

    nonisolated static let name = "chatgpt-plan"
    /// The name the person sees at OpenAI. Codex must say the same one.
    nonisolated static let appName = "Kitte"
    nonisolated static let issuer = "https://auth.openai.com"
    nonisolated static let api = "https://api.openai.com/v1"
    nonisolated static let permission = "chatgpt.tokens.use.direct"
    nonisolated static let scopes = "openid profile email offline_access resource.invoke \(permission)"
    /// Where the person sees and limits what Kitte uses.
    public nonisolated static let usagePage = URL(string: "https://chatgpt.com/settings/usage")!
    nonisolated static let path = "/auth/callback"

    private(set) var record: Record
    @ObservationIgnored private let web: any HTTPTransport
    @ObservationIgnored private let save: (String?) -> Bool
    @ObservationIgnored private let now: () -> Date
    @ObservationIgnored private var renewing: Task<String, Error>?

    init(web: any HTTPTransport = QuietTransport(), load: () -> String? = { BrainKey.kept(ChatGPTPlan.name) },
         save: @escaping (String?) -> Bool = { BrainKey.keep($0, ChatGPTPlan.name) }, now: @escaping () -> Date = Date.init) {
        self.web = web
        self.save = save
        self.now = now
        record = load().flatMap { try? JSONDecoder().decode(Record.self, from: Data($0.utf8)) } ?? Record()
    }

    /// Codex works on the plan, and not on a key.
    public var isWanted: Bool { record.wanted }
    /// Signed in, with leave to use the plan.
    public var isOn: Bool { record.refresh != nil }
    /// Whose plan it is, as OpenAI told.
    public var email: String? { isOn ? record.email : nil }

    @discardableResult private func keep(_ new: Record) -> Bool {
        record = new
        return (try? JSONEncoder().encode(new)).map { save(String(decoding: $0, as: UTF8.self)) } ?? false
    }

    #if KITTE_TEST_HOOKS
    /// For drawing the screens: signed in, or ended, with nobody's account.
    public static func drawn(on: Bool) -> ChatGPTPlan {
        let p = ChatGPTPlan(load: { nil }, save: { _ in true })
        (p.record.wanted, p.record.refresh, p.record.email) = (true, on ? "none" : nil, "you@example.com")
        return p
    }
    #endif

    // MARK: Signing in

    public enum Problem: Error, Equatable {
        case declined, notAllowed, noConnection, notTrusted, tookTooLong, notKept
        case again

        public var words: String {
            switch self {
            case .declined: say("ההתחברות בוטלה. אפשר לנסות שוב, או להשתמש במפתח API.", "The sign-in was cancelled. You can try again, or use an API key.")
            case .notAllowed: say("לא ניתן אישור להשתמש במנוי ChatGPT. אפשר לנסות שוב, או להשתמש במפתח API.", "Kitte was not allowed to use your ChatGPT plan. You can try again, or use an API key.")
            case .noConnection: say("אין חיבור ל-OpenAI. כדאי לבדוק את האינטרנט ולנסות שוב.", "No connection to OpenAI. Check the internet and try again.")
            case .notTrusted, .again: say("ההתחברות לא הושלמה. אפשר לנסות שוב.", "The sign-in did not finish. You can try again.")
            case .tookTooLong: say("לא הגיעה תשובה מהדפדפן. אפשר לנסות שוב.", "No answer came from the browser. You can try again.")
            case .notKept: say("ה-Keychain של המק לא שמר את ההתחברות. אפשר לנסות שוב.", "The Mac’s Keychain did not keep the sign-in. You can try again.")
            }
        }
    }

    /// One attempt: what must come back the same.
    struct Attempt: Equatable {
        var state = ChatGPTPlan.random(), nonce = ChatGPTPlan.random(), verifier = ChatGPTPlan.random()
        var redirect = ""
        /// nil: this account is registered now, for the first time.
        var client: String?
    }

    /// Opens OpenAI's page and waits for the person to come back from it.
    /// nil when all is well, else what to tell them.
    public func signIn(open: @escaping (URL) -> Void, patience: TimeInterval = 600) async -> String? {
        do {
            let door = try await Loopback.open(path: Self.path)
            defer { door.close() }
            var attempt = Attempt()
            attempt.redirect = "http://127.0.0.1:\(door.port)\(Self.path)"
            attempt.client = record.client
            open(Self.page(attempt, record: record))
            let state = attempt.state
            guard let back = await door.answer(patience: patience, wanted: { $0["state"] == state }) else {
                throw Task.isCancelled ? CancellationError() : Problem.tookTooLong as Error
            }
            try await finish(attempt, back)
            return nil
        } catch let problem as Problem { return problem.words } catch is CancellationError { return "" } catch { return Problem.noConnection.words }
    }

    nonisolated static func page(_ a: Attempt, record: Record) -> URL {
        var c = URLComponents(string: issuer + "/api/accounts/authorize")!
        var q = [("client_id", a.client ?? "dynamic_agent_client"), ("ext_agent_host_id", record.host), ("response_type", "code"), ("redirect_uri", a.redirect),
                 ("scope", scopes), ("resource", api), ("state", a.state), ("nonce", a.nonce), ("code_challenge_method", "S256"), ("code_challenge", challenge(a.verifier))]
        if a.client == nil { q.append(("agent_name_hint", appName)) } else {
            if let id = record.idToken { q.append(("id_token_hint", id)) }
            if let email = record.email { q.append(("login_hint", email)) }
            if record.askAgain { q.append(("prompt", "consent")) }
        }
        // (Only what is plain in every reading of an address: a "+" in an email is not.)
        c.percentEncodedQuery = q.map { "\($0.0)=\(encoded($0.1))" }.joined(separator: "&")
        return c.url!
    }

    /// The browser is back: the code becomes tokens, and they are checked
    /// before anything of theirs is kept.
    func finish(_ attempt: Attempt, _ back: [String: String]) async throws {
        guard back["state"] == attempt.state else { throw Problem.notTrusted }
        if let from = back["iss"], from != Self.issuer { throw Problem.notTrusted }
        if let error = back["error"] {
            if error == "access_denied" { throw Problem.declined }
            forgetRegistration()
            throw Problem.again
        }
        // A returning account keeps the client it has; a new one is given one.
        guard let code = back["code"], let client = attempt.client ?? back["client_id"], client != "dynamic_agent_client",
              back["client_id"] == nil || back["client_id"] == client else { throw Problem.notTrusted }
        let (status, said) = try await post("/api/accounts/oauth/token", [
            ("grant_type", "authorization_code"), ("client_id", client), ("code", code), ("code_verifier", attempt.verifier), ("redirect_uri", attempt.redirect), ("resource", Self.api)])
        guard status == 200, let id = said["id_token"]?.stringValue else {
            if status >= 500 { throw Problem.noConnection }
            // (The registration is good even when its first code came too late.)
            if Self.code(said) == "invalid_client" { forgetRegistration() } else if record.client == nil {
                var r = record
                r.client = client
                keep(r)
            }
            throw Problem.again
        }
        let person = try await Self.person(in: id, client: client, nonce: attempt.nonce, keys: signingKeys(), now: now())
        if attempt.client != nil, let known = record.subject, known != person.subject {
            // Another account came back: next time it is registered as itself.
            forgetRegistration()
            throw Problem.again
        }
        var new = record
        (new.client, new.subject, new.email, new.idToken) = (client, person.subject, person.email, id)
        let allowed = (said["scope"]?.stringValue ?? "").split(separator: " ").contains(Substring(Self.permission))
        guard allowed, let access = said["access_token"]?.stringValue, let refresh = said["refresh_token"]?.stringValue else {
            (new.access, new.refresh, new.askAgain, new.wanted) = (nil, nil, true, false)
            keep(new)
            throw Problem.notAllowed
        }
        (new.access, new.refresh, new.askAgain, new.wanted) = (access, refresh, false, true)
        new.ends = now().addingTimeInterval(TimeInterval(said["expires_in"]?.intValue ?? 3600))
        renewing = nil
        guard keep(new) else { clearTokens(); throw Problem.notKept }
    }

    private func forgetRegistration() { keep(Record(host: record.host)) }

    private func clearTokens() {
        var r = record
        (r.access, r.refresh, r.idToken, r.ends) = (nil, nil, nil, .distantPast)
        keep(r)
    }

    /// Ends it here at once. false: OpenAI did not confirm that it ended there
    /// too, and the person can end it in ChatGPT's settings.
    @discardableResult public func signOut() async -> Bool {
        guard let refresh = record.refresh, let client = record.client else {
            var r = record
            r.wanted = false
            keep(r)
            return true
        }
        renewing?.cancel()
        renewing = nil
        record.wanted = false
        clearTokens()
        for wait in [0.0, 1, 3] {
            if wait > 0 { try? await Task.sleep(for: .seconds(wait)) }
            if let (status, _) = try? await post("/api/accounts/oauth/revoke", [("token", refresh), ("token_type_hint", "refresh_token"), ("client_id", client)]), status < 500 { return status == 200 }
        }
        return false
    }

    // MARK: Using it

    static var signInAgain: ProviderError {
        .plain(say("ההתחברות ל-ChatGPT הסתיימה. מתחברים שוב בהגדרות › מתקדם › מוח.", "The ChatGPT sign-in has ended. Sign in again in Settings › Advanced › Brain."))
    }

    static var notAccepted: ProviderError {
        .plain(say("OpenAI לא קיבלה את ההתחברות ל-ChatGPT. מתנתקים ומתחברים שוב בהגדרות › מתקדם › מוח.", "OpenAI did not accept the ChatGPT sign-in. Sign out and in again in Settings › Advanced › Brain."))
    }
    static var limitReached: ProviderError {
        .plain(say("הגעת למגבלת השימוש במנוי ChatGPT, או למגבלה שנקבעה בו ל-Kitte. רואים ומשנים אותה ב-chatgpt.com/settings/usage.", "You reached the limit of your ChatGPT plan, or the one set there for Kitte. See and change it at chatgpt.com/settings/usage."))
    }
    /// These words are about the limit, so the page that shows it is offered.
    public nonisolated static func isLimit(_ text: String) -> Bool { text.contains("chatgpt.com/settings/usage") }
    static var notEligible: ProviderError {
        .plain(say("אי אפשר להשתמש ב-Kitte במנוי ChatGPT של החשבון הזה. אפשר להשתמש במפתח API, בהגדרות › מתקדם › מוח.", "Kitte cannot use the ChatGPT plan of this account. You can use an API key, in Settings › Advanced › Brain."))
    }
    static var busy: ProviderError {
        .plain(say("ChatGPT לא זמין כרגע. אפשר לנסות שוב עוד רגע.", "ChatGPT is not available right now. Try again in a moment."))
    }

    /// The token ends within this time.
    func endsWithin(_ margin: TimeInterval) -> Bool { record.ends.timeIntervalSince(now()) < margin }
    var left: TimeInterval { max(0, record.ends.timeIntervalSince(now())) }
    /// OpenAI refused this token before its time.
    func expire(_ token: String) { if record.access == token { record.ends = .distantPast } }

    /// The token to work with: the one there is, or a new one when it ends
    /// soon. Whoever asks meanwhile gets the same new one.
    func token(margin: TimeInterval = 600) async throws -> String {
        guard isOn, let access = record.access else { throw Self.signInAgain }
        let left = self.left
        guard left < margin else { return access }
        let task = renewing ?? Task { try await self.renew() }
        renewing = task
        defer { if renewing == task { renewing = nil } }
        do { return try await task.value } catch let error as ProviderError { throw error } catch {
            // No connection for a moment: what there is still works.
            if left > 30, isOn { return access }
            throw ProviderError.plain(Problem.noConnection.words)
        }
    }

    private func renew() async throws -> String {
        guard let old = record.refresh, let client = record.client else { throw Self.signInAgain }
        let (status, said) = try await post("/api/accounts/oauth/token", [("grant_type", "refresh_token"), ("client_id", client), ("refresh_token", old), ("resource", Self.api)])
        // (Signed out, or in again, while this was on its way.)
        guard record.refresh == old else { throw Self.signInAgain }
        guard status == 200, let access = said["access_token"]?.stringValue else {
            if status < 500, Self.ended.contains(Self.code(said) ?? "") { clearTokens(); throw Self.signInAgain }
            throw Problem.noConnection
        }
        var new = record
        new.access = access
        new.refresh = said["refresh_token"]?.stringValue ?? old
        if let id = said["id_token"]?.stringValue { new.idToken = id }
        new.ends = now().addingTimeInterval(TimeInterval(said["expires_in"]?.intValue ?? 3600))
        if let scope = said["scope"]?.stringValue, !scope.split(separator: " ").contains(Substring(Self.permission)) { clearTokens(); throw Self.signInAgain }
        keep(new)
        return access
    }

    nonisolated static let ended: Set = ["invalid_grant", "invalid_refresh_token", "token_expired", "refresh_token_expired", "refresh_token_invalidated", "refresh_token_reused", "invalid_client"]

    /// The models of this account, for the list in Settings.
    func models() async -> [CodexServer.Model]? {
        guard let token = try? await token() else { return nil }
        var r = URLRequest(url: URL(string: (BrainKey.standIn.map { $0 + "/v1" } ?? Self.api) + "/models")!, timeoutInterval: 15)
        r.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        guard let (data, response) = try? await web.send(r), response.statusCode == 200, let list = try? JSONValue.parse(String(decoding: data, as: UTF8.self)) else { return nil }
        return Self.models(in: list)
    }

    nonisolated static func models(in list: JSONValue) -> [CodexServer.Model] {
        (list["models"]?.arrayValue ?? []).compactMap { m in
            guard let id = m["slug"]?.stringValue, m["visibility"]?.stringValue ?? "list" == "list",
                  m["input_modalities"]?.arrayValue?.contains("image") ?? true else { return nil }
            return CodexServer.Model(id: id, name: m["display_name"]?.stringValue ?? id, isDefault: false)
        }
    }

    // MARK: Small parts

    private func post(_ path: String, _ fields: [(String, String)]) async throws -> (Int, JSONValue) {
        var r = URLRequest(url: URL(string: Self.issuer + path)!, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 20)
        r.httpMethod = "POST"
        r.setValue("application/x-www-form-urlencoded", forHTTPHeaderField: "Content-Type")
        r.httpBody = Data(fields.map { "\($0.0)=\(Self.encoded($0.1))" }.joined(separator: "&").utf8)
        let (data, response) = try await web.send(r)
        return (response.statusCode, (try? JSONValue.parse(String(decoding: data, as: UTF8.self))) ?? .null)
    }

    private func signingKeys() async throws -> JSONValue {
        let (data, response) = try await web.send(URLRequest(url: URL(string: Self.issuer + "/.well-known/jwks.json")!, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 15))
        guard response.statusCode == 200 else { throw Problem.noConnection }
        return try JSONValue.parse(String(decoding: data, as: UTF8.self))
    }

    /// "error" is a word, or an object with a code.
    nonisolated static func code(_ said: JSONValue) -> String? { said["error"]?.stringValue ?? said["error"]?["code"]?.stringValue ?? said["code"]?.stringValue }

    nonisolated static func encoded(_ s: String) -> String {
        s.addingPercentEncoding(withAllowedCharacters: CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~"))!
    }
    nonisolated static func base64url(_ d: Data) -> String {
        d.base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
    }
    nonisolated static func unbase64url(_ s: some StringProtocol) -> Data? {
        let t = s.replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        return Data(base64Encoded: t + String(repeating: "=", count: (4 - t.count % 4) % 4))
    }
    nonisolated static func random() -> String { base64url(SymmetricKey(size: .bits256).withUnsafeBytes { Data($0) }) }
    nonisolated static func challenge(_ verifier: String) -> String { base64url(Data(SHA256.hash(data: Data(verifier.utf8)))) }

    /// Who signed in, by an ID token that OpenAI signed for this attempt.
    nonisolated static func person(in token: String, client: String, nonce: String, keys: JSONValue, now: Date) throws -> (subject: String, email: String?) {
        let parts = token.split(separator: ".", omittingEmptySubsequences: false)
        guard parts.count == 3, let head = unbase64url(parts[0]).flatMap({ try? JSONValue.parse(String(decoding: $0, as: UTF8.self)) }),
              let body = unbase64url(parts[1]).flatMap({ try? JSONValue.parse(String(decoding: $0, as: UTF8.self)) }), let signature = unbase64url(parts[2]),
              head["alg"]?.stringValue == "RS256", let kid = head["kid"]?.stringValue,
              let jwk = keys["keys"]?.arrayValue?.first(where: { $0["kid"]?.stringValue == kid && $0["kty"]?.stringValue == "RSA" }),
              let n = jwk["n"]?.stringValue.flatMap({ unbase64url($0) }), let e = jwk["e"]?.stringValue.flatMap({ unbase64url($0) }), let key = rsa(n, e),
              SecKeyVerifySignature(key, .rsaSignatureMessagePKCS1v15SHA256, Data("\(parts[0]).\(parts[1])".utf8) as CFData, signature as CFData, nil)
        else { throw Problem.notTrusted }
        let audience = body["aud"]?.arrayValue?.compactMap(\.stringValue) ?? [body["aud"]?.stringValue].compactMap { $0 }
        guard body["iss"]?.stringValue == issuer, audience.contains(client), body["nonce"]?.stringValue == nonce,
              let ends = body["exp"]?.doubleValue, now.timeIntervalSince1970 < ends + 60, let subject = body["sub"]?.stringValue, !subject.isEmpty
        else { throw Problem.notTrusted }
        return (subject, body["email"]?.stringValue)
    }

    /// The two numbers of a public key, in the wrapping macOS reads.
    nonisolated static func rsa(_ n: Data, _ e: Data) -> SecKey? {
        func piece(_ tag: UInt8, _ d: Data) -> Data {
            var size = [UInt8](), left = d.count
            if left < 128 { size = [UInt8(left)] } else {
                while left > 0 { size.insert(UInt8(left & 255), at: 0); left >>= 8 }
                size.insert(0x80 | UInt8(size.count), at: 0)
            }
            return Data([tag] + size) + d
        }
        func number(_ d: Data) -> Data {
            let d = Data(d.drop { $0 == 0 })
            return piece(2, (d.first ?? 0) >= 128 ? Data([0]) + d : d)
        }
        return SecKeyCreateWithData(piece(0x30, number(n) + number(e)) as CFData, [kSecAttrKeyType: kSecAttrKeyTypeRSA, kSecAttrKeyClass: kSecAttrKeyClassPublic] as CFDictionary, nil)
    }
}

/// Nothing of it is kept: no cache, no cookies; and a secret goes to its own
/// address only, never on to another.
final class QuietTransport: NSObject, HTTPTransport, URLSessionTaskDelegate {
    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let session = URLSession(configuration: .ephemeral)
        defer { session.finishTasksAndInvalidate() }
        let (data, response) = try await session.data(for: request, delegate: self)
        guard let http = response as? HTTPURLResponse else { throw ProviderError.badResponse("not HTTP") }
        return (data, http)
    }
    func urlSession(_: URLSession, task _: URLSessionTask, willPerformHTTPRedirection _: HTTPURLResponse, newRequest _: URLRequest) async -> URLRequest? { nil }
}

/// The browser comes back to an address on this Mac, which only this Mac can
/// reach. It is open while somebody is signing in, and hears one answer.
@MainActor
final class Loopback {
    private let listener: NWListener
    private let path: String
    private(set) var port: UInt16 = 0
    private var wanted: ([String: String]) -> Bool = { _ in false }
    private var done: (([String: String]?) -> Void)?

    static func open(path: String) async throws -> Loopback {
        let door = try Loopback(path: path)
        try await door.start()
        return door
    }

    private init(path: String) throws {
        let how = NWParameters.tcp
        how.requiredLocalEndpoint = .hostPort(host: .ipv4(.loopback), port: .any)
        listener = try NWListener(using: how)
        self.path = path
    }

    private func start() async throws {
        listener.newConnectionHandler = { [weak self] c in
            c.start(queue: .main)
            Task { @MainActor in self?.hear(c, Data()) }
        }
        try await withCheckedThrowingContinuation { (go: CheckedContinuation<Void, Error>) in
            var waiting: CheckedContinuation<Void, Error>? = go
            listener.stateUpdateHandler = { state in
                MainActor.assumeIsolated {
                    switch state {
                    case .ready: waiting?.resume(); waiting = nil
                    case .failed(let e), .waiting(let e): waiting?.resume(throwing: e); waiting = nil
                    case .cancelled: waiting?.resume(throwing: CancellationError()); waiting = nil
                    default: break
                    }
                }
            }
            listener.start(queue: .main)
        }
        port = listener.port?.rawValue ?? 0
    }

    func close() {
        listener.cancel()
        finish(nil)
    }

    private func finish(_ answer: [String: String]?) {
        let told = done
        done = nil
        told?(answer)
    }

    /// What the browser brought, once it is what was waited for.
    func answer(patience: TimeInterval, wanted: @escaping ([String: String]) -> Bool) async -> [String: String]? {
        self.wanted = wanted
        let clock = Task { [weak self] in
            try await Task.sleep(for: .seconds(patience))
            self?.finish(nil)
        }
        defer { clock.cancel() }
        return await withTaskCancellationHandler {
            await withCheckedContinuation { c in
                if Task.isCancelled { c.resume(returning: nil) } else { done = { c.resume(returning: $0) } }
            }
        } onCancel: { Task { @MainActor [weak self] in self?.finish(nil) } }
    }

    private func hear(_ c: NWConnection, _ before: Data) {
        c.receive(minimumIncompleteLength: 1, maximumLength: 16_384) { [weak self] data, _, ended, error in
            Task { @MainActor in
                guard let self, error == nil else { c.cancel(); return }
                let all = before + (data ?? Data())
                if all.range(of: Data("\r\n".utf8)) == nil {
                    if ended || all.count > 65_536 { c.cancel() } else { self.hear(c, all) }
                    return
                }
                let first = String(decoding: all.prefix { $0 != 13 }, as: UTF8.self)
                let query = Self.query(first, path: self.path)
                let good = query.map(self.wanted) ?? false
                c.send(content: Self.page(good), completion: .contentProcessed { _ in c.cancel() })
                if good, let query { self.finish(query) }
            }
        }
    }

    /// "GET /auth/callback?code=…&state=… HTTP/1.1"
    nonisolated static func query(_ line: String, path: String) -> [String: String]? {
        let words = line.split(separator: " ")
        guard words.count == 3, words[0] == "GET", let c = URLComponents(string: String(words[1])), c.path == path else { return nil }
        // (A form's space is a "+".)
        return Dictionary((c.percentEncodedQuery ?? "").split(separator: "&").compactMap { pair in
            let p = pair.split(separator: "=", maxSplits: 1, omittingEmptySubsequences: false).map { $0.replacingOccurrences(of: "+", with: " ").removingPercentEncoding ?? "" }
            return p.count == 2 ? (p[0], p[1]) : nil
        }, uniquingKeysWith: { a, _ in a })
    }

    static func page(_ good: Bool) -> Data {
        let words = good ? say("אפשר לחזור ל-Kitte", "You can go back to Kitte") : say("הדף הזה לא בשימוש", "This page is not in use")
        let html = "<!doctype html><html lang=\"\(AppLanguage.current == .hebrew ? "he" : "en")\" dir=\"\(AppLanguage.current == .hebrew ? "rtl" : "ltr")\"><meta charset=\"utf-8\"><title>Kitte</title><body style=\"font:600 28px system-ui;display:grid;place-items:center;height:90vh;margin:0;color:#101c35;background:#f3f6fb\">\(words)</body></html>"
        return Data("HTTP/1.1 \(good ? "200 OK" : "404 Not Found")\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: \(html.utf8.count)\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n\(html)".utf8)
    }
}
