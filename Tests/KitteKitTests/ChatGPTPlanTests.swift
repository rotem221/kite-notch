import Foundation
import Security
import Testing
@testable import KitteKit

/// Plays OpenAI's sign-in, with a key pair made for the test. Nothing leaves
/// this Mac, and no real account is near it.
final class FakeOpenAI: HTTPTransport, @unchecked Sendable {
    nonisolated(unsafe) static let secret = SecKeyCreateRandomKey([kSecAttrKeyType: kSecAttrKeyTypeRSA, kSecAttrKeySizeInBits: 2048] as CFDictionary, nil)!
    static let client = "oaiapp_made_up"
    var calls: [(path: String, fields: [String: String])] = []
    var scope = ChatGPTPlan.scopes
    var nonce = "", subject = "person-1", audience = FakeOpenAI.client, issuer = ChatGPTPlan.issuer
    var status = 200, error: String?, offline = false
    /// How long an answer takes.
    var slow = 0.0
    private var count = 0

    func asked(_ grant: String) -> [[String: String]] { calls.map(\.fields).filter { $0["grant_type"] == grant } }

    static var keys: JSONValue {
        // The two numbers, out of the wrapping: 30 82 .. .. 02 82 01 01 00 <256> 02 03 <3>
        let der = SecKeyCopyExternalRepresentation(SecKeyCopyPublicKey(secret)!, nil)! as Data
        let e = der.suffix(3), n = der.dropLast(5).suffix(256)
        return ["keys": [["kid": "other", "kty": "RSA", "n": "AQAB", "e": "AQAB"], ["kid": "k1", "kty": "RSA", "alg": "RS256", "n": .string(ChatGPTPlan.base64url(n)), "e": .string(ChatGPTPlan.base64url(e))]]]
    }

    func idToken(exp: Double = Date().timeIntervalSince1970 + 3600, alg: String = "RS256") -> String {
        let head: JSONValue = ["alg": .string(alg), "kid": "k1"]
        let body: JSONValue = ["iss": .string(issuer), "aud": .array([.string(audience)]), "sub": .string(subject), "nonce": .string(nonce), "exp": .number(exp), "email": "someone+test@example.com"]
        let text = [head, body].map { ChatGPTPlan.base64url(Data($0.encodedString().utf8)) }.joined(separator: ".")
        let signature = SecKeyCreateSignature(Self.secret, .rsaSignatureMessagePKCS1v15SHA256, Data(text.utf8) as CFData, nil)! as Data
        return text + "." + ChatGPTPlan.base64url(signature)
    }

    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        if slow > 0 { try await Task.sleep(for: .seconds(slow)) }
        if offline { throw URLError(.notConnectedToInternet) }
        let url = request.url!
        #expect(url.scheme == "https" && ["auth.openai.com", "api.openai.com"].contains(url.host()))
        #expect(url.query() == nil) // nothing secret in an address
        let fields = Loopback.query("GET /x?\(String(decoding: request.httpBody ?? Data(), as: UTF8.self)) HTTP/1.1", path: "/x") ?? [:]
        calls.append((url.path(), fields))
        var answer: JSONValue = [:]
        switch url.path() {
        case "/.well-known/jwks.json": answer = Self.keys
        case "/v1/models": answer = ["models": [["slug": "a", "display_name": "A", "visibility": "list"], ["slug": "b", "visibility": "hide"]]]
        case "/api/accounts/oauth/token":
            if status == 200 { count += 1 }
            if let error { answer = ["error": .string(error)] } else {
                answer = ["access_token": .string("access-\(count)"), "refresh_token": .string("refresh-\(count)"), "id_token": .string(idToken()), "expires_in": 3600, "scope": .string(scope), "token_type": "Bearer"]
            }
        default: break
        }
        return (Data(answer.encodedString().utf8), HTTPURLResponse(url: url, statusCode: url.path().hasSuffix("jwks.json") ? 200 : status, httpVersion: nil, headerFields: nil)!)
    }
}

@MainActor @Suite("ChatGPT plan")
struct ChatGPTPlanTests {
    final class Shelf { var kept: String?; var full = false }
    let web = FakeOpenAI(), shelf = Shelf()

    func plan(now: @escaping () -> Date = Date.init) -> ChatGPTPlan {
        let shelf = shelf
        return ChatGPTPlan(web: web, load: { shelf.kept }, save: { if shelf.full { return false }; shelf.kept = $0; return true }, now: now)
    }

