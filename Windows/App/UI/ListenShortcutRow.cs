using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Kitte.App;

/// <summary>The shortcut of listening, in Settings: a click on it, then the new keys.</summary>
public sealed class ListenShortcutRow : Decorator
{
    private readonly AppModel model;
    private readonly Live row;
    private string? refusal;
    private Window? window;

    private bool Choosing => window is not null;

    public ListenShortcutRow(AppModel model)
    {
        this.model = model;
        ToolTip = Say("מפעיל ומכבה את ההאזנה מכל אפליקציה", "Turns listening on and off from any app");
        Child = row = new Live(Draw);
        Unloaded += (_, _) => Finish();
    }

    /// <summary>"  Ctrl+Alt+L" after the words of a tooltip or a line, kept left to right
    /// inside a Hebrew one. (A function of its own, <c>keys</c>, on the Mac.)</summary>
    public static string Keys(ShortcutAction action) => "  \u2066" + (AppDelegate.Shared?.Model.Settings ?? new AppSettings()).Shortcut(action).Title + "\u2069";

    private WpfElement Draw()
    {
        var title = model.Settings.ListenShortcut.Title;
        var name = Say("קיצור להאזנה", "Listening shortcut");
        var press = Forms.Button(Choosing ? Say("לוחצים על המקשים…", "Press the keys…") : "\u2066" + title + "\u2069", () => { if (Choosing) Finish(); else Choose(); });
        press.Named(name, hint: false);
        System.Windows.Automation.AutomationProperties.SetItemStatus(press, title);
        return Forms.Row(Forms.Words(name, refusal, Look.Now.Warn), press);
    }

    private void Choose()
    {
        if (Window.GetWindow(this) is not { } mine) return;
        window = mine;
        model.ChoosingShortcut = true;
        window.PreviewKeyDown += Pressed;
        window.Deactivated += Left;
        row.Redraw();
    }

    private void Left(object? sender, EventArgs e) => Finish();

    private void Pressed(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Only the modifiers so far: the key is still to come.
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None or Key.DeadCharProcessed) return;
        if (key == Key.Escape) { Finish(); return; }
        var shortcut = ShortcutKeys.From(e);
        switch (shortcut.Problem(HotKeyCenter.TakenByPC()))
        {
            case KeyShortcutProblem.Unsafe: Refuse(Say("צריך שניים מתוך Ctrl,\u200F Alt ו-Win ועוד מקש", "Use two of Ctrl, Alt and Win and another key")); break;
            case KeyShortcutProblem.Taken: Refuse(Say("הקיצור הזה תפוס", "This shortcut is taken")); break;
            default:
                Finish();
                model.Settings = model.Settings with { ListenShortcut = shortcut };
                break;
        }
    }

    private void Refuse(string why)
    {
        refusal = why;
        row.Redraw();
        Forms.Announce(this, why);
    }

    private void Finish()
    {
        if (window is null) return;
        window.PreviewKeyDown -= Pressed;
        window.Deactivated -= Left;
        window = null;
        refusal = null;
        model.ChoosingShortcut = false;
        row.Redraw();
    }
}
