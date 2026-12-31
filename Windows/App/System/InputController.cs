using System.Globalization;
using System.Runtime.InteropServices;

namespace Kitte.App;

/// <summary>Why an action was not sent. (The cases of the Mac's enum are the nested types.)</summary>
public abstract class InputError(string message) : Exception(message)
{
    /// <summary>The screen is locked, or Windows itself asks something over the whole screen.</summary>
    public sealed class NotTrusted() : InputError(Say("Windows נעול, או שואל עכשיו שאלה משלו על כל המסך. רק המשתמש יכול לענות שם.", "Windows is locked, or is asking something of its own over the whole screen. Only the user can answer there."));
    public sealed class EventFailed() : InputError(Say("יצירת אירוע קלט נכשלה.", "Could not create the input event."));
    /// <summary>It runs as administrator: Windows drops what an ordinary program sends to it.</summary>
    public sealed class AppNotAllowed(string name) : InputError(Say($"{name} פועלת בהרשאת מנהל, ו-Windows לא נותן ל-Kitte לשלוט בה. (Not sent. Only the user can work in it, or open it again without administrator rights; do not work around it. Tell them in one sentence and stop.)", $"{name} runs as administrator, and Windows does not let Kitte control it. (Not sent. Only the user can work in it, or open it again without administrator rights; do not work around it. Tell them in one sentence and stop.)"));
    /// <summary>The user took the mouse, or paused, in the middle of an action.</summary>
    public sealed class Interrupted(string done) : InputError($"Stopped in the middle: the user took over or paused. {done} Look at the screen before you go on.");
}

/// <summary>Mouse and keyboard through <c>SendInput</c> (needs no permission, but reaches only
/// programs that do not run as administrator).
///
/// Every event is tagged with <see cref="Marker"/> in <c>dwExtraInfo</c>, so the
/// activity monitor can tell the agent's input from the user's. The
/// controller tracks what it holds down and releases all of it on stop.</summary>
public sealed class InputController : IInputDriver
{
    public const nuint Marker = 0x4B49_5445; // "KITE"

    private readonly List<ushort> heldKeys = [];
    private bool leftButtonDown;
    /// <summary>The right or middle button, while it is down.</summary>
    private (MouseButton Button, CGPoint At)? otherButtonDown;
    /// <summary>Where a drag set off: one that is stopped goes back there, so what it
    /// carries is not dropped on the way or at its end.</summary>
    private CGPoint? dragStart;
    /// <summary>Everything was let go while an action was still being sent.</summary>
    private volatile bool interrupted;
    /// <summary>Where the held button last was, for smooth strokes.</summary>
    private CGPoint? strokeAt;
    public static DateTime LastPostTime => lastPost == 0 ? DateTime.MinValue : DateTime.UtcNow.AddMilliseconds(lastPost - Environment.TickCount64);

    /// <summary>One step of the wheel per scroll "click": three lines, unless the user chose
    /// otherwise in Windows. (<c>linesPerClick</c> on the Mac.)</summary>
    public int WheelPerClick { get; set; } = 120;

    /// <summary>Put the user's mouse back where they left it after a click, scroll or
    /// drag, so the agent works with its own cursor and the user's stays put.</summary>
    public bool ReturnCursor { get; set; } = true;
    /// <summary>Where the agent's pointer is (its last target), for cursor_position.</summary>
    public CGPoint? AgentPoint { get; private set; }
    /// <summary>Where the user left the mouse, and where we last left it.</summary>
    private CGPoint? userHome, lastLeftAt;

    /// <summary>Makes Kitte's own window let the mouse through until it is disposed of: held
    /// around every click, drag and scroll. Set when Kitte starts.</summary>
    public static Func<IDisposable>? LetThrough { get; set; }
    private IDisposable? through;

    /// <summary>The screen is the user's own, not a locked one or a question of Windows'.</summary>
    public bool IsTrusted => !LockState.ScreenIsLocked;

    public static CGPoint UserCursor() => Native.GetCursorPos(out var at) ? at.Cg : CGPoint.Zero;

