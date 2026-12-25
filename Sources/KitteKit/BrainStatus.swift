import Foundation

/// Is the brain (Claude Code or Codex) on this Mac, and is there a key (or a ChatGPT plan) for it?
public enum BrainStatus: Sendable, Equatable {
    case missing
    case noKey
    /// Installed, with a key, but it did not start in time.
    case unknown
    case ready

    /// The model that really answers with this key: the wanted one, else the
    /// lighter one Kitte uses for short requests. nil when neither does.
    @MainActor
    public static func answering(_ config: ProviderConfig) async -> String? {
        let wanted = config.model
        if config.kind == .codex {
            for model in [wanted, ""] {
                var c = config
                c.model = model
                c.effort = "low"
                if await TextModel.complete(config: c, system: "Reply briefly.", prompt: "Reply with the word ok.", timeout: 40) != nil { return model }
            }
            return nil
        }
        guard let executable = ClaudeCodeProcess.findExecutable(), let environment = try? ClaudeCodeProcess.environment() else { return nil }
        for model in [wanted, "claude-sonnet-5-5"] {
            let answer = await OneShotProcess.run(
                executable: executable,
                arguments: ["--bare", "-p", "Reply with the word ok.", "--model", model, "--tools", "", "--strict-mcp-config", "--setting-sources", "", "--no-session-persistence"],
                directory: TextModel.quickDirectory(), environment: environment, timeout: 40)
            if answer != nil { return model }
        }
        return nil
    }

    @MainActor
    public static func isInstalled(_ kind: ProviderKind) -> Bool {
        kind == .codex ? CodexServer.findExecutable() != nil : ClaudeCodeProcess.findExecutable() != nil
    }

    @MainActor
    public static func check(_ kind: ProviderKind) async -> BrainStatus {
        guard isInstalled(kind) else { return .missing }
        if kind == .codex { return await CodexServer.shared.status() }
        return BrainKey.read(kind) != nil ? .ready : .noKey
    }
}
