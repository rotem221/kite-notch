namespace Kitte.Core;

/// <summary>When the screen is ready for the next step. Pure, so it can be tested; the
/// app feeds it the time of the last change it saw.</summary>
public static class ScreenSettling
{
    /// <summary>After an action at <paramref name="start"/>: null means keep watching, true that the
    /// screen changed and is still again, false that nothing changed.</summary>
    public static bool? Settled(DateTime now, DateTime start, DateTime lastChange, double quiet, double idle, double maximum)
    {
        var changed = lastChange > start;
        if (changed && (now - lastChange).TotalSeconds >= quiet) return true;
        if (!changed && (now - start).TotalSeconds >= idle) return false;
        if ((now - start).TotalSeconds >= maximum) return changed;
        return null;
    }

    /// <summary>From when a wait counts the stillness. A short wait right after an
    /// action goes on from that action (Kitte has watched the screen since), and
    /// does not begin the half second again. A longer one is for something that
    /// loads and may not have begun, and one after a look is for what was seen:
    /// both count from now.</summary>
    public static DateTime WaitCounts(DateTime from, double maximum, DateTime? actionAt, DateTime? watchedUntil) =>
        maximum <= 1 && actionAt is { } action && watchedUntil is { } until && (from - until).TotalSeconds < 0.15 ? action : from;

    /// <summary>Copy and select all.</summary>
    private static bool ChangesNothing(KeyCombo combo, string name) => combo.Modifiers == Modifiers.Control && name is "a" or "c";

    /// <summary>Along with a talk the hands do not linger: the brain looks every few
    /// blocks, not after each step. What opens something (a click, Return, a
    /// shortcut) still gets a moment, so that the next step does not come before it.</summary>
    public static (double Quiet, double Idle) Brief(ComputerAction after)
    {
        switch (after)
        {
            case ComputerAction.Type: return (0.05, 0.08);
            case ComputerAction.Drag or ComputerAction.Scroll: return (0.06, 0.12);
            case ComputerAction.Key { Combo: var combo }:
                var name = combo.CanonicalName?.Lower() ?? "";
                var opens = combo.Modifiers != Modifiers.None && !ChangesNothing(combo, name) || name is "return" or "enter" or "space" or "tab";
                return opens ? (0.1, 0.18) : (0.05, 0.08);
            default: return (0.1, 0.18);
        }
    }

    /// <summary>Ordinary work, by what each action can do. Typing, a drag, scrolling and
    /// moving with the keys show at once or not at all; what may open or load
    /// something (a click, Return, a shortcut) keeps the whole wait for a change
    /// that has not come yet, and only a screen that did change and is still
    /// again lets the next step go sooner.</summary>
    public static (double Minimum, double Quiet, double Idle) Work(ComputerAction after)
    {
        if (!Pace.Quick) return (0.25, 0.2, Idle(after));
        switch (after)
        {
            case ComputerAction.Type: return (0.05, 0.12, 0.3);
            case ComputerAction.Scroll: return (0.1, 0.16, 0.35);
            case ComputerAction.Drag: return (0.1, 0.16, 0.4);
            case ComputerAction.Key { Combo: var combo }:
                var moves = (combo.Modifiers & ~Modifiers.Shift) == Modifiers.None
                    && combo.KeyCode is 0x08 or 0x09 or 0x1B or (>= 0x21 and <= 0x28) or 0x2E; // (0x21…0x28: Page Up and Down, End, Home, the arrows)
                return moves ? (0.05, 0.12, 0.3) : (0.1, 0.16, Idle(after));
            default: return (0.1, 0.16, 0.6);
        }
    }

    /// <summary>How long to wait for a change that may never come. Keys that mostly
    /// change nothing (copy, select all, escape, arrows) get less.</summary>
    public static double Idle(ComputerAction after)
    {
        if (after is not ComputerAction.Key { Combo: var combo }) return 0.6;
        var name = combo.CanonicalName?.Lower() ?? "";
        if (combo.Modifiers == Modifiers.None) return name is "escape" or "left" or "right" or "up" or "down" ? 0.35 : 0.6;
        return ChangesNothing(combo, name) ? 0.35 : 0.6;
    }
}
