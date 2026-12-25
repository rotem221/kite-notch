import Foundation
import Testing
@testable import KitteKit

@MainActor @Suite struct PrivatePromptTests {
    /// A made-up brain that says how it was started, what is in the file it was given, and what it was asked.
    private func brain(_ folder: URL) throws -> URL {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let exe = folder.appendingPathComponent("brain")
        try """
        #!/bin/sh
        flags="$*"
        while [ $# -gt 0 ]; do [ "$1" = "--system-prompt-file" ] && { mode=$(stat -f %Lp "$2"); told=$(cat "$2"); }; shift; done
        echo "flags: $flags"; echo "mode: $mode"; echo "told: $told"
        echo "asked: $(head -1)"
        """.write(to: exe, atomically: true, encoding: .utf8)
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: exe.path)
        return exe
    }

    private func left(_ folder: URL) -> Int { (try? FileManager.default.contentsOfDirectory(atPath: folder.appendingPathComponent("prompts").path).count) ?? 0 }

    @Test func theInstructionsOfTheBrainAreNotOnItsCommandLine() async throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let (box, lines) = try ClaudeCodeProcess.spawn(executable: try brain(folder), arguments: ["-p", "--system-prompt", "secret memory", "--model", "m"], workingDirectory: folder, environment: ProcessInfo.processInfo.environment)
        box.send("hello")
        var said: [String] = []
        for await l in lines { said.append(l) }
        #expect(said.first?.contains("secret") == false && said.first?.contains("--model m") == true)
        #expect(said.contains("told: secret memory") && said.contains("mode: 600"))
        #expect(left(folder) == 0)
    }

    @Test func aShortQuestionIsNotOnTheCommandLineEither() async throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let said = await OneShotProcess.run(executable: try brain(folder), arguments: ["-p", "--system-prompt", "secret memory"], input: "a private question", directory: folder, environment: ProcessInfo.processInfo.environment, timeout: 20)
        let lines = (said ?? "").components(separatedBy: "\n")
        #expect(lines.first?.contains("secret") == false && lines.first?.contains("private") == false)
        #expect(lines.contains("told: secret memory") && lines.contains("asked: a private question"))
        #expect(left(folder) == 0)
    }

    @Test func whatAnOlderRunLeftGoesAway() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let old = try #require(PrivatePrompt.write("old", in: folder))
        try FileManager.default.setAttributes([.modificationDate: Date(timeIntervalSinceNow: -7200)], ofItemAtPath: old.path)
        let new = try #require(PrivatePrompt.write("new", in: folder))
        #expect(!FileManager.default.fileExists(atPath: old.path) && FileManager.default.fileExists(atPath: new.path))
    }
}
