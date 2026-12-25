import Foundation

/// One question, one text answer, from the brain chosen in Settings. Side
/// answers and research use it.
public enum TextModel {
    /// - Parameters:
    ///   - webTools: let it search and read the web itself.
    ///   - images: pictures that go with the question.
    ///   - keepReady: start a process for the next such question right away.
    ///   - timeout: the longest the answer may take, in seconds.
    @MainActor
    public static func complete(
        config: ProviderConfig, system: String, prompt: String, images: [ImagePayload] = [], webTools: Bool = false, keepReady: Bool = true, timeout: TimeInterval = 60
    ) async -> String? {
        switch config.kind {
        case .claudeCode where !webTools:
            // A process started ahead of time with these flags: the question goes
            // in on stdin, without the seconds Claude Code takes to start.
            guard let exe = ClaudeCodeProcess.findExecutable() else { return nil }
            let dir = quickDirectory()
            let args = ClaudeCodeProcess.arguments(config: config, system: system)
            let proc = ClaudeCodeProcess(executable: exe, arguments: args, workingDirectory: dir)
            let line = ClaudeCodeSession.line(prompt, images: images)
            // Too long: the process is stopped, and the exchange ends with nothing.
            let killer = Task { @MainActor in
                try? await Task.sleep(nanoseconds: UInt64(timeout * 1_000_000_000))
                if !Task.isCancelled { proc.stop() }
            }
            let events = try? await proc.exchange(line)
            killer.cancel()
            var reply: String?
            if let result = events?.last, result["is_error"]?.boolValue != true {
                reply = result["result"]?.stringValue?.trimmingCharacters(in: .whitespacesAndNewlines)
            }
            proc.stop()
            if keepReady { ClaudeCodeProcess.prewarm(executable: exe, arguments: args, workingDirectory: dir) }
            return reply.flatMap { $0.isEmpty ? nil : $0 }
        case .claudeCode:
            guard let exe = ClaudeCodeProcess.findExecutable(), let environment = try? ClaudeCodeProcess.environment() else { return nil }
            // Not in the bare mode, which has no web tools. Given a key, Claude
            // Code uses it and nothing else; without one it would look for the
            // person's own sign-in, so `environment()` never leaves it out.
            var args = ["-p", "--output-format", "text", "--strict-mcp-config", "--setting-sources", "",
                        "--disable-slash-commands", "--no-session-persistence", "--system-prompt", system, "--model", config.model]
            args += ["--tools", "WebSearch,WebFetch", "--allowedTools", "WebSearch,WebFetch"]
            if !config.effort.isEmpty { args += ["--effort", config.effort] }
            let dir = JSONFileStore.applicationSupport().directory.appendingPathComponent("side", isDirectory: true)
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            return await OneShotProcess.run(executable: exe, arguments: args, input: prompt, directory: dir, environment: environment, timeout: timeout)
        case .codex:
            let line = ClaudeCodeSession.line(prompt, images: images)
            let server = webTools ? CodexServer.forWeb() : .shared
            let runner = CodexRunner(config: config, system: system, web: webTools, server: server)
            let answer = Task { try await runner.exchange(line) }
            let killer = Task {
                try await Task.sleep(for: .seconds(timeout))
                answer.cancel()
            }
            let events = await withTaskCancellationHandler { try? await answer.value } onCancel: { answer.cancel() }
            killer.cancel()
            runner.close()
            if webTools { server.stop() } else if keepReady { prewarm(config: config, system: system) }
            return events.flatMap { try? ClaudeCodeSession.parseEvents($0) }.flatMap { clean($0.text.last ?? "") }
        }
    }

    /// nil for an empty answer.
    static func clean(_ text: String) -> String? {
        let t = text.trimmingCharacters(in: .whitespacesAndNewlines)
        return t.isEmpty ? nil : t
    }
}

/// Runs a command once and returns what it printed (nil on failure or timeout).
extension TextModel {
    /// Where quick one-question sessions run (kept apart from the task brain's).
    @MainActor static func quickDirectory() -> URL {
        let dir = JSONFileStore.applicationSupport().directory.appendingPathComponent("side", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir
    }

    /// Starts a quick process for this model and system prompt now, so the
    /// next question to it is answered without the start-up wait.
    @MainActor public static func prewarm(config: ProviderConfig, system: String) {
        if config.kind == .codex { CodexServer.shared.prewarm(.init(system: system, model: config.model)) }
        guard config.kind == .claudeCode, let exe = ClaudeCodeProcess.findExecutable() else { return }
        ClaudeCodeProcess.prewarm(executable: exe, arguments: ClaudeCodeProcess.arguments(config: config, system: system), workingDirectory: quickDirectory())
    }
}

public enum OneShotProcess {
    public nonisolated static func run(executable: URL, arguments: [String], input: String? = nil, directory: URL, environment: [String: String], timeout: TimeInterval) async -> String? {
        let p = Process()
        p.executableURL = executable
        let (flags, told) = PrivatePrompt.hidden(arguments, in: directory)
        let asked = input.flatMap { PrivatePrompt.write($0, in: directory) }
        defer { PrivatePrompt.drop(told); PrivatePrompt.drop(asked) }
        p.arguments = flags
        if input != nil {
            guard let asked, let read = try? FileHandle(forReadingFrom: asked) else { return nil }
            p.standardInput = read
        }
        p.currentDirectoryURL = directory
        p.environment = environment
        let out = Pipe()
        p.standardOutput = out
        p.standardError = FileHandle.nullDevice
        return await withTaskCancellationHandler {
            await withCheckedContinuation { (c: CheckedContinuation<String?, Never>) in
                let collected = LockedBytes()
                out.fileHandleForReading.readabilityHandler = { h in
                    let d = h.availableData
                    if d.isEmpty { h.readabilityHandler = nil } else { collected.append(d) }
                }
                p.terminationHandler = { proc in
                    out.fileHandleForReading.readabilityHandler = nil
                    collected.append(out.fileHandleForReading.readDataToEndOfFile())
                    let text = String(data: collected.data, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                    c.resume(returning: proc.terminationStatus == 0 && !text.isEmpty ? text : nil)
                }
                do { try p.run() } catch { c.resume(returning: nil); return }
                DispatchQueue.global().asyncAfter(deadline: .now() + timeout) { if p.isRunning { p.terminate() } }
            }
        } onCancel: {
            if p.isRunning { p.terminate() }
        }
    }
}

nonisolated final class LockedBytes: @unchecked Sendable {
    private let lock = NSLock()
    private var value = Data()
    func append(_ d: Data) { lock.lock(); value.append(d); lock.unlock() }
    var data: Data { lock.lock(); defer { lock.unlock() }; return value }
}
