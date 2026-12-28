import Foundation
import Testing
@testable import KitteKit

/// Kitte in Hebrew and in English.
@Suite struct Languages {
    static let sources = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent().appendingPathComponent("Sources")

    static func hebrew(_ s: some StringProtocol) -> Bool { s.unicodeScalars.contains { (0x05D0...0x05EA).contains($0.value) } }

    /// Files whose Hebrew is what people say to Kitte, or names it listens for.
    static let heard: Set<String> = ["Addressee.swift", "Memory.swift", "RequestTier.swift", "RoomTalk.swift", "SpeechIntent.swift", "GuideTalk.swift", "FollowTalk.swift", "Teaching.swift", "Utterance.swift", "FirstStep.swift", "Voice.swift", "Language.swift", "Prompts.swift"]
    /// Lines of words Kitte recognises, in files that also show texts.
    static let recognised = ["let done = [", "let refused = [", "(כיבוי|", "let starts = [", "says([", "hasPrefix(", "tag(\"he-IL\")", "\"מחק\", \"מחיקה\", \"רוקן\"", "\"K\": \"כ\"", "\"S\": \"ס\"", "\"P\": \"פ\"", "\"A\": \"א\"", #"(#"("#, "\\u{200F}", "|לשל|שלם|", "|שליח|לשלוח|", "|מחיק|למחוק|", #"(#"^("#, #"#"allow|approv"#, #"#"\brun|"#, #"#"turn|"#, #"(copy|show|reveal)"#, #"#"password|"#, #"String(#""#]

    /// No text on the screen is in Hebrew alone, and no English text has Hebrew in it.
    @Test func everyTextIsInBothLanguages() throws {
        var missing: [String] = [], mixed: [String] = []
        let files = FileManager.default.enumerator(at: Self.sources, includingPropertiesForKeys: nil)!.compactMap { $0 as? URL }.filter { $0.pathExtension == "swift" && $0.lastPathComponent != "QuietChecks.swift" } // made-up words of a check, not in the app
        #expect(files.count > 40)
        for file in files {
            let name = file.lastPathComponent
            for (i, raw) in try String(contentsOf: file, encoding: .utf8).split(separator: "\n", omittingEmptySubsequences: false).enumerated() {
                let line = raw.replacing(/(^|\s)\/\/.*$/, with: "").replacing("separator: \", \"", with: "")
                guard Self.hebrew(line) else { continue }
                let english = line.matches(of: /say\("(?:[^"\\]|\\.)*", "((?:[^"\\]|\\.)*)"/).map(\.output.1)
                if !name.hasSuffix("Demo.swift"), let bad = english.first(where: Self.hebrew) { mixed.append("\(name):\(i + 1) \(bad)") }
                if !Self.heard.contains(name), !line.contains("say("), !Self.recognised.contains(where: line.contains) { missing.append("\(name):\(i + 1)") }
            }
        }
        #expect(missing == [])
        #expect(mixed == [])
    }

    @Test func settingsKeepTheLanguage() throws {
        // Saved before there was a choice: Hebrew, as it was.
        #expect(try JSONDecoder().decode(AppSettings.self, from: Data("{}".utf8)).language == .hebrew)
        var s = AppSettings.firstRun
        #expect(s.language == .ofThisMac && s.voiceLocale == s.language.voiceLocale)
        s.language = .english
        #expect(try JSONDecoder().decode(AppSettings.self, from: JSONEncoder().encode(s)).language == .english)
        #expect(AppLanguage.hebrew.voiceLocale == "he-IL" && AppLanguage.english.voiceLocale.hasPrefix("en-"))
    }

    @Test func whatIsNewInTheRightLanguage() {
        let notes = "- מצייר בזמן אמת\n- גם באנגלית\n\n## English\n\n- Draws in real time\n- In English too"
        #expect(AppRelease.headline(notes, in: .hebrew) == "מצייר בזמן אמת")
        #expect(AppRelease.headline(notes, in: .english) == "Draws in real time")
        #expect(AppRelease.headline("- רק בעברית", in: .english) == "רק בעברית")
        #expect(AppRelease.headline("", in: .english) == "")
    }

    /// English requests are understood like Hebrew ones.
    @Test(arguments: ["Kitte, open Safari", "Kitte, write an email to Dana", "Kate, turn up the volume"]) func calledByName(_ text: String) {
        guard case .addressed(let rest) = Addressee.decide(text, context: AddressContext()) else { Issue.record("not heard: \(text)"); return }
        #expect(!rest.lowercased().hasPrefix("k"))
    }
    @Test func englishControl() {
        #expect(VoiceCommands.isStop("stop"))
        #expect(VoiceCommands.confirmation("yes") == true && VoiceCommands.confirmation("no") == false)
        #expect(VoiceCommands.isLookAgain("you can look"))
        #expect(VoiceCommands.isWait("wait"))
        #expect(VoiceCommands.isStopListening("stop listening"))
        #expect(Addressee.score("create a new folder on the desktop") >= 2)
        #expect(Addressee.score("I love this song so much") < 2)
        #expect(RequestTier.classify("draw me a cat") != .quick)
    }
}
