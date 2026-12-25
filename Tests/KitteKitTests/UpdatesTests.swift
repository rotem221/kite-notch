import Foundation
import Testing
@testable import KitteKit

@Suite struct UpdatesTests {
    private func answer(tag: String = "v1.2.0", name: String = "Kitte-1.2.0-update.zip", digest: String? = "sha256:" + String(repeating: "Ab", count: 32),
                        host: String = "api.github.com", draft: Bool = false) -> Data {
        let d = digest.map { "\"\($0)\"" } ?? "null"
        return Data("""
        {"tag_name":"\(tag)","body":"חדש","draft":\(draft),"prerelease":false,
         "assets":[{"name":"Kitte-1.2.0.dmg","url":"https://api.github.com/a/1","size":5,"digest":null},
                   {"name":"\(name)","url":"https://\(host)/a/2","size":7,"digest":\(d)}]}
        """.utf8)
    }

    @Test func versionsCompareByNumber() throws {
        let v = { try #require(AppVersion($0)) }
        #expect(try v("1.9.0") < v("1.10.0"))
        #expect(try v("v1.0") == v("1.0.0"))
        #expect(try !(v("1.1.0") < v("1.1.0")))
        #expect(try v("1.1.1") > v("1.1"))
        for bad in ["", "1..2", "abc", "1.0-beta", "1.-2", "1.2.3.4.5"] { #expect(AppVersion(bad) == nil) }
    }

    @Test func readsTheUpdateFileOnly() throws {
        let r = try #require(AppRelease(json: answer()))
        #expect(r.version.description == "1.2.0")
        #expect(r.file.path() == "/a/2")
        #expect(r.sha256 == String(repeating: "ab", count: 32))
    }

    @Test func refusesWhatCannotBeChecked() {
        #expect(AppRelease(json: answer(digest: nil)) == nil)
        #expect(AppRelease(json: answer(digest: "sha256:12")) == nil)
        #expect(AppRelease(json: answer(host: "example.com")) == nil)
        #expect(AppRelease(json: answer(name: "Kitte-9.9.9-update.zip")) == nil)
        #expect(AppRelease(json: answer(draft: true)) == nil)
        #expect(AppRelease(json: Data("{\"message\":\"Not Found\"}".utf8)) == nil)
    }
}
