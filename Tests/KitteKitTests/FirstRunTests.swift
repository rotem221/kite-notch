import Foundation
import Testing
@testable import KitteKit

@Suite("First run")
struct FirstRunTests {
    @Test func aNewPersonStartsWithClaudeCodeAndTheSetup() {
        let s = AppSettings.firstRun
        #expect(s.provider.kind == .claudeCode)
        #expect(!s.setupDone)
        #expect(s.policy.mode == .riskyOnly)
    }

    @Test func settingsFromBeforeCountAsSetUp() throws {
        let old = Data(#"{"notchLook":"black"}"#.utf8)
        #expect(try JSONDecoder().decode(AppSettings.self, from: old).setupDone)
        let fresh = try JSONEncoder().encode(AppSettings.firstRun)
        #expect(try !JSONDecoder().decode(AppSettings.self, from: fresh).setupDone)
    }

    @Test func aRefusedKeyIsExplained() {
        for words in ["Not logged in · Please run /login", "Invalid API key · Fix external API key"] {
            #expect(ClaudeCodeSession.problem(words).errorDescription == BrainKey.refused(.claudeCode).errorDescription)
        }
        #expect(ClaudeCodeSession.problem("Credit balance is too low").errorDescription == BrainKey.empty(.claudeCode).errorDescription)
        #expect(ClaudeCodeSession.problem("error: unknown option '--bare'").errorDescription?.contains("claude update") == true)
        #expect(ClaudeCodeSession.explained("Overloaded") == "Claude Code: Overloaded")
    }

    @Test func aSurnameIsNotTheWakeWord() {
        #expect(Addressee.afterWakeWord("דנה תביא לי מים") == nil)
        #expect(Addressee.afterWakeWord("קייט תפתח את הפתקים") == "תפתח את הפתקים")
    }
}

@Suite struct QuitRequestTests {
    @Test func comesBackWhenSettingsClosesItForAPermission() {
        #expect(QuitRequest.comesBack(sender: "/System/Applications/System Settings.app/Contents/MacOS/System Settings", askedForScreen: false))
        #expect(QuitRequest.comesBack(sender: "/System/Library/ExtensionKit/Extensions/SecurityPrivacyExtension.appex/Contents/MacOS/SecurityPrivacyExtension", askedForScreen: false))
        #expect(QuitRequest.comesBack(sender: "/System/Library/PrivateFrameworks/TCC.framework/Support/tccd", askedForScreen: true))
    }

    @Test func staysClosedWhenAPersonQuitsOrTheMacShutsDown() {
        for sender in ["/System/Library/CoreServices/Dock.app/Contents/MacOS/Dock", "/System/Library/CoreServices/loginwindow.app/Contents/MacOS/loginwindow",
                       "/System/Applications/Utilities/Activity Monitor.app/Contents/MacOS/Activity Monitor", "/Applications/Other.app/Contents/MacOS/Other", "/usr/bin/osascript"] {
            #expect(!QuitRequest.comesBack(sender: sender, askedForScreen: true))
        }
        #expect(!QuitRequest.comesBack(sender: nil, askedForScreen: true))
        #expect(!QuitRequest.comesBack(sender: "/System/Library/CoreServices/Finder.app/Contents/MacOS/Finder", askedForScreen: false))
    }
}
