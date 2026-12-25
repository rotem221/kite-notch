namespace Kitte.Core.Support;

/// <summary>What to do about an error that nothing caught, so that one thing that fails
/// does not close Kitte, and one that fails without end does not leave it broken.</summary>
public sealed class Mishaps
{
    /// <summary>From what .NET wrote when it ended the program: what kind of end it was and the calls it
    /// was in. Never the message of an error, which may quote something. Null: nothing there.</summary>
    public static string? LastWords(string text)
    {
        var lines = text.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l is "Stack overflow." or "Fatal error." || l.Starts("at ") || l.Starts("Repeated ") || l.Starts("Repeat "))
            .Take(60).Select(l => l.Length > 300 ? l[..300] : l).ToList();
        return lines.Count == 0 ? null : lines.Joined("\n");
    }

    public enum Verdict
    {
        /// <summary>Kitte goes on, and the log says what happened.</summary>
        GoOn,
        /// <summary>The same as a moment ago: it is in the log already.</summary>
        Quiet,
        /// <summary>It does not end by itself: Kitte closes and opens again.</summary>
        StartAgain,
    }

    /// <summary>So many of one kind within ten seconds come from something that is tried with every picture.</summary>
    private const int Endless = 40;
    private const double Lately = 10, Told = 60;
    private readonly Dictionary<string, (Queue<double> Times, double ToldAt)> kinds = [];

    /// <param name="kind">The type of the error and the place it came from.</param>
    /// <param name="now">Seconds, from any start.</param>
    public Verdict Took(string kind, bool drawingIsGone, double now)
    {
        if (drawingIsGone) return Verdict.StartAgain;
        if (kinds.Count > 200) kinds.Clear();
        var (times, toldAt) = kinds.TryGetValue(kind, out var known) ? known : (new Queue<double>(), double.NegativeInfinity);
        times.Enqueue(now);
        while (times.Count > 0 && now - times.Peek() > Lately) times.Dequeue();
        var isNew = now - toldAt > Told;
        kinds[kind] = (times, isNew ? now : toldAt);
        return times.Count >= Endless ? Verdict.StartAgain : isNew ? Verdict.GoOn : Verdict.Quiet;
    }

    /// <summary>WPF draws on a thread of its own. When that one is lost (the graphics driver
    /// started again, its memory ran out) every window of the program stays as it was,
    /// and WPF says so with every picture until the program ends.</summary>
    public static bool IsDrawingGone(Exception e)
    {
        const int renderThreadFailure = unchecked((int)0x88980406);
        for (var x = e; x is not null; x = x.InnerException)
            if (x.HResult == renderThreadFailure || x.StackTrace is { } place && place.Contains("NotifyPartitionIsZombie", StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>The type, and the first place in the program where it happened.</summary>
    public static string KindOf(Exception e)
    {
        var lines = (e.StackTrace ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return e.GetType().Name + " " + (lines.FirstOrDefault(l => l.Contains("Kitte.", StringComparison.Ordinal)) ?? lines.FirstOrDefault() ?? "");
    }

    /// <summary>Whether to open again after a mishap: three times in ten minutes, and then
    /// Kitte stays closed instead of coming and going.</summary>
    public static bool MayOpenAgain(IEnumerable<double> openedAt, double now) => openedAt.Count(t => t <= now && now - t < 600) < 3;
}

/// <summary>A window between two displays of different scale can belong to one of them at one
/// size and to the other at the next, and would change for ever. Three tries in a second,
/// one at a time; then it stays as it is until something moves it.</summary>
public sealed class FewTries(int most = 3, double within = 1)
{
    private readonly Queue<double> tries = new();
    private bool waiting;

    /// <summary>True: put it in its place, and say <see cref="Done"/>.</summary>
    public bool Begin(double now)
    {
        while (tries.Count > 0 && now - tries.Peek() > within) tries.Dequeue();
        if (waiting || tries.Count >= most) return false;
        tries.Enqueue(now);
        return waiting = true;
    }

    public void Done() => waiting = false;
}