    /// The way back from the browser, without the browser.
    func back(_ a: ChatGPTPlan.Attempt, _ more: [String: String] = [:]) -> [String: String] {
        web.nonce = a.nonce
        return ["code": "one-time", "state": a.state, "client_id": FakeOpenAI.client].merging(more) { _, new in new }
    }

    func signedIn(now: @escaping () -> Date = Date.init) async throws -> ChatGPTPlan {
        let p = plan(now: now), a = ChatGPTPlan.Attempt(redirect: "http://127.0.0.1:1/auth/callback")
        try await p.finish(a, back(a))
        return p
    }

    func problem(_ body: () async throws -> Void) async -> ChatGPTPlan.Problem? {
        do { try await body(); return nil } catch { return error as? ChatGPTPlan.Problem }
    }

    // MARK: Signing in

    @Test func theFirstTimeItRegistersByName() {
        let a = ChatGPTPlan.Attempt(state: "s", nonce: "n", verifier: "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk", redirect: "http://127.0.0.1:1455/auth/callback")
        let url = ChatGPTPlan.page(a, record: .init(host: "urn:uuid:1"))
        let q = Dictionary(uniqueKeysWithValues: URLComponents(url: url, resolvingAgainstBaseURL: false)!.queryItems!.map { ($0.name, $0.value!) })
        #expect(url.absoluteString.hasPrefix("https://auth.openai.com/api/accounts/authorize?"))
        #expect(q == ["client_id": "dynamic_agent_client", "agent_name_hint": "Kitte", "ext_agent_host_id": "urn:uuid:1", "response_type": "code", "redirect_uri": "http://127.0.0.1:1455/auth/callback",
                      "scope": "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct", "resource": "https://api.openai.com/v1", "state": "s", "nonce": "n",
                      // (The example of RFC 7636.)
                      "code_challenge_method": "S256", "code_challenge": "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM"])
    }

    @Test func laterItReturnsAsTheSameOne() {
        let a = ChatGPTPlan.Attempt(redirect: "http://127.0.0.1:1/auth/callback", client: "oaiapp_1")
        let url = ChatGPTPlan.page(a, record: .init(host: "h", client: "oaiapp_1", email: "a+b@example.com", idToken: "id", askAgain: true)).absoluteString
        #expect(url.contains("client_id=oaiapp_1") && url.contains("id_token_hint=id") && url.contains("login_hint=a%2Bb%40example.com") && url.contains("prompt=consent"))
        #expect(!url.contains("agent_name_hint") && !url.contains("dynamic_agent_client"))
    }

    @Test func everyAttemptIsNew() {
        let a = ChatGPTPlan.Attempt(), b = ChatGPTPlan.Attempt()
        #expect(Set([a.state, a.nonce, a.verifier, b.state, b.nonce, b.verifier]).count == 6 && a.verifier.count == 43)
    }

    @Test func theCodeBecomesASignInThatIsKept() async throws {
        let p = plan()
        #expect(!p.isOn && !p.isWanted)
        let a = ChatGPTPlan.Attempt(redirect: "http://127.0.0.1:1/auth/callback")
        try await p.finish(a, back(a, ["scope": "x"]))
        #expect(p.isOn && p.isWanted && p.email == "someone+test@example.com")
        #expect(web.asked("authorization_code") == [["grant_type": "authorization_code", "client_id": FakeOpenAI.client, "code": "one-time", "code_verifier": a.verifier, "redirect_uri": a.redirect, "resource": "https://api.openai.com/v1"]])
        #expect(try await p.token() == "access-1")
        // Kitte is opened again: it is still there, and the same Mac.
        let again = plan()
        #expect(again.isOn && again.record == p.record)
        #expect(again.record.host.hasPrefix("urn:uuid:") && UUID(uuidString: String(again.record.host.dropFirst(9))) != nil)
    }

    @Test func whatDoesNotFitIsNotTaken() async throws {
        let a = ChatGPTPlan.Attempt(redirect: "r"), p = plan()
        #expect(await problem { try await p.finish(a, back(a, ["state": "another"])) } == .notTrusted)
        #expect(await problem { try await p.finish(a, back(a, ["iss": "https://example.com"])) } == .notTrusted)
        #expect(await problem { try await p.finish(a, back(a, ["client_id": "dynamic_agent_client"])) } == .notTrusted)
        #expect(await problem { try await p.finish(a, ["code": "c", "state": a.state]) } == .notTrusted)
        #expect(web.calls.isEmpty) // the code was not used
        #expect(await problem { try await p.finish(a, back(a, ["error": "access_denied"])) } == .declined)
        #expect(!p.isOn && !p.isWanted)
    }

    @Test func theSignatureAndWhatItSaysAreChecked() throws {
        web.nonce = "n"
        let now = Date()
        func check(_ t: String, client: String = FakeOpenAI.client, nonce: String = "n", keys: JSONValue = FakeOpenAI.keys) throws { _ = try ChatGPTPlan.person(in: t, client: client, nonce: nonce, keys: keys, now: now) }
        let good = web.idToken()
        try check(good)
        #expect(throws: ChatGPTPlan.Problem.notTrusted) { try check(good, client: "oaiapp_other") }
        #expect(throws: ChatGPTPlan.Problem.notTrusted) { try check(good, nonce: "other") }
        #expect(throws: ChatGPTPlan.Problem.notTrusted) { try check(good, keys: ["keys": []]) }
        #expect(throws: ChatGPTPlan.Problem.notTrusted) { try check(web.idToken(exp: now.timeIntervalSince1970 - 120)) }
        #expect(throws: ChatGPTPlan.Problem.notTrusted) { try check(web.idToken(alg: "none")) }
        var parts = good.split(separator: ".").map(String.init)
        web.subject = "someone-else"
        parts[1] = web.idToken().split(separator: ".").map(String.init)[1] // another person, the same signature
        #expect(throws: ChatGPTPlan.Problem.notTrusted) { try check(parts.joined(separator: ".")) }
        #expect(throws: ChatGPTPlan.Problem.notTrusted) { try check("a.b") }
        web.issuer = "https://example.com"
        #expect(throws: ChatGPTPlan.Problem.notTrusted) { try check(web.idToken()) }
    }

    @Test func withoutLeaveForThePlanItIsNotUsed() async throws {
        web.scope = "openid profile email"
        let p = plan(), a = ChatGPTPlan.Attempt(redirect: "r")
        #expect(await problem { try await p.finish(a, back(a)) } == .notAllowed)
        #expect(!p.isOn && !p.isWanted && p.record.client == FakeOpenAI.client && p.record.askAgain)
    }

    @Test func anotherAccountIsNotMixedIn() async throws {
        let p = try await signedIn()
        await p.signOut()
        web.subject = "person-2"
        let host = p.record.host, a = ChatGPTPlan.Attempt(redirect: "r", client: p.record.client)
        #expect(await problem { try await p.finish(a, back(a)) } == .again)
        #expect(!p.isOn && p.record.client == nil && p.record.subject == nil && p.record.host == host)
    }

    @Test func aFullKeychainIsTold() async throws {
        shelf.full = true
        let p = plan(), a = ChatGPTPlan.Attempt(redirect: "r")
        #expect(await problem { try await p.finish(a, back(a)) } == .notKept)
        #expect(!p.isOn)
    }

    // MARK: The way back from the browser

    /// All of it, with the address on this Mac: the "browser" is the test.
    @Test func theBrowserComesBack() async throws {
        let p = plan(), web = web
        var answers: [Int] = []
        let told = await p.signIn(open: { url in
            let q = Dictionary(uniqueKeysWithValues: URLComponents(url: url, resolvingAgainstBaseURL: false)!.queryItems!.map { ($0.name, $0.value!) })
            web.nonce = q["nonce"]!
            let base = q["redirect_uri"]!
            #expect(base.hasPrefix("http://127.0.0.1:") && base.hasSuffix("/auth/callback"))
            _ = Task { @MainActor in
                for address in [base.replacingOccurrences(of: "/auth/callback", with: "/favicon.ico"), base + "?code=c&state=forged&client_id=x", base + "?code=c&scope=a+b&state=\(q["state"]!)&client_id=\(FakeOpenAI.client)"] {
                    let (_, r) = try await URLSession(configuration: .ephemeral).data(from: URL(string: address)!)
                    answers.append((r as! HTTPURLResponse).statusCode)
                }
            }
        }, patience: 10)
        #expect(told == nil && p.isOn, "\(told ?? "")")
        try await Task.sleep(for: .milliseconds(200))
        #expect(answers == [404, 404, 200])
    }

    @Test func nobodyComesBack() async throws {
        #expect(await plan().signIn(open: { _ in }, patience: 0.2) == ChatGPTPlan.Problem.tookTooLong.words)
        let p = plan()
        let t = Task { await p.signIn(open: { _ in }, patience: 30) }
        try await Task.sleep(for: .milliseconds(200))
        t.cancel()
        let at = Date()
        #expect(await t.value == "" && Date().timeIntervalSince(at) < 2)
    }

    // MARK: The token

    @Test func aNewTokenComesBeforeTheOldOneEnds() async throws {
        var at = Date()
        let p = try await signedIn(now: { at })
        #expect(try await p.token() == "access-1")
        at += 3000 + 1
        // Several ask at once: one new token, and the old "refresh" is never used twice.
        async let a = p.token(), b = p.token(), c = p.token()
        #expect(try await [a, b, c] == ["access-2", "access-2", "access-2"])
        #expect(web.asked("refresh_token") == [["grant_type": "refresh_token", "client_id": FakeOpenAI.client, "refresh_token": "refresh-1", "resource": "https://api.openai.com/v1"]])
        #expect(plan().record.refresh == "refresh-2")
    }

    @Test func aMomentWithoutInternetLosesNothing() async throws {
        var at = Date()
        let p = try await signedIn(now: { at })
        web.offline = true
        at += 3100
        #expect(try await p.token() == "access-1") // it still works for a while
        at += 1000
        await #expect(throws: ProviderError.self) { try await p.token() }
        #expect(p.isOn)
        web.offline = false
        web.status = 503
        await #expect(throws: ProviderError.self) { try await p.token() }
        web.status = 200
        #expect(try await p.token() == "access-2" && p.isOn)
    }

    /// Disconnected in ChatGPT: it says so, and does not go over to a paid key.
    @Test(arguments: ["invalid_grant", "refresh_token_expired", "refresh_token_reused"])
    func anEndedSignInIsTold(_ code: String) async throws {
        var at = Date()
        let p = try await signedIn(now: { at })
        at += 4000
        web.status = 400
        web.error = code
        await #expect(throws: ChatGPTPlan.signInAgain) { try await p.token() }
        #expect(!p.isOn && p.isWanted && p.record.client == FakeOpenAI.client)
        let server = CodexServer(start: { _ in Issue.record("Codex was started"); return FakeCodex() }, key: { "sk-test" }, plan: p)
        #expect(await server.status() == .noKey)
        await #expect(throws: ChatGPTPlan.signInAgain) { _ = try await server.request("model/list", [:]) }
    }

    @Test func signingOutEndsItOnBothSides() async throws {
        let p = try await signedIn()
        #expect(await p.signOut())
        #expect(!p.isOn && !p.isWanted && p.email == nil && p.record.client == FakeOpenAI.client)
        #expect(web.calls.last?.path == "/api/accounts/oauth/revoke" && web.calls.last?.fields == ["token": "refresh-1", "token_type_hint": "refresh_token", "client_id": FakeOpenAI.client])
        #expect(!shelf.kept!.contains("refresh-1") && !shelf.kept!.contains("access-1"))
    }

    @Test func signingOutWhileANewTokenIsOnItsWay() async throws {
        var at = Date()
        let p = try await signedIn(now: { at })
        at += 4000
        web.slow = 0.3
        let late = Task { try await p.token() }
        try await Task.sleep(for: .milliseconds(50))
        await p.signOut()
        _ = try? await late.value
        #expect(!p.isOn && p.record.access == nil)
    }

    @Test func theModelsOfThePlan() async throws {
        #expect(await signedInModels() == [CodexServer.Model(id: "a", name: "A", isDefault: false)])
    }
    func signedInModels() async -> [CodexServer.Model]? { try? await signedIn().models() }

    // MARK: Codex on the plan

    final class Codexes { var made: [(token: String?, codex: FakeCodex)] = [] }

    func server(_ p: ChatGPTPlan, _ all: Codexes, turns: [[JSONValue]]) -> CodexServer {
        CodexServer(start: { token in
            let c = FakeCodex()
            c.turns = turns
            all.made.append((token, c))
            return c
        }, key: { "sk-test" }, plan: p)
    }
    func session(_ s: CodexServer) -> ClaudeCodeSession {
        ClaudeCodeSession(config: .codexDefault, customTools: [], runner: CodexRunner(config: .codexDefault, system: "S", server: s), brand: "Codex")
    }
    let answer = FakeCodex.reply(["one"]) + [FakeCodex.end]

    @Test func codexGetsTheTokenAndNoKey() async throws {
        let all = Codexes(), s = server(try await signedIn(), all, turns: [answer])
        #expect(await s.status() == .ready)
        #expect(try await session(s).send(TurnInput(userText: ["hi"])).text == ["one"])
        #expect(all.made.count == 1 && all.made[0].token == "access-1")
        #expect(all.made[0].codex.asked("account/login/start").isEmpty)
        #expect(all.made[0].codex.asked("initialize").first?["clientInfo"]?["name"] == "Kitte")
        // A model of the plan, not one that only Codex knows of.
        #expect(all.made[0].codex.asked("thread/start").last?["model"] == "a")
        let a = CodexServer.arguments(plan: true)
        for wanted in ["model_provider=\"openai_chatgpt_plan\"", "model_providers.openai_chatgpt_plan.env_key=\"ACCESS_TOKEN\"", "model_providers.openai_chatgpt_plan.requires_openai_auth=false",
                       "model_providers.openai_chatgpt_plan.supports_websockets=false", "model_providers.openai_chatgpt_plan.base_url=\"https://api.openai.com/v1\"", "features.tool_search=false"] { #expect(a.contains(wanted)) }
        #expect(!CodexServer.arguments().joined().contains("chatgpt_plan"))
    }

    /// An hour passed: the next request begins with a new token, and the
    /// conversation goes on from where it was.
    @Test func afterAnHourTheConversationGoesOn() async throws {
        var at = Date()
        let all = Codexes(), s = server(try await signedIn(now: { at }), all, turns: [answer, answer]), talk = session(s)
        _ = try await talk.send(TurnInput(userText: ["open the made-up report"]))
        at += 3300
        #expect(try await talk.send(TurnInput(userText: ["go on"])).text == ["one"])
        #expect(all.made.map(\.token) == ["access-1", "access-2"] && !all.made[0].codex.isRunning)
        #expect(all.made[1].codex.asked("turn/start").map { $0.encodedString() }.joined().contains("open the made-up report"))
    }

    @Test func aRefusedTokenIsReplacedOnce() async throws {
        let no: JSONValue = ["message": "unauthorized", "codexErrorInfo": ["responseStreamDisconnected": ["httpStatusCode": 401]]]
        let refused = [FakeCodex.event("error", ["willRetry": true, "error": no])]
        let all = Codexes(), p = try await signedIn()
        let s = CodexServer(start: { token in
            let c = FakeCodex()
            c.turns = [all.made.isEmpty ? refused : answer]
            all.made.append((token, c))
            return c
        }, key: { nil }, plan: p)
        #expect(try await session(s).send(TurnInput(userText: ["hi"])).text == ["one"])
        #expect(all.made.map(\.token) == ["access-1", "access-2"])
        // Refused again and again: told, and not asked forever.
        let never = Codexes(), n = server(p, never, turns: [refused, refused])
        await #expect(throws: ChatGPTPlan.notAccepted) { _ = try await session(n).send(TurnInput(userText: ["hi"])) }
        #expect(never.made.count == 2)
    }

    @Test func theLimitIsToldAsItIs() {
        // As the real Codex 0.172 passes them on.
        func said(_ status: Int?, _ details: String = "") -> JSONValue { ["message": "Reconnecting... 1/5", "codexErrorInfo": ["responseStreamDisconnected": ["httpStatusCode": status.map { .number(Double($0)) } ?? .null]], "additionalDetails": .string(details)] }
        for (error, words) in [(said(429), ChatGPTPlan.limitReached), (said(403), ChatGPTPlan.notEligible), (said(503), ChatGPTPlan.busy), (said(401), ChatGPTPlan.notAccepted),
                               (said(nil, "stream disconnected before completion: Usage limit reached."), ChatGPTPlan.limitReached)] {
            #expect(CodexRunner.explained(error, onPlan: true) == words)
        }
        #expect(CodexRunner.planProblem(said(nil, "error sending request")) == nil && CodexRunner.planProblem(said(500)) == nil)
        #expect(CodexRunner.explained(["message": "", "codexErrorInfo": "usageLimitExceeded"], onPlan: true) == ChatGPTPlan.limitReached)
        #expect(CodexRunner.explained(["message": "", "codexErrorInfo": "usageLimitExceeded"]) == BrainKey.empty(.codex))
    }
}
