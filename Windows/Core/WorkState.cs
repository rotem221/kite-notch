namespace Kitte.Core;

/// <summary>What Kitte is doing right now, in a word: the only thing its capsule says
/// while it works. Never what it thinks: the work itself shows that.</summary>
public abstract record WorkState
{
    /// <summary>The user shows Kitte how they do something.</summary>
    public sealed record Learning : WorkState { public static readonly Learning It = new(); }
    /// <summary>Works along with what the user says to others.</summary>
    public sealed record Following : WorkState { public static readonly Following It = new(); }
    public sealed record Paused : WorkState { public static readonly Paused It = new(); }
    public sealed record Yielding : WorkState { public static readonly Yielding It = new(); }
    public sealed record Stopping : WorkState { public static readonly Stopping It = new(); }
    public sealed record Listening : WorkState { public static readonly Listening It = new(); }
    public sealed record Correcting : WorkState { public static readonly Correcting It = new(); }
    /// <summary>The brain is out of reach, and Kitte keeps trying.</summary>
    public sealed record Trouble(BrainTrouble Value) : WorkState;
    public sealed record Working(int Step, int Of) : WorkState;

    /// <summary>The state that matters most to the user comes first.</summary>
    public static WorkState? Now(bool running, bool paused = false, bool yielding = false, bool handsHeld = false,
        bool hearing = false, bool correcting = false, bool learning = false, bool following = false, BrainTrouble? trouble = null, int step = 0, int of = 0)
    {
        if (learning) return Learning.It;
        if (!running) return hearing ? Listening.It : null;
        if (paused) return Paused.It;
        if (handsHeld) return Stopping.It;
        if (yielding) return Yielding.It;
        if (hearing && !following) return Listening.It;
        if (trouble is { } t) return new Trouble(t);
        if (following) return Following.It;
        if (correcting) return Correcting.It;
        return new Working(step, of);
    }

    /// <summary>Whether "listening" shows while words come in. From the first word when
    /// it feels said to Kitte: just turned to, called by name, working for the
    /// user, or quiet around. Not (or no longer) once it feels said to someone
    /// else. <paramref name="score"/> is how much the words read like a request.</summary>
    public static bool ShowsListening(bool toKitte, bool running, bool withOthers, bool inCall, int score, int words)
    {
        if (toKitte) return true;
        if (inCall) return false;
        if (score >= 1) return true;
        if (withOthers || words >= 3 && score < 0) return false;
        // Working: a longer sentence is judged by the brain, about a second later.
        return running || words < 5;
    }

    public string Text => this switch
    {
        Learning => Say("מסתכל ולומד · בסוף: ״סיימתי״", "Watching and learning · at the end: “done”"),
        Following => Say("מקשיב ומבצע · בסוף: ״קייט, סיימתי״", "Listening and working · at the end: “Kitte, I'm done”"),
        Paused => Say("מושהה · ▶︎ להמשך", "Paused · ▶︎ to continue"),
        Yielding => Say("נותן לך רגע…", "Giving you a moment…"),
        Stopping => Say("עוצר", "Stopping"),
        Listening => Say("מקשיב", "Listening"),
        Correcting => Say("מתקן", "Correcting"),
        Trouble { Value: BrainTrouble.Offline } => Say("אין חיבור למוח · מנסה שוב", "No connection to the brain · trying again"),
        Trouble => Say("המוח עמוס · מנסה שוב", "The brain is busy · trying again"),
        Working { Step: var step, Of: var of } => Say("עובד", "Working") + (of > 1 && step > 0 ? $" · {step}/{of}" : ""),
        _ => "",
    };
}
