namespace Kitte.Tests;

/// <summary>The next step comes as soon as the screen is ready, and not before.</summary>
public sealed class ScreenSettlingTests
{
    private readonly DateTime t = DateTime.UnixEpoch.AddSeconds(1000);
    private DateTime At(double s) => t.AddSeconds(s);
    private bool? Settled(double now, double change, double idle = 0.6) => ScreenSettling.Settled(At(now), t, At(change), quiet: 0.2, idle: idle, maximum: 2);

    [Test] public void AfterAnAction()
    {
        Expect(Settled(0.3, change: 0.2) is null);       // still moving
        Expect(Settled(0.41, change: 0.2) == true);      // still again
        Expect(Settled(0.4, change: -5) is null);        // may still come
        Expect(Settled(0.6, change: -5) == false);       // nothing came
        Expect(Settled(0.36, change: -5, idle: 0.35) == false);
        Expect(Settled(2.0, change: 1.95) == true);      // never still: go on
        // No change was ever seen.
        Expect(ScreenSettling.Settled(At(0.7), t, DateTime.MinValue, 0.2, 0.6, 2) == false);
    }

    [Test] public void AShortWaitRightAfterAnActionGoesOnFromIt() =>
        Same(ScreenSettling.WaitCounts(At(0.65), maximum: 1, actionAt: t, watchedUntil: At(0.6)), t);

    [Test] public void OtherWaitsCountFromNow()
    {
        Same(ScreenSettling.WaitCounts(At(0.65), maximum: 3, actionAt: t, watchedUntil: At(0.6)), At(0.65)); // loading
        Same(ScreenSettling.WaitCounts(At(4), maximum: 1, actionAt: t, watchedUntil: At(0.6)), At(4));       // the brain looked meanwhile
        Same(ScreenSettling.WaitCounts(At(4), maximum: 1, actionAt: null, watchedUntil: null), At(4));
    }

    private static ComputerAction Key(string k) => new ComputerAction.Key(KeyMapping.Parse(k), k, 1);

    [Test] public void OnlyKeysThatChangeNothingAreShort()
    {
        foreach (var k in new[] { "Escape", "ctrl+a", "cmd+c", "Left" }) Same(ScreenSettling.Idle(Key(k)), 0.35, k);
        foreach (var k in new[] { "Return", "ctrl+v", "ctrl+d", "ctrl+shift+a", "ctrl+t", "Tab", "win+a" }) Same(ScreenSettling.Idle(Key(k)), 0.6, k);
    }

    /// <summary>Along with a talk: what opens something gets a moment, the rest almost none.</summary>
    [Test] public void BriefAlongWithATalk()
    {
        foreach (var k in new[] { "Return", "Tab", "space", "ctrl+n" }) Same(ScreenSettling.Brief(Key(k)), (0.1, 0.18), k);
        foreach (var k in new[] { "Left", "ctrl+c", "x" }) Same(ScreenSettling.Brief(Key(k)), (0.05, 0.08), k);
        Same(ScreenSettling.Brief(new ComputerAction.Type("x")), (0.05, 0.08));
    }
}