    public CGPoint CursorLocation() => ReturnCursor ? AgentPoint ?? UserCursor() : UserCursor();

    public void ResetAgentCursor()
    {
        AgentPoint = null;
        userHome = null;
        lastLeftAt = null;
    }

    /// <summary>The app this input lands in must be one that hears Kitte.</summary>
    private static void CheckApp(InputOperation op)
    {
        if (op is InputOperation.Move or InputOperation.LeftUp) return;
        CGPoint? point = op switch
        {
            InputOperation.Click c => c.At,
            InputOperation.LeftDown d => d.At,
            InputOperation.Scroll s => s.At,
            InputOperation.Drag d => d.From,
            _ => null,
        };
        var app = point is { } p ? WindowLookup.Owner(p) : FrontApp.Current;
        if (app is null || !Native.IsAboveKitte(app.ProcessIdentifier)) return;
        VoiceLog.Write("the app runs as administrator: nothing was sent");
        throw new InputError.AppNotAllowed(app.LocalizedName ?? app.AppId ?? Say("התוכנה", "The program"));
    }

    public async Task Perform(InputOperation op)
    {
        if (!IsTrusted) throw new InputError.NotTrusted();
        CheckApp(op);
        interrupted = false;
        // If the real cursor is still where we left it, the user has not moved
        // it: keep the old home. Otherwise this is where the user is now.
        var real = UserCursor();
        if (lastLeftAt is not { } last || real.DistanceTo(last) >= 2) userHome = real;
        var restore = false;
        switch (op)
        {
            case InputOperation.Move(var p): AgentPoint = p; break;
            case InputOperation.LeftDown(var p): AgentPoint = p; break;
            case InputOperation.LeftUp(var p): AgentPoint = p; restore = true; break;
            case InputOperation.Click c: AgentPoint = c.At; restore = true; break;
            case InputOperation.Scroll s: AgentPoint = s.At; restore = true; break;
            case InputOperation.Drag d: AgentPoint = d.To; restore = true; break;
        }
        // The capsule goes to the display of the work, and out of the way.
        if (op is not InputOperation.Move && AgentPoint is { } place && restore | op is InputOperation.LeftDown) Surroundings.NextClick = place;
        // Waits as short as those here need Windows' finer clock.
        _ = timeBeginPeriod(1);
        try
        {
            if (op is InputOperation.Click or InputOperation.Drag or InputOperation.Scroll or InputOperation.LeftDown) through ??= LetThrough?.Invoke();
            await PerformUnchecked(op);
            if (restore && ReturnCursor && !leftButtonDown && userHome is { } home)
            {
                await Pause(0.04);
                if (!leftButtonDown) Native.SetCursorPos((int)Math.Floor(home.X), (int)Math.Floor(home.Y));
            }
        }
        finally
        {
            _ = timeEndPeriod(1);
            if (!leftButtonDown) LetThroughNoMore();
            Surroundings.NextClick = null;
        }
        lastLeftAt = UserCursor();
    }

    private void LetThroughNoMore()
    {
        through?.Dispose();
        through = null;
    }

