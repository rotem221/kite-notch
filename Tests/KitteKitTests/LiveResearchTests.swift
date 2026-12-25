import Foundation
import Testing
@testable import KitteKit

/// Real network and a real model; runs only with KITTE_LIVE=1.
@MainActor @Suite struct LiveResearch {
    @Test(.enabled(if: ProcessInfo.processInfo.environment["KITTE_LIVE"] == "1"))
    func pagesReadByKitte() async {
        let q = "איך מגדלים עגבניות שרי במרפסת בישראל, מה צריך ומתי לשתול"
        let start = Date()
        let pages = await WebResearch.read(q)
        print("LIVE pages:", pages.count, pages.map { "\($0.url.host() ?? "") \($0.text.count)" })
        var c = ProviderConfig.claudeCodeDefault
        c.model = "claude-sonnet-5-5"; c.effort = "low"
        let answer = await WebResearch.run(q, config: c)
        print("LIVE seconds:", Int(Date().timeIntervalSince(start)))
        print("LIVE answer:", answer ?? "nil")
        #expect(pages.count >= 3)
        #expect(answer != nil)
    }
}
