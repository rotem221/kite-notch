namespace Kitte.Core;

/// <summary>Is the brain (Claude Code or Codex) on this PC, and is there a key (or a ChatGPT plan) for it?</summary>
public enum BrainStatus
{
    Missing,
    NoKey,
    /// <summary>Installed, with a key, but it did not start in time.</summary>
    Unknown,
    Ready,
}

public static partial class BrainStatuses
{
    extension(BrainStatus)
    {
        /// <summary>The model that really answers with this key: the wanted one, else the
        /// lighter one Kitte uses for short requests. Null when neither does.</summary>
        public static async Task<string?> Answering(ProviderConfig config)
        {
            if (config.Kind == ProviderKind.Codex)
            {
                foreach (var model in new[] { config.Model, "" })
                    if (await TextModel.Complete(config with { Model = model, Effort = "low" }, system: "Reply briefly.", prompt: "Reply with the word ok.", timeout: 40) is not null) return model;
                return null;
            }
            if (ClaudeCodeProcess.FindExecutable() is not { } executable) return null;
            IReadOnlyDictionary<string, string> environment;
            // (No key.)
            try { environment = ClaudeCodeProcess.Environment(); } catch (ProviderError) { return null; }
            foreach (var model in new[] { config.Model, "claude-sonnet-5-5" })
            {
                var answer = await OneShotProcess.Run(
                    executable: executable,
                    arguments: ClaudeCodeProcess.Bare(["-p", "Reply with the word ok.", "--model", model, "--tools", "", "--strict-mcp-config", "--setting-sources", "", "--no-session-persistence"]),
                    directory: TextModel.QuickDirectory(), environment: environment, timeout: 40);
                if (answer is not null) return model;
            }
            return null;
        }

        public static bool IsInstalled(ProviderKind kind) =>
            (kind == ProviderKind.Codex ? CodexServer.FindExecutable() : ClaudeCodeProcess.FindExecutable()) is not null;

        public static async Task<BrainStatus> Check(ProviderKind kind)
        {
            if (!BrainStatus.IsInstalled(kind)) return BrainStatus.Missing;
            if (kind == ProviderKind.Codex) return await CodexServer.Shared.Status();
            if (BrainKey.Read(kind) is null) return BrainStatus.NoKey;
            return BrainStatus.Ready;
        }
    }
}
