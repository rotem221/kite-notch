import Foundation
import Testing
@testable import KitteKit

/// A long conversation goes on in a new one before Claude Code starts taking
/// old pictures out of it (each time, all of it is read again).
@MainActor @Suite struct LongConversationTests {
    @MainActor final class Brain: ClaudeCodeRunner {
        var lines: [String] = [], renewedAt: [Int] = [], ready = 0, soFar: () -> String? = { nil }
        var notes = true, renews = true, calls: String?
        var keepsPictures: Bool { renews }
        func carryOn(from soFar: @escaping () -> String?) { self.soFar = soFar }
        func getReadyToRenew() { ready += 1 }
        func renew() -> Bool {
            guard renews else { return false }
            renewedAt.append(lines.count + 1)
            return true
        }
        func exchange(_ line: String) async throws -> [JSONValue] {
            lines.append(line)
            let note = notes && line.contains(KitteTools.notes) ? "{\"tool\":\"keep_notes\",\"text\":\"row 7 of 12 is done; total 1480\"}," : ""
            let text = "```json\n{\"calls\":[\(note)\(calls ?? "{\"tool\":\"left_click\",\"coordinate\":[\(lines.count),2]},{\"tool\":\"screenshot\"}")]}\n```"
            return [["type": "assistant", "message": ["content": [["type": "text", "text": .string(text)]]]], ["type": "result", "subtype": "success"]]
        }
    }

    private let picture = ImagePayload(base64: "AQ==", mediaType: "image/png", width: 10, height: 10)

    private func work(_ brain: Brain, rounds: Int, said: [Int: String] = [:]) async throws -> ClaudeCodeSession {
        let s = ClaudeCodeSession(config: .claudeCodeDefault, customTools: [], runner: brain)
        var next = TurnInput(userText: ["fix the made-up list", ElementText.opening + " Front app: Made-up"], images: [picture])
        for i in 1...rounds {
            let turn = try await s.send(next)
            next = TurnInput(toolResults: turn.toolCalls.map { c in
                ToolResult(toolUseID: c.id, toolset: c.toolset, content: [.text("OK")] + (c.name == "screenshot" ? [.image(picture)] : []))
            }, userText: said[i].map { [$0] } ?? [])
        }
        return s
    }

    @Test func itGoesOnInANewOneWithTheNotes() async throws {
        let brain = Brain()
        let s = try await work(brain, rounds: 60, said: [20: "skip the last row"])
        #expect(brain.lines.firstIndex { $0.contains(KitteTools.notes) } == ClaudeCodeSession.notesFrom - 1)
        #expect(brain.lines.filter { $0.contains("getting long") }.count == 1 && brain.ready == 1)
        #expect(brain.renewedAt == [ClaudeCodeSession.notesFrom + 1])
        let told = try #require(s.soFar)
        for part in ["fix the made-up list", "skip the last row", "row 7 of 12 is done; total 1480"] { #expect(told.contains(part), "\(part)") }
        #expect(!told.contains(ElementText.opening))
    }

    @Test func withoutNotesItStillDoesNotReachTheLimit() async throws {
        let brain = Brain(); brain.notes = false
        _ = try await work(brain, rounds: 100)
        #expect(brain.renewedAt == [ClaudeCodeSession.renewFrom + 1])
    }

    @Test func aBrainThatLooksAfterItselfIsLeftAlone() async throws {
        let brain = Brain(); brain.renews = false
        _ = try await work(brain, rounds: 100)
        #expect(brain.renewedAt.isEmpty && brain.ready == 0 && !brain.lines.contains { $0.contains(KitteTools.notes) })
    }

    @Test func aNewOneNeedsToSeeTheScreen() async throws {
        let brain = Brain()
        let s = try await work(brain, rounds: ClaudeCodeSession.notesFrom)
        _ = try await s.send(TurnInput(userText: ["and what now?"]))
        #expect(brain.renewedAt.isEmpty)
        _ = try await s.send(TurnInput(userText: ["go on"], images: [picture]))
        #expect(brain.renewedAt.count == 1)
    }

    @Test func whatTheUserSaidOutlastsWhatWasDone() async throws {
        let brain = Brain()
        let s = try await work(brain, rounds: 45, said: [2: "never touch the blue row"])
        for i in 0..<30 { _ = try await s.send(TurnInput(toolResults: [], userText: ["[Kitte]: " + String(repeating: "x", count: 10) + "\(i)"], images: [])) }
        #expect(s.soFar?.contains("never touch the blue row") == true)
    }

    /// The real runner: a new process, told everything, and once more if the
    /// first one does not start.
    @Test func theProcessIsANewOneAndIsTold() async throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kite-renew-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: dir) }
        let exe = dir.appendingPathComponent("claude")
        let result = #"echo '{"type":"assistant","message":{"content":[{"type":"text","text":"ok"}]}}'; echo '{"type":"result","subtype":"success"}'"#
        try """
        #!/bin/sh
        cd "$(dirname "$0")"
        echo "$*" >> starts
        [ $(wc -l < starts) -eq 2 ] && exit 1
        while IFS= read -r l; do printf '%s\\n' "$l" >> heard; \(result); done
        """.write(to: exe, atomically: true, encoding: .utf8)
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: exe.path)
        let p = ClaudeCodeProcess(executable: exe, arguments: ["-p"], workingDirectory: dir, key: { "made-up" })
        let s = ClaudeCodeSession(config: .claudeCodeDefault, customTools: [], runner: p)
        _ = try await s.send(TurnInput(userText: ["the made-up task"]))
        #expect(p.renew())
        _ = try await s.send(TurnInput(userText: ["go on"]))
        _ = try await s.send(TurnInput(userText: ["and on"]))
        p.stop()
        let starts = try String(contentsOf: dir.appendingPathComponent("starts"), encoding: .utf8).split(separator: "\n")
        let heard = try String(contentsOf: dir.appendingPathComponent("heard"), encoding: .utf8).split(separator: "\n")
        #expect(starts.count == 3 && Set(starts).count == 3 && !starts.contains { $0.contains("--resume") })
        #expect(heard.count == 3 && heard[1].contains("the made-up task") && heard[1].contains("go on") && !heard[2].contains("the made-up task"))
    }
}
