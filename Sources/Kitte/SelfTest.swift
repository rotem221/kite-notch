import AppKit
import KitteKit

/// `Kitte --selftest`: checks the parts that can be checked without a
/// model or a user. Prints PASS/FAIL/WARN per check; exit code 1 on FAIL.
enum SelfTest {
    static func run() -> Int32 {
        var failed = false
        func report(_ ok: Bool?, _ name: String, _ detail: String = "") {
            let tag = ok == true ? "PASS" : ok == false ? "FAIL" : "WARN"
            if ok == false { failed = true }
            print("\(tag)  \(name)\(detail.isEmpty ? "" : ": \(detail)")")
        }

        let displays = ScreenCapturer.currentDisplays()
        report(!displays.isEmpty, "displays", displays.map { "\($0.name) \(Int($0.frame.width))x\(Int($0.frame.height))@\($0.scaleFactor)x" }.joined(separator: ", "))
        for d in displays {
            let size = ScreenshotSizing.fit(width: d.pixelWidth, height: d.pixelHeight, limits: .standard)
            let geo = ScreenshotGeometry(display: d, imageWidth: size.width, imageHeight: size.height)
            let center = geo.toGlobal(CGPoint(x: Double(size.width) / 2, y: Double(size.height) / 2))
            let ok = abs(center.x - d.frame.midX) < 2 && abs(center.y - d.frame.midY) < 2
            report(ok, "coordinate mapping \(d.name)", "screenshot \(size.width)x\(size.height), \(ImageLimits.standard.visualTokens(width: size.width, height: size.height)) visual tokens")
        }
        report(Permissions.screenRecording == .granted ? true : nil, "screen recording permission", Permissions.screenRecording == .granted ? "" : "not granted yet")
        report(Permissions.mayControl("com.apple.finder") ? true : nil, "control of apps", Permissions.mayControl("com.example.none") ? "every app" : "only chosen apps")
        report(Permissions.accessibility == .granted ? true : nil, "accessibility permission", Permissions.accessibility == .granted ? "" : "not granted yet")
        report((try? KeyMapping.parse("cmd+shift+t"))?.keyCode == 0x11, "key mapping")
        let policy = SafetyPolicy()
        let quit = try? ComputerAction.parse(name: "key", input: ["text": "cmd+q"])
        report(quit.map { policy.assess($0, context: RiskContext()).level == .dangerous } ?? false, "safety policy")
        report(SystemPrompt.build(contextNotes: [], displays: displays, activeIndex: 0).contains("macOS"), "system prompt")
        return failed ? 1 : 0
    }
}