    private async Task PerformUnchecked(InputOperation op)
    {
        if (op is not (InputOperation.Move or InputOperation.LeftUp)) await WaitForUsersKeys();
        switch (op)
        {
            case InputOperation.Move(var p):
                if (leftButtonDown && strokeAt is { } from)
                {
                    // Smooth in-between points, so apps that sample the pointer
                    // (painting apps) draw a full line and not just its corners.
                    var steps = Math.Clamp((int)(from.DistanceTo(p) / 10), 1, 40);
                    for (var i = 1; i <= steps; i++)
                    {
                        MoveTo(Between(from, p, (double)i / steps));
                        await Pause(0.004);
                        CheckInterrupted("The line was not finished.");
                    }
                    strokeAt = p;
                }
                else MoveTo(p);
                break;

            case InputOperation.Click(var button, var count, var p, var mods):
                await WaitOutDoubleClick(button, p);
                MoveTo(p);
                await Pause(0.03);
                var mine = HoldDown(mods);
                try
                {
                    for (var i = 1; i <= Math.Max(1, count); i++)
                    {
                        Press(button, down: true, p);
                        if (button == MouseButton.Left) leftButtonDown = true; else otherButtonDown = (button, p);
                        await Pause(0.02);
                        CheckInterrupted("The click may have gone through.");
                        Press(button, down: false, p);
                        if (button == MouseButton.Left) leftButtonDown = false; else otherButtonDown = null;
                        // Windows counts the clicks by the time between them.
                        if (i < count) await Pause(Math.Min(0.05, Native.GetDoubleClickTime() / 4000.0));
                    }
                }
                finally { LetUp(mine); }
                lastClick = (button, p, DateTime.UtcNow);
                break;

            case InputOperation.Drag(var a, var b, var mods):
                await WaitOutDoubleClick(MouseButton.Left, a);
                MoveTo(a);
                await Pause(0.05);
                var held = HoldDown(mods);
                try
                {
                    Press(MouseButton.Left, down: true, a);
                    leftButtonDown = true;
                    dragStart = a;
                    var steps = Quick ? 12 : 20;
                    for (var i = 1; i <= steps; i++)
                    {
                        MoveTo(Between(a, b, (double)i / steps));
                        await Pause(0.012);
                        CheckInterrupted("The drag was taken back.");
                    }
                    await Pause(0.05);
                    CheckInterrupted("The drag was taken back.");
                    Press(MouseButton.Left, down: false, b);
                    leftButtonDown = false;
                }
                finally
                {
                    if (leftButtonDown) LetGoOfLeftButton();
                    dragStart = null;
                    LetUp(held);
                }
                break;

            case InputOperation.LeftDown(var p):
                await WaitOutDoubleClick(MouseButton.Left, p);
                // Get there first with the button up, so nothing is drawn or
                // dragged on the way from the last point.
                MoveTo(p);
                await Pause(0.02);
                CheckInterrupted("Nothing was pressed.");
                Press(MouseButton.Left, down: true, p);
                leftButtonDown = true;
                strokeAt = p;
                // (Windows goes from press to press: where the button is let go has no part in it.)
                lastClick = (MouseButton.Left, p, DateTime.UtcNow);
                break;

            case InputOperation.LeftUp(var p):
                if (leftButtonDown) MoveTo(p);
                Press(MouseButton.Left, down: false, p);
                leftButtonDown = false;
                strokeAt = null;
                break;

            case InputOperation.Scroll(var direction, var amount, var p, var mods):
                MoveTo(p);
                await Pause(0.03);
                var keys = HoldDown(mods);
                try
                {
                    // Up and right are the positive ways here.
                    var by = direction is ScrollDirection.Up or ScrollDirection.Right ? WheelPerClick : -WheelPerClick;
                    var wheel = direction is ScrollDirection.Up or ScrollDirection.Down ? Native.Wheel : Native.HorizontalWheel;
                    for (var i = 0; i < Math.Max(1, amount); i++)
                    {
                        // It goes to the window under the pointer: there, whatever the user's hand does.
                        Post(Moved(p), Mouse(wheel, unchecked((uint)by)));
                        await Pause(0.03);
                        CheckInterrupted($"{(i + 1).Plain()} of {amount.Plain()} steps were scrolled.");
                    }
                }
                finally { LetUp(keys); }
                break;

            case InputOperation.TypeText(var text):
                await Type(text);
                break;

            case InputOperation.Paste(var text):
                await Paste(text);
                break;

            case InputOperation.Key(var asked, var repeat):
                try
                {
                    var combo = await InItsLetter(asked);
                    for (var i = 0; i < Math.Max(1, repeat); i++)
                    {
                        // Its own Ctrl+V is for what the user has on the clipboard, not for
                        // the text Kitte has just pasted.
                        if (borrowed is not null && (combo.Modifiers.Contains(Modifiers.Control) && combo.KeyCode == 0x56 || combo.Modifiers.Contains(Modifiers.Shift) && combo.KeyCode == 0x2D || combo.Modifiers.Contains(Modifiers.Win) && combo.KeyCode == 0x56))
                        {
                            await Pause(0.4);
                            ReturnClipboard();
                        }
                        await Press(combo);
                        await Pause(0.03);
                        if (i + 1 < repeat) CheckInterrupted($"The key was pressed {(i + 1).Plain()} of {repeat.Plain()} times.");
                    }
                }
                finally { ReturnLayoutSoon(); }
                break;

            case InputOperation.HoldKey(var meant, var duration):
                try
                {
                    var hold = await InItsLetter(meant);
                    foreach (var code in hold.Modifiers.KeyCodes()) Key(code, down: true);
                    if (hold.KeyCode is { } key) Key(key, down: true);
                    var until = DateTime.UtcNow.AddSeconds(duration);
                    while (DateTime.UtcNow < until)
                    {
                        await Pause(Math.Min(0.05, Math.Max(0.001, (until - DateTime.UtcNow).TotalSeconds)));
                        CheckInterrupted("The key was let go early.");
                    }
                }
                finally { LetGo(); ReturnLayoutSoon(); }
                break;
        }
    }

