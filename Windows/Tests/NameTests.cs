namespace Kitte.Tests;

/// <summary>What Kitte says of its own name: a Hebrew answer once spelled it "קיטה".</summary>
public sealed class NameTests
{
    [Test] public void EveryPromptThatAnswersSaysTheName()
    {
        Expect(SystemPrompt.Name.Contains("קייט", StringComparison.Ordinal));
        Expect(SideQuestion.SystemPrompt("x").Contains(SystemPrompt.Name, StringComparison.Ordinal));
        Expect(SystemPrompt.Build(contextNotes: [], displays: [], activeIndex: 0).Contains(SystemPrompt.Name, StringComparison.Ordinal));
    }
}
