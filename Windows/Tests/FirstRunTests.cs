namespace Kitte.Tests;

public sealed class FirstRunTests
{
    [Test] public void ANewPersonStartsWithClaudeCodeAndTheSetup()
    {
        var s = AppSettings.FirstRun;
        Same(s.Provider.Kind, ProviderKind.ClaudeCode);
        Expect(!s.SetupDone);
        Same(s.Policy.Mode, ConfirmationMode.RiskyOnly);
    }

    [Test] public void SettingsFromBeforeCountAsSetUp()
    {
        Expect(JSONFileStore.Decode<AppSettings>("""{"capsuleLook":"black"}""").SetupDone);
        Expect(!JSONFileStore.Decode<AppSettings>(JSONFileStore.Encode(AppSettings.FirstRun)).SetupDone);
    }

    [Test] public void ARefusedKeyIsExplained()
    {
        foreach (var words in new[] { "Not logged in · Please run /login", "Invalid API key · Fix external API key" })
            Same(ClaudeCodeSession.Problem(words).Message, BrainKey.Refused(ProviderKind.ClaudeCode).Message);
        Same(ClaudeCodeSession.Problem("Credit balance is too low").Message, BrainKey.Empty(ProviderKind.ClaudeCode).Message);
        Expect(ClaudeCodeSession.Problem("error: unknown option '--bare'").Message.Has("claude update"));
        Same(ClaudeCodeSession.Explained("Overloaded"), "Claude Code: Overloaded");
    }

    [Test] public void ASurnameIsNotTheWakeWord()
    {
        Expect(Addressee.AfterWakeWord("דנה תביא לי מים") is null);
        Same(Addressee.AfterWakeWord("קייט תפתח את הפתקים"), "תפתח את הפתקים");
    }

    // Windows closes no program for a permission. What does ask Kitte to close
    // for a moment is an installer.
    [Test] public void ComesBackWhenSettingsClosesItForAPermission() => Expect(QuitRequest.ComesBack(QuitRequest.CloseApp));

    [Test] public void StaysClosedWhenAPersonQuitsOrTheMacShutsDown()
    {
        // Quit by the user, the PC shuts down, the user signs out.
        foreach (var reason in new uint?[] { null, 0, QuitRequest.SignOut, QuitRequest.SignOut | QuitRequest.CloseApp }) Expect(!QuitRequest.ComesBack(reason));
    }
}