    private static CGPoint Between(CGPoint a, CGPoint b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    /// <summary>Releases everything this controller pressed (used on stop and pause). From any thread.</summary>
    public void ReleaseAll()
    {
        interrupted = true;
        LetGo();
    }

    private void CheckInterrupted(string done)
    {
        if (interrupted) throw new InputError.Interrupted(done);
    }

    private void LetGoOfLeftButton()
    {
        leftButtonDown = false;
        try
        {
            if (dragStart is { } back) { MoveTo(back); Press(MouseButton.Left, down: false, back); }
            else Press(MouseButton.Left, down: false, strokeAt ?? AgentPoint ?? UserCursor());
        }
        // Windows takes nothing now (a locked screen, a question of its own): let go the next time.
        catch (InputError) { leftButtonDown = true; return; }
        strokeAt = null;
    }

    private void LetGo()
    {
        if (leftButtonDown) LetGoOfLeftButton();
        if (otherButtonDown is { } held)
        {
            otherButtonDown = null;
            try { Press(held.Button, down: false, held.At); } catch (InputError) { otherButtonDown = held; }
        }
        ushort[] keys;
        lock (heldKeys) keys = [.. heldKeys];
        foreach (var code in keys.Reverse()) try { Key(code, down: false); } catch (InputError) { }
        // (A window of Kitte's is touched on the main thread only.)
        if (through is not null) MainActor.Post(() => { if (!leftButtonDown) LetThroughNoMore(); });
    }

    // MARK: Keyboard

    /// <summary>Whether one of these is down now, whoever pressed it.</summary>
    internal static bool UserHolds(Modifiers any) => HeldNow().Any(k => any.HasFlag(k.Is));

    private static readonly (int Key, Modifiers Is)[] Sides =
    [
        (0xA0, Modifiers.Shift), (0xA1, Modifiers.Shift), (0xA2, Modifiers.Control), (0xA3, Modifiers.Control), (0xA4, Modifiers.Alt), (0xA5, Modifiers.Alt), (0x5B, Modifiers.Win), (0x5C, Modifiers.Win),
    ];

    private static IEnumerable<(int Key, Modifiers Is)> HeldNow() => Sides.Where(s => Native.GetAsyncKeyState(s.Key) < 0);

    /// <summary>The user may still hold the shortcut that called Kitte: with it, what Kitte types
    /// would be other shortcuts. (On the Mac an event carries its own modifiers;
    /// here the keyboard is one for all.)</summary>
    private async Task WaitForUsersKeys()
    {
        lock (heldKeys) if (heldKeys.Count > 0) return;
        for (var i = 0; i < 30 && HeldNow().Any(); i++) await Pause(0.02);
        var still = HeldNow().Select(s => (ushort)s.Key).ToList();
        if (still.Count == 0) return;
        // An unused key first: Alt or Win that goes up alone opens a menu.
        List<Native.Input> up = [KeyEvent(NoKey, down: true), KeyEvent(NoKey, down: false)];
        up.AddRange(still.Select(k => KeyEvent(k, down: false)));
        Post([.. up]);
        CheckInterrupted("Nothing was sent.");
    }

    /// <summary>A virtual key that no program and no keyboard uses.</summary>
    private const ushort NoKey = 0xE8;

    /// <summary>Real keys for a click or a scroll with Ctrl, Shift…</summary>
    private List<ushort> HoldDown(Modifiers mods)
    {
        var keys = mods.KeyCodes().ToList();
        foreach (var code in keys) Key(code, down: true);
        return keys;
    }

    private void LetUp(List<ushort> keys)
    {
        if (keys.Count == 0) return;
        if (keys.Contains(0x12) || keys.Contains(0x5B)) Post(KeyEvent(NoKey, down: true), KeyEvent(NoKey, down: false));
        foreach (var code in Enumerable.Reverse(keys))
        {
            bool held;
            lock (heldKeys) held = heldKeys.Contains(code);
            if (held) Key(code, down: false);
        }
    }

    private async Task Press(KeyCombo combo)
    {
        var mods = combo.Modifiers.KeyCodes();
        foreach (var code in mods) Key(code, down: true);
        if (combo.KeyCode is { } key)
        {
            Key(key, down: true);
            await Pause(0.015);
            Key(key, down: false);
        }
        else await Pause(0.015);
        foreach (var code in mods.Reverse()) Key(code, down: false);
    }

    // MARK: A letter key is its letter (Core/LetterKeys.cs)

    /// <summary>The window that Kitte put in another language, and the user's own there.</summary>
    private (nint Window, uint Thread, nint Was, nint Now, bool Took)? lent;
    private Job? layoutBack;
    private const uint WmInputLangChangeRequest = 0x50;

    /// <summary>Makes sure that a plain letter, digit or sign comes out as itself in the
    /// window that has the keyboard. Shortcuts and named keys go as they are.</summary>
    private async Task<KeyCombo> InItsLetter(KeyCombo combo)
    {
        if (combo.Character is null) return combo;
        layoutBack?.Cancel();
        var window = WindowLookup.WithKeyboard();
        if (window == 0) return combo;
        var thread = Native.GetWindowThreadProcessId(window, out _);
        if (lent is { } other && other.Thread != thread) ReturnLayout();
        var now = Native.GetKeyboardLayout(thread);
        switch (LetterKeys.For(combo, now, Native.KeyboardLayouts(), Native.Writes, Where))
        {
            case LetterKeys.Way.OnKey(var code, var shift):
                return new KeyCombo(shift ? Modifiers.Shift : Modifiers.None, code, combo.KeyName);
            case LetterKeys.Way.InLayout(var layout):
                if (!Native.PostMessageW(window, WmInputLangChangeRequest, 0, layout)) break;
                // The window does it by itself, when it comes to the message.
                var took = false;
                for (var i = 0; i < 20 && !(took = Native.GetKeyboardLayout(thread) == layout); i++) await Pause(0.01);
                lent = (window, thread, lent?.Was ?? now, layout, took);
                if (!took) VoiceLog.Write("the window did not take the language of a letter key in time");
                CheckInterrupted("Nothing was sent.");
                break;
        }
        return combo;
    }

    private static (ushort, bool)? Where(nint layout, char sign) =>
        Native.VkKeyScanExW(sign, layout) is var found && found != -1 && (found >> 8 & 0xFE) == 0 ? ((ushort)(found & 0xFF), (found >> 8 & 1) != 0) : null;

    /// <summary>Not at once: a message comes to a window before the keys that were sent
    /// earlier, and more letters often follow.</summary>
    private void ReturnLayoutSoon()
    {
        if (lent is null) return;
        layoutBack?.Cancel();
        layoutBack = Job.After(0.5, ReturnLayout);
    }

    /// <summary>The user's own language again. Also when Kitte quits.</summary>
    public void ReturnLayout()
    {
        layoutBack?.Cancel();
        if (lent is not { } mine) return;
        lent = null;
        // (Changed since then by the user: theirs stays.)
        if (mine.Took && Native.GetKeyboardLayout(mine.Thread) != mine.Now) return;
        Native.PostMessageW(mine.Window, WmInputLangChangeRequest, 0, mine.Was);
        // One language for all windows went along to the one in front.
        var front = WindowLookup.WithKeyboard();
        if (front == 0 || front == mine.Window || Native.LanguagePerWindow) return;
        var thread = Native.GetWindowThreadProcessId(front, out _);
        if (thread != mine.Thread && Native.GetKeyboardLayout(thread) == mine.Now) Native.PostMessageW(front, WmInputLangChangeRequest, 0, mine.Was);
    }

    /// <summary>One Ctrl+C, for reading what is selected.</summary>
    internal static void PressCopy() => Post(KeyEvent(0x11, down: true), KeyEvent(0x43, down: true), KeyEvent(0x43, down: false), KeyEvent(0x11, down: false));

    /// <summary>What the user had on the clipboard, while Kitte borrows it (null inside: it
    /// could not be kept).</summary>
    private (UserClipboard.Kept? Was, uint Change)? borrowed;
    private Job? giveBack;

    /// <summary>One Ctrl+V, and the user's clipboard is put back right after.</summary>
    private async Task Paste(string text)
    {
        if (!await BorrowClipboard(text)) { await Type(text); return; }
        try { await Press(new KeyCombo(Modifiers.Control, 0x56, "v")); }
        // Slow apps (web pages) read it a moment after the key.
        finally { giveBack = Job.After(1.5, ReturnClipboard); }
    }

    /// <summary>False: the clipboard is not to be had (another program holds it, or what is on
    /// it cannot be kept), and the text is one that can be typed instead.</summary>
    public async Task<bool> BorrowClipboard(string text)
    {
        giveBack?.Cancel();
        // Typed, a line break is the Enter key, which sends a message in a chat.
        var mustPaste = text.AsSpan().IndexOfAny('\n', '\r') >= 0;
        UserClipboard.Kept? was;
        if (borrowed is { } before && before.Change == UserClipboard.ChangeCount) was = before.Was;
        else if ((was = await UserClipboard.Keep(patient: mustPaste)) is null && !mustPaste) return false;
        if (!await UserClipboard.Lend(text))
        {
            if (borrowed is not null) giveBack = Job.After(1.5, ReturnClipboard);
            return mustPaste ? throw new InputError.EventFailed() : false;
        }
        borrowed = (was, UserClipboard.ChangeCount);
        return true;
    }

    /// <summary>Also when Kitte quits in the middle.</summary>
    public void ReturnClipboard()
    {
        giveBack?.Cancel();
        if (borrowed is not { } mine) return;
        borrowed = null;
        if (mine.Was is not { } was || UserClipboard.ChangeCount != mine.Change) return; // the user copied something meanwhile
        UserClipboard.GiveBackNow(was);
    }

    private void Key(ushort code, bool down)
    {
        if (down) lock (heldKeys) { heldKeys.Remove(code); heldKeys.Add(code); }
        Post(KeyEvent(code, down));
        // (Only once it is up: one that Windows did not take is let go the next time.)
        if (!down) lock (heldKeys) heldKeys.Remove(code);
    }

    /// <summary>Along with a talk: as quick as the apps can take it.</summary>
    public bool Quick { get; set; }

    /// <summary>A pace the eye can follow (as if written), but never more than about
    /// 1.2 s for the whole text (along with a talk half a second).</summary>
    public static double CharDelay(int count, bool quick = false) => Math.Max(0.008, Math.Min(quick ? 0.018 : 0.03, (quick ? 0.5 : 1.2) / Math.Max(count, 1)));

    /// <summary>Types literal text as Unicode, independent of the active keyboard
    /// layout (Hebrew and English both work). Newlines and tabs are real keys.</summary>
    private async Task Type(string text)
    {
        // One character per event: a program may read only one at a time. Very
        // long text goes in chunks of 20 to stay fast.
        var characters = new List<string>();
        for (var all = StringInfo.GetTextElementEnumerator(text); all.MoveNext();) characters.Add(all.GetTextElement());
        var total = characters.Count;
        var atOnce = total <= 200 ? 1 : 20;
        var delay = atOnce == 1 ? CharDelay(total, Quick) : 0.012;
        var sent = 0;
        // Windows wakes a waiting program late: by the clock the whole text still takes its time.
        var due = Environment.TickCount64 / 1000.0;
        async Task Next(double seconds)
        {
            var now = Environment.TickCount64 / 1000.0;
            due = Math.Max(due + seconds, now - 0.05);
            if (due > now) await Pause(due - now);
            CheckInterrupted($"{sent.Plain()} of {total.Plain()} characters were typed.");
        }
        for (var i = 0; i < total;)
        {
            if (characters[i] is "\n" or "\r\n" or "\r" or "\t")
            {
                await Press(characters[i] == "\t" ? new KeyCombo(Modifiers.None, 0x09, "tab") : new KeyCombo(Modifiers.None, 0x0D, "return"));
                i += 1;
                sent += 1;
                due = Environment.TickCount64 / 1000.0;
                CheckInterrupted($"{sent.Plain()} of {total.Plain()} characters were typed.");
                continue;
            }
            var events = new List<Native.Input>();
            var end = i;
            for (; end < total && end - i < atOnce && characters[end] is not ("\n" or "\r\n" or "\r" or "\t"); end++)
                // Outside the first plane a character is two units: each is a press of its own, one right after the other.
                foreach (var unit in characters[end]) { events.Add(UnicodeEvent(unit, down: true)); events.Add(UnicodeEvent(unit, down: false)); }
            Post([.. events]);
            sent += end - i;
            i = end;
            await Next(delay);
        }
    }

    // MARK: Mouse

    private (MouseButton Button, CGPoint At, DateTime When)? lastClick;

    /// <summary>Two separate clicks at one place are not a double click. (On the Mac each
    /// event says which click it is; Windows goes by time and place.)</summary>
    private async Task WaitOutDoubleClick(MouseButton button, CGPoint at)
    {
        if (lastClick is not { } last || last.Button != button) return;
        if (Math.Abs(at.X - last.At.X) > Native.GetSystemMetrics(36) || Math.Abs(at.Y - last.At.Y) > Native.GetSystemMetrics(37)) return;
        var rest = Native.GetDoubleClickTime() / 1000.0 + 0.02 - (DateTime.UtcNow - last.When).TotalSeconds;
        if (rest > 0) await Pause(rest);
    }

    private static void MoveTo(CGPoint p)
    {
        Post(Moved(p));
        // Exactly there, also when a program changed the way (a remote desktop, a mouse driver).
        int x = (int)Math.Floor(p.X), y = (int)Math.Floor(p.Y);
        if (Native.GetCursorPos(out var at) && (at.X != x || at.Y != y)) Native.SetCursorPos(x, y);
    }

    /// <summary>The button, together with the place: the user's own hand cannot come between them.</summary>
    private static void Press(MouseButton button, bool down, CGPoint at)
    {
        // For a left-handed mouse Windows swaps the two after they are sent.
        if (Native.GetSystemMetrics(23) != 0) button = button switch { MouseButton.Left => MouseButton.Right, MouseButton.Right => MouseButton.Left, _ => button };
        Post(Moved(at), Mouse(button switch
        {
            MouseButton.Left => down ? Native.LeftDown : Native.LeftUp,
            MouseButton.Right => down ? Native.RightDown : Native.RightUp,
            _ => down ? Native.MiddleDown : Native.MiddleUp,
        }));
    }

    // MARK: Events

    private static Native.Input Mouse(uint flags, uint data = 0, int x = 0, int y = 0) =>
        new() { Type = Native.InputMouse, Data = new() { Mouse = new() { X = x, Y = y, Data = data, Flags = flags, Extra = Marker } } };

    /// <summary>To a pixel, on any display: 0…65535 over all of them together.</summary>
    private static Native.Input Moved(CGPoint p)
    {
        long left = Native.GetSystemMetrics(76), top = Native.GetSystemMetrics(77), width = Math.Max(1, Native.GetSystemMetrics(78)), height = Math.Max(1, Native.GetSystemMetrics(79));
        // Windows rounds down on the way back, so this one rounds up.
        static int On(long pixel, long length) => (int)((Math.Clamp(pixel, 0, length - 1) * 65536 + length - 1) / length);
        return Mouse(Native.MouseMove | Native.Absolute | Native.VirtualDesk, x: On((long)Math.Floor(p.X) - left, width), y: On((long)Math.Floor(p.Y) - top, height));
    }

    /// <summary>Keys of the block of arrows, the right-hand ones and those of media carry a mark of their own.</summary>
    private static bool IsExtended(ushort key) => key is (>= 0x21 and <= 0x28) or 0x2C or 0x2D or 0x2E or (>= 0x5B and <= 0x5D) or 0x6F or 0x90 or 0xA3 or 0xA5 or (>= 0xA6 and <= 0xB7);

    private static Native.Input KeyEvent(ushort key, bool down)
    {
        // The scan code of the keyboard in use, for programs that read that (games, remote desktops).
        var layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _));
        var scan = key == 0x2C ? 0x37 : (ushort)(Native.MapVirtualKeyExW(key, 0, layout) & 0xFF);
        return new()
        {
            Type = Native.InputKeyboard,
            Data = new() { Key = new() { Key = key, Scan = (ushort)scan, Flags = (IsExtended(key) ? Native.KeyExtended : 0) | (down ? 0 : Native.KeyUp), Extra = Marker } },
        };
    }

    private static Native.Input UnicodeEvent(char unit, bool down) =>
        new() { Type = Native.InputKeyboard, Data = new() { Key = new() { Scan = unit, Flags = Native.KeyUnicode | (down ? 0 : Native.KeyUp), Extra = Marker } } };

    /// <summary>One call: nothing of the user's comes between these events.</summary>
    internal static unsafe void Post(params ReadOnlySpan<Native.Input> events)
    {
        fixed (Native.Input* first = events)
            if (Native.SendInput((uint)events.Length, first, sizeof(Native.Input)) != events.Length) throw new InputError.EventFailed();
        lastPost = Environment.TickCount64;
    }

    private static long lastPost;

    /// <summary>(Not cancelled by anything: whoever stops Kitte calls <see cref="ReleaseAll"/>.)</summary>
    private static Task Pause(double seconds) => Task.Delay(TimeSpan.FromSeconds(seconds));

    [DllImport("winmm.dll", ExactSpelling = true)] private static extern uint timeBeginPeriod(uint milliseconds);
    [DllImport("winmm.dll", ExactSpelling = true)] private static extern uint timeEndPeriod(uint milliseconds);
}

/// <summary>Shows actions without performing them ("simulation" in Settings): notes them
/// instead of posting events. Keeps a virtual cursor so cursor_position agrees
/// with the moves the model made.</summary>
public sealed class DryRunInput : IInputDriver
{
    private readonly List<InputOperation> log = [];
    public IReadOnlyList<InputOperation> Log => log;
    private CGPoint? virtualCursor;

    public Task Perform(InputOperation op)
    {
        log.Add(op);
        virtualCursor = op switch
        {
            InputOperation.Move(var p) => p,
            InputOperation.LeftDown(var p) => p,
            InputOperation.LeftUp(var p) => p,
            InputOperation.Click c => c.At,
            InputOperation.Scroll s => s.At,
            InputOperation.Drag d => d.To,
            _ => virtualCursor,
        };
        return Task.CompletedTask;
    }

    public CGPoint CursorLocation() => virtualCursor ?? InputController.UserCursor();
    public void ReleaseAll() { }
    public void Reset() { virtualCursor = null; log.Clear(); }
}
