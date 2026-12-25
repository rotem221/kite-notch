using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Kite.App;

/// <summary>The pages of Settings (<c>SettingsView.Page</c> on the Mac).</summary>
public enum SettingsPage { General, Memory, Advanced, About }

/// <summary>One short page: what people really change. What Kite remembers and the
/// rare choices are one step behind it.</summary>
public sealed class SettingsView : KitePage
{
    public static readonly Size Size = new(500, 600);

    private readonly AppModel model;
    private SettingsPage page;

    public SettingsView(AppModel model, SettingsPage page = SettingsPage.General) : base(model)
    {
        this.model = model;
        this.page = page;
        Width = Size.Width;
        Height = Size.Height;
        // (Shorter on a small screen, or one where everything is much enlarged: its pages scroll.)
        MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 56);
        // The usual ways back: Alt with the arrow, and the button on the side of a mouse.
        PreviewKeyDown += (_, e) =>
        {
            if (this.page == SettingsPage.General) return;
            if (e.Key == Key.BrowserBack || e.Key == Key.System && e.SystemKey is Key.Left or Key.Right && e.SystemKey == BackArrow && Keyboard.Modifiers == ModifierKeys.Alt) { e.Handled = true; Page = SettingsPage.General; }
        };
        MouseDown += (_, e) => { if (e.ChangedButton == System.Windows.Input.MouseButton.XButton1 && this.page != SettingsPage.General) { e.Handled = true; Page = SettingsPage.General; } };
    }

    private static Key BackArrow => Languages.Current == AppLanguage.Hebrew ? Key.Right : Key.Left;

    public SettingsPage Page
    {
        get => page;
        set
        {
            if (page == value) return;
            page = value;
            // (Not drawn over the old one: that would keep its place in the page.)
            Child = null;
            Redraw();
            Dispatcher.BeginInvoke(() => MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
        }
    }

    protected override WpfElement Draw()
    {
        var whole = new DockPanel();
        if (page != SettingsPage.General)
        {
            // (The arrow points to where the page came from.)
            var arrow = Theme.Icon(Languages.Current == AppLanguage.Hebrew ? "chevron.right" : "chevron.left", 12, Look.Now.Text);
            var back = new RowPress(arrow, Say("חזרה", "Back"), () => Page = SettingsPage.General, small: true) { Width = 32, Height = 32, Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left };
            var title = Forms.Text(Title, 15, weight: FontWeights.SemiBold).Centered();
            title.VerticalAlignment = VerticalAlignment.Center;
            System.Windows.Automation.AutomationProperties.SetHeadingLevel(title, System.Windows.Automation.AutomationHeadingLevel.Level1);
            var bar = new Grid { Margin = new Thickness(18, 10, 18, 2) };
            bar.Children.Add(title);
            bar.Children.Add(back);
            DockPanel.SetDock(bar, Dock.Top);
            whole.Children.Add(bar);
        }
        whole.Children.Add(page switch
        {
            SettingsPage.General => new GeneralSettings(model, next => Page = next),
            SettingsPage.Memory => new MemorySettings(model),
            SettingsPage.Advanced => new AdvancedSettings(model),
            _ => new AboutView(),
        });
        return whole;
    }

    private string Title => page switch
    {
        SettingsPage.Memory => Say("מה Kite זוכר", "What Kite Remembers"),
        SettingsPage.Advanced => Say("מתקדם", "Advanced"),
        SettingsPage.About => Say("אודות", "About"),
        _ => "",
    };

    /// <summary>The rows of a page, one group under the other.</summary>
    internal static WpfElement Groups(params WpfElement?[] groups)
    {
        var inside = Ui.Column(0, groups);
        inside.Margin = new Thickness(20, 16, 20, 4);
        return Forms.Scroll(inside);
    }
}

/// <summary>A group of rows about the settings. A change made in it is not drawn again
/// (its switch is still moving, its field is written in); one from elsewhere, by
/// voice for example, is.</summary>
internal abstract class SettingsPart : Decorator
{
    protected AppModel Model { get; }
    private readonly List<IDisposable> following = [];
    private bool mine;

    protected SettingsPart(AppModel model, params string[] also)
    {
        Model = model;
        Loaded += (_, _) =>
        {
            if (following.Count > 0) return;
            following.Add(model.Follow(() => { if (mine) mine = false; else Redraw(); }, nameof(AppModel.Settings)));
            if (also.Length > 0) following.Add(model.Follow(Redraw, also));
            Shown();
        };
        Unloaded += (_, _) =>
        {
            foreach (var f in following) f.Dispose();
            following.Clear();
            Gone();
        };
    }

    protected abstract WpfElement Rows();
    protected virtual void Shown() { }
    protected virtual void Gone() { }

    protected void Redraw() => Forms.Replace(this, Rows());

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null) Redraw();
        return base.MeasureOverride(constraint);
    }

    /// <param name="redraw">Other rows depend on it.</param>
    protected void Change(Func<AppSettings, AppSettings> change, bool redraw = false)
    {
        var now = change(Model.Settings);
        if (now == Model.Settings) return;
        mine = !redraw;
        Model.Settings = now;
    }
    protected void ChangePolicy(Func<SafetyPolicy, SafetyPolicy> change, bool redraw = false) => Change(s => s with { Policy = change(s.Policy) }, redraw);
    protected void ChangeBrain(Func<ProviderConfig, ProviderConfig> change, bool redraw = false) => Change(s => s with { Provider = change(s.Provider) }, redraw);
}

// MARK: - General

internal sealed class GeneralSettings : Decorator
{
    private readonly AppModel model;

    public GeneralSettings(AppModel model, Action<SettingsPage> open)
    {
        this.model = model;
        Child = SettingsView.Groups(
            new Live(Missing, (model, [nameof(AppModel.MissingPermissions)])),
            new GeneralRows(model),
            Forms.Section(null, null,
                Forms.RowButton(Say("מה Kite זוכר", "What Kite Remembers"), () => open(SettingsPage.Memory)),
                Forms.RowButton(Say("איך זה עובד", "How It Works"), model.OpenGuideFromMenu),
                Forms.RowButton(Say("מתקדם", "Advanced"), () => open(SettingsPage.Advanced)),
                Forms.RowButton(Say("אודות", "About"), () => open(SettingsPage.About))),
            // Without a place where versions are published there is nothing to look for:
            // the version itself is on the About page.
            Updater.Repo.Length == 0 ? null : Forms.Section(null, null, new UpdateRow(model)));
    }

    private WpfElement? Missing()
    {
        var names = model.MissingPermissions.Joined(", ");
        if (names.Length == 0) return null;
        return Forms.Section(null, null, Forms.Row(Forms.Words(Say($"חסר אישור: {names}", $"Missing permission: {names}"), null),
            Forms.Button(Say("השלמה", "Finish"), () => AppDelegate.Shared?.ShowWelcome(WelcomeStep.Permissions))));
    }

}

internal sealed class GeneralRows(AppModel model) : SettingsPart(model, nameof(AppModel.IsRunning))
{
    protected override WpfElement Rows()
    {
        var model = Model;
        var s = model.Settings;
        Choice<ConfirmationMode>? mode = null;
        mode = new Choice<ConfirmationMode>(Say("אישור לפני פעולה", "Ask before acting"),
        [
            (ConfirmationMode.EveryAction, Say("תמיד", "Always")),
            (ConfirmationMode.RiskyOnly, Say("רק ברגישות", "Only for sensitive ones")),
            (ConfirmationMode.Autonomous, Say("רק במסוכנות", "Only for dangerous ones")),
            (ConfirmationMode.Open, Say("אף פעם (מצב פתוח)", "Never (open mode)")),
        ], s.Policy.Mode, now =>
        {
            // The open mode is turned on only after its warning.
            if (now == ConfirmationMode.Open && !AskOpen()) { mode!.Choose(model.Settings.Policy.Mode); return; }
            if (model.IsRunning) { mode!.Choose(model.Settings.Policy.Mode); return; }
            ChangePolicy(p => p with { Mode = now }, redraw: true);
        }, line: true)
        {
            // Kite itself must not be able to turn approvals off while it works.
            IsEnabled = !model.IsRunning,
        };
        var speech = new List<(string, string)> { ("he-IL", "עברית"), ("en-US", "English") };
        if (s.VoiceLocale == "en-GB") speech.Add(("en-GB", "English (UK)"));
        return Forms.Section(null, null,
            Forms.Row(Say("אישור לפני פעולה", "Ask before acting"), s.Policy.Mode == ConfirmationMode.Open ? Say("לא שואל לפני שום פעולה", "Does not ask before any action") : null, mode),
            Forms.Row(Say("שפה", "Language"), null, new Choice<AppLanguage>(Say("שפה", "Language"), Enum.GetValues<AppLanguage>().Select(l => (l, l.Title())), s.Language, l => Change(s => s with { Language = l }, redraw: true))),
            Forms.Row(Say("שפת הדיבור", "Speech language"), null, new Choice<string>(Say("שפת הדיבור", "Speech language"), speech, s.VoiceLocale, l => Change(s => s with { VoiceLocale = l }, redraw: true))),
            Forms.Row(Say("מקום על המסך", "Place on the screen"), Say("אפשר גם לגרור את Kite למקום אחר", "You can also drag Kite to another place"), PlaceChoice(s.CapsuleSpot)),
            new SpeechFilesRow(model),
            new LoginItemToggle(),
            Forms.SwitchRow(Say("הקשבה רציפה", "Keep listening"), null, s.AlwaysListen, on => Change(s => s with { AlwaysListen = on })),
            new ListenShortcutRow(model),
            Forms.SwitchRow(Say("צלילים", "Sounds"), null, s.SoundsEnabled, on => Change(s => s with { SoundsEnabled = on })));
    }

    private Choice<CGPoint> PlaceChoice(CGPoint now)
    {
        var all = Seat.Named.ToList();
        if (!all.Any(p => p.Spot == now)) all.Add((now, Say("המקום שגררת אליו", "Where you dragged it")));
        return new Choice<CGPoint>(Say("מקום על המסך", "Place on the screen"), all, now, spot =>
        {
            Change(s => s with { CapsuleSpot = spot }, redraw: true);
            // It shows itself there for a moment.
            if (!Model.IsRunning) Model.FlashLine(Say("אני כאן", "I’m here"), 2.5);
        });
    }

    private bool AskOpen() => Forms.Ask(Window.GetWindow(this), Say("להפעיל מצב פתוח?", "Turn on open mode?"),
        Say("כל מה שתבקש יבוצע בלי לשאול: גם שליחה, מחיקה, תשלום ופקודות. Kite יכול לטעות, ולא הכול אפשר לבטל.", "Everything you ask for is done without asking: sending, deleting, paying and commands too. Kite can make mistakes, and not everything can be undone."),
        Say("הפעלה", "Turn On"), danger: true);
}

/// <summary>The files Kite hears with: fetched once for each language, and taken away
/// here. (macOS brings its own.)</summary>
internal sealed class SpeechFilesRow : Decorator
{
    private readonly AppModel model;
    private readonly SpeechModels files;
    private string? problem;

    public SpeechFilesRow(AppModel model)
    {
        this.model = model;
        files = SpeechModels.For(model.Settings.VoiceLocale) ?? SpeechModels.Current;
        files.Refresh();
        Child = new Live(Draw, (files, [nameof(SpeechModels.State)]));
    }

    private WpfElement Draw()
    {
        var name = Say("קובצי הדיבור", "Speech files");
        FormButton Get(string title) => Forms.Button(title, files.Download);
        return files.State switch
        {
            SpeechState.Ready => Forms.Row(Forms.Words(name, problem ?? Say($"במחשב, {files.SizeText}. הקול לא יוצא ממנו", $"On this PC, {files.SizeText}. Sound never leaves it"), problem is null ? null : Look.Now.Bad), Forms.Button(Say("הסרה", "Remove"), Remove)),
            SpeechState.Downloading d => Forms.Row(name, Say($"מוריד: {(int)(d.Part * 100)}%", $"Downloading: {(int)(d.Part * 100)}%"),
                Forms.Progress(d.Part, Say("הורדה", "Download"), 70), Forms.Button(Say("ביטול", "Cancel"), files.Cancel)),
            SpeechState.Checking => Forms.Row(name, Say("בודק אותם", "Checking them"), Forms.Progress(null, Say("בדיקה", "Checking"))),
            SpeechState.Failed f => Forms.Row(Forms.Words(name, f.Reason, Look.Now.Bad), Get(Say("לנסות שוב", "Try Again"))),
            _ => Forms.Row(name, Say($"בלעדיהם Kite לא שומע, ואפשר לכתוב לו. הורדה אחת, {files.SizeText}", $"Without them Kite cannot hear, and you can write to it. One download, {files.SizeText}"), Get(Say("הורדה", "Download"))),
        };
    }

    private void Remove()
    {
        if (!Forms.Ask(Window.GetWindow(this), Say("להסיר את קובצי הדיבור?", "Remove the speech files?"),
            Say("Kite יפסיק לשמוע בשפה הזאת. אפשר לכתוב לו, ולהוריד אותם שוב בכל רגע.", "Kite will stop hearing in this language. You can write to it, and download them again at any time."), Say("הסרה", "Remove"))) return;
        // Muted first, or "keep listening" would try again at once without the files.
        var session = model.IsListeningSession;
        model.StopAmbient(muted: true);
        if (session) model.HoldListening();
        MainActor.Start(async () =>
        {
            problem = await files.Remove();
            (Child as Live)?.Redraw();
        });
    }
}

/// <summary>The version, and one button that fits the moment.</summary>
internal sealed class UpdateRow : Decorator
{
    private readonly AppModel model;
    private readonly Updater updater = Updater.Shared;

    public UpdateRow(AppModel model)
    {
        this.model = model;
        Child = new Live(Draw, (updater, [nameof(Updater.Phase)]));
    }

    private WpfElement Draw()
    {
        var words = Forms.Words(Title, Detail);
        return updater.Phase switch
        {
            UpdatePhase.Checking or UpdatePhase.Installing => Forms.Row(words, Forms.Progress(null, Title)),
            UpdatePhase.Downloading d => Forms.Row(words, Forms.Progress(d.Part, Title)),
            UpdatePhase.Available a => Forms.Row(words, Forms.Button(Say("עדכון", "Update"), () => MainActor.Start(() => updater.Install(a.Release, busy: () => model.IsRunning, reopen: WelcomeView.Reopen)), main: true)),
            _ => Forms.Row(words, Forms.Button(Say("בדיקת עדכון", "Check for Updates"), () => MainActor.Start(() => updater.Check()))),
        };
    }

    private string Title => updater.Phase switch
    {
        UpdatePhase.Available a => Say($"יש גרסה חדשה: {a.Release.Version}", $"New version: {a.Release.Version}"),
        UpdatePhase.Downloading => Say("מוריד את העדכון", "Downloading the update"),
        UpdatePhase.Installing => Say("מתקין", "Installing"),
        _ => Say($"גרסה {updater.Version}", $"Version {updater.Version}"),
    };

    private string? Detail => updater.Phase switch
    {
        UpdatePhase.Current => Say("זו הגרסה האחרונה.", "This is the latest version."),
        UpdatePhase.Available => Updater.IsRelease ? Say("Kite ייסגר לרגע וייפתח מחדש.", "Kite closes for a moment and reopens.") : Say("העותק הזה נבנה מהקוד. ייפתח דף הגרסה.", "This copy was built from the code. The version's page will open."),
        UpdatePhase.Failed f => f.Reason,
        _ => null,
    };
}

// MARK: - Advanced

internal sealed class AdvancedSettings : Decorator
{
    public AdvancedSettings(AppModel model) => Child = SettingsView.Groups(new ModelSection(model), new SafetySections(model), new PermissionSection(model));
}

internal sealed class ModelSection(AppModel model) : SettingsPart(model)
{
    private BrainStatus? status;
    private IReadOnlyList<(string Id, string Name)> codexModels = [];
    private Job? looking;

    private ProviderKind Kind => Model.Settings.Provider.Kind;
    private bool OffersPlan => Kind == ProviderKind.Codex;
    private bool OnPlan => OffersPlan && ChatGPTPlan.Shared.IsWanted;

    protected override void Shown() => Check();
    protected override void Gone() => looking?.Cancel();

    protected override WpfElement Rows()
    {
        var p = Model.Settings.Provider;
        var models = Models;
        if (!models.Any(m => m.Id == p.Model)) models.Add((p.Model, p.Model));
        return Forms.Section(Say("מוח", "Brain"), Footer,
            Forms.Row(Say("מוח", "Brain"), null, new Choice<ProviderKind>(Say("מוח", "Brain"), Enum.GetValues<ProviderKind>().Select(k => (k, Brand.Name(k))), Kind, k =>
            {
                status = null;
                ChangeBrain(_ => ProviderConfig.Defaults(k), redraw: true);
                Check();
            })),
            status == BrainStatus.Missing ? Forms.Row(Say("עוד לא מותקן במחשב", "Not installed on this PC yet"), null, Forms.Button(Say("התקנה", "Install"), Connect, main: true)) : null,
            // (One for each brain, and kept while it is written in.)
            OffersPlan ? plan is { } p0 ? Again(p0) : plan = new PlanRow(Model, () => { codexModels = []; status = null; Redraw(); Check(); }) : null,
            // (On a plan no key is used, so none is asked for.)
            OnPlan ? null :
            key is { } k && k.Kind == Kind ? Again(k) : key = new KeyRow(Model, Kind, Check),
            Forms.Row(Say("מודל", "Model"), null, new Choice<string>(Say("מודל", "Model"), models, p.Model, m => ChangeBrain(b => b with { Model = m }))),
            Forms.SwitchRow(Say("מודל לפי הבקשה", "Model by request"), Say("פעולה קצרה: מודל מהיר. משימה גדולה: המודל שלמעלה, עם יותר חשיבה", "A short action: a fast model. A big task: the model above, with more thinking"), Model.Settings.SmartModel, on => Change(s => s with { SmartModel = on })),
            Forms.Row(Say("עומק חשיבה", "Thinking"), null, new Choice<string>(Say("עומק חשיבה", "Thinking"),
                [("low", Say("נמוך", "Low")), ("medium", Say("בינוני", "Medium")), ("high", Say("גבוה", "High")), ("xhigh", Say("גבוה מאוד", "Very High")), ("max", Say("מקסימלי", "Maximum"))],
                p.Effort, e => ChangeBrain(b => b with { Effort = e }))));
    }

    private void Connect()
    {
        BrainInstaller.Open(Kind);
        Check();
    }

    private KeyRow? key;
    private PlanRow? plan;
    /// <summary>Out of the group it was in, to be put into the new one.</summary>
    private static T Again<T>(T k) where T : FrameworkElement { (k.Parent as Panel)?.Children.Remove(k); return k; }

    /// <summary>Is the program there? Also after its installer was opened, until it is.</summary>
    private void Check()
    {
        looking?.Cancel();
        var kind = Kind;
        looking = Job.Start(async cancel =>
        {
            while (!cancel.IsCancellationRequested)
            {
                var now = await BrainStatus.Check(kind);
                var known = kind == ProviderKind.Codex && now == BrainStatus.Ready && codexModels.Count == 0 ? await CodexServer.Shared.Models() : null;
                if (cancel.IsCancellationRequested || kind != Kind) return;
                if (now != status || known is not null)
                {
                    status = now;
                    if (known is not null) codexModels = [.. known.Select(m => (m.Id, m.Name))];
                    Redraw();
                }
                if (now != BrainStatus.Missing || !await MainActor.Sleep(3, cancel)) return;
            }
        });
    }

    private List<(string Id, string Name)> Models => Kind == ProviderKind.Codex
        ? [("", Say("ברירת המחדל של Codex", "Codex default")), .. codexModels]
        : [("claude-opus-5-6", "Opus 5.6"), ("claude-sonnet-5-6", "Sonnet 5.6"), ("claude-fable-5-2", "Fable 5.2")];

    private string Footer => Kind == ProviderKind.Codex
        ? (OnPlan ? Say("דרך Codex שבמחשב, עם מנוי ChatGPT שלך. Kite עצמו חינם. ", "Through Codex on this PC, with your ChatGPT plan. Kite itself is free. ")
            : Say("דרך Codex שבמחשב, עם מנוי ChatGPT או מפתח API שלך. במפתח התשלום לפי שימוש, ישירות ל-OpenAI. ", "Through Codex on this PC, with your ChatGPT plan or your API key. With a key you pay OpenAI directly for what you use. "))
            + Say("הכלים של Codex עצמו כבויים, ו-Kite פועל באותם גבולות. שינויים חלים מהמשימה הבאה.", "Codex’s own tools are off, and Kite keeps the same limits. Changes apply from the next task.")
        : Say("דרך Claude Code שבמחשב, עם מפתח ה-API שלך. התשלום לפי שימוש, ישירות ל-Anthropic. שינויים חלים מהמשימה הבאה.", "Through Claude Code on this PC, with your API key. You pay Anthropic directly for what you use. Changes apply from the next task.");
}

/// <summary>The key of the chosen brain: there is one (its end is shown), or a place
/// to paste it.</summary>
internal sealed class KeyRow : Decorator
{
    private readonly AppModel model;
    private readonly Action changed;
    private readonly Live inside;
    private string? hint;
    private bool replacing;
    private string pasted = "";
    private string? problem;
    private bool checking;

    public ProviderKind Kind { get; }

    public KeyRow(AppModel model, ProviderKind kind, Action changed)
    {
        this.model = model;
        this.changed = changed;
        Kind = kind;
        hint = BrainKey.Read(kind) is { } key ? BrainKey.Hint(key) : null;
        Child = inside = new Live(Draw, (model, [nameof(AppModel.IsRunning)]));
    }

    private WpfElement Draw()
    {
        FrameworkElement row;
        if (hint is not null && !replacing)
        {
            row = Forms.Row(Say("מפתח API", "API key"), null, Forms.Text(hint, brush: Look.Now.Second).LeftToRight(),
                Forms.Button(Say("החלפה", "Replace"), () => { replacing = true; inside.Redraw(); }),
                Forms.Button(Say("הסרה", "Remove"), () => { BrainKey.Save(null, Kind); Done(); }));
        }
        else
        {
            var keep = Forms.Button(Say("שמירת המפתח", "Save Key"), Keep, main: true);
            keep.IsEnabled = pasted.Length > 0;
            var buttons = Ui.Row(8, keep,
                hint is null ? null : Forms.Button(Say("ביטול", "Cancel"), () => { replacing = false; pasted = ""; problem = null; inside.Redraw(); }),
                checking ? Forms.Progress(null, Say("בודק את המפתח", "Checking the key")) : null);
            buttons.HorizontalAlignment = HorizontalAlignment.Center;
            row = Ui.Column(10, new KeyField(Kind, pasted, now => { pasted = now; keep.IsEnabled = now.Length > 0; }, problem, Keep), buttons);
            row.Margin = new Thickness(14, 13, 14, 13);
        }
        // (A task that is running keeps the key it began with.)
        row.IsEnabled = !model.IsRunning && !checking;
        return row;
    }

    private void Keep()
    {
        if (pasted.Length == 0 || checking) return;
        checking = true;
        inside.Redraw();
        _ = MainActor.Start(async () =>
        {
            problem = await BrainKey.Take(pasted, Kind);
            checking = false;
            if (problem is null) Done(); else inside.Redraw();
        });
    }

    private void Done()
    {
        hint = BrainKey.Read(Kind) is { } key ? BrainKey.Hint(key) : null;
        replacing = false;
        pasted = "";
        problem = null;
        inside.Redraw();
        model.BrainKeyChanged();
        changed();
    }
}

internal sealed class SafetySections(AppModel model) : SettingsPart(model)
{
    protected override WpfElement Rows()
    {
        var s = Model.Settings;
        return Ui.Column(0,
            Forms.Section(Say("פעולות", "Actions"), null,
                Forms.SwitchRow(Say("שמירה, סגירת חלון וביטול בלי אישור", "Save, close a window and undo without asking"), null, s.Policy.EverydayWithoutAsking, on => ChangePolicy(p => p with { EverydayWithoutAsking = on })),
                Forms.SwitchRow(Say("מצב הדמיה", "Simulation"), Say("רק מראה מה היה קורה, בלי לבצע", "Only shows what would happen"), s.DryRun, on => Change(x => x with { DryRun = on }))),
            Forms.Section(Say("אפליקציות רגישות", "Sensitive apps"), Say("Kite שואל פעם אחת לפני שהוא עובד בהן, ושוב לפני שליחה, מחיקה או תשלום.", "Kite asks once before it works in them, and again before sending, deleting or paying."),
                new AppList(s.Policy.SensitiveApps, ids => ChangePolicy(p => p with { SensitiveApps = ids }, redraw: true))),
            Forms.Section(Say("אפליקציות חסומות", "Blocked apps"), Say("Kite לא פועל בהן בכלל.", "Kite does not act in them at all."),
                new AppList(s.Policy.BlockedApps, ids => ChangePolicy(p => p with { BlockedApps = ids }, redraw: true))));
    }
}

/// <summary>Apps shown by name and icon; added from the running apps or from the
/// programs on the disk (no file names to type).</summary>
internal sealed class AppList : Decorator
{
    private readonly ValueList<string> ids;
    private readonly Action<ValueList<string>> set;

    public AppList(ValueList<string> ids, Action<ValueList<string>> set)
    {
        this.ids = ids;
        this.set = set;
        Draw();
        // Looking for programs reads the registry and the disk: not on the main thread.
        if (!ids.All(InstalledApp.IsKnown)) _ = MainActor.Start(async () =>
        {
            await Task.Run(() => { foreach (var id in ids) InstalledApp.Find(id); });
            Draw();
        });
    }

    private void Draw()
    {
        var rows = new StackPanel();
        // Apps that are not on this PC stay in the list (they still apply) but are not shown.
        foreach (var id in ids)
        {
            if (InstalledApp.Known(id) is not { } app) continue;
            var picture = new Image { Source = app.Icon, Width = 18, Height = 18 };
            var row = Forms.Row(Ui.Row(9, picture, Forms.Text(app.Name, lines: 1)), Forms.IconButton("minus", Say("הסר", "Remove") + " " + app.Name, () => set(ids.Where(i => i != id).ToValueList())));
            rows.Children.Add(row);
            var line = Ui.Divider(Look.Now.Line);
            line.Margin = new Thickness(14, 0, 14, 0);
            rows.Children.Add(line);
        }
        FormButton? add = null;
        add = Forms.Button(Say("הוסף אפליקציה", "Add App"), () => Menu(add!));
        add.Margin = new Thickness(14, 9, 14, 9);
        rows.Children.Add(add);
        Forms.Replace(this, rows);
    }

    private void Menu(FormButton from)
    {
        var menu = new ContextMenu { PlacementTarget = from, Placement = PlacementMode.Bottom };
        foreach (var app in FrontApp.RunningApps().Where(a => !a.IsKite && a.AppId is { } id && id.Ends(".exe") && !ids.Contains(id)).DistinctBy(a => a.AppId).OrderBy(a => a.LocalizedName, StringComparer.CurrentCulture))
        {
            var (id, name) = (app.AppId!, app.LocalizedName ?? app.AppId!);
            var one = new MenuItem { Header = name.With("_", "__") };
            one.Click += (_, _) => Add([id]);
            menu.Items.Add(one);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var other = new MenuItem { Header = Say("בחר תוכנה מהמחשב…", "Choose a Program…") };
        other.Click += (_, _) => Pick();
        menu.Items.Add(other);
        menu.IsOpen = true;
    }

    private void Add(IEnumerable<string> more) => set(ids.Adding(more.Where(i => !ids.Contains(i)).Distinct().ToList()));

    private void Pick()
    {
        var dialog = new OpenFileDialog
        {
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Multiselect = true, CheckFileExists = true,
            Title = Say("בחירת תוכנה", "Choose a Program"), Filter = Say("תוכנות", "Programs") + "|*.exe",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        foreach (var file in dialog.FileNames) InstalledApp.Learn(file);
        Add(dialog.FileNames.Select(f => System.IO.Path.GetFileName(f).Lower()));
    }
}

/// <summary>A program by its file name, as the lists of apps keep it: its name for people
/// and its icon, when it is on this PC. (macOS answers this by itself.)</summary>
internal sealed unsafe partial class InstalledApp
{
    public string Name { get; private init; } = "";
    public ImageSource? Icon { get; private init; }

    private static readonly Dictionary<string, InstalledApp?> known = new(StringComparer.Ordinal);
    private static readonly Lock gate = new();

    public static bool IsKnown(string id) { lock (gate) return known.ContainsKey(id); }
    public static InstalledApp? Known(string id) { lock (gate) return known.GetValueOrDefault(id); }

    /// <summary>Looks once, off the main thread.</summary>
    public static void Find(string id)
    {
        if (IsKnown(id)) return;
        var found = Place(id) is { } path ? Read(id, path) : null;
        lock (gate) known[id] = found;
    }

    /// <summary>Chosen by the person: where it is, is known.</summary>
    public static void Learn(string path)
    {
        var id = System.IO.Path.GetFileName(path).Lower();
        var read = Read(id, path);
        lock (gate) known[id] = read;
    }

    private static string? Place(string id)
    {
        try
        {
            foreach (var app in FrontApp.RunningApps()) if (app.AppId == id && app.Path is { } running) return running;
            // Where installers write a program down; the user's own first.
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + id);
                if (key?.GetValue(null) is string written && written.Trim('"') is { Length: > 0 } path && System.IO.File.Exists(path)) return path;
            }
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string[] folders =
            [
                Environment.SystemDirectory, windows, System.IO.Path.Combine(windows, "ImmersiveControlPanel"), System.IO.Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0"),
                // Store apps leave a door to them here.
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps"),
            ];
            foreach (var folder in folders) if (System.IO.Path.Combine(folder, id) is var path && System.IO.File.Exists(path)) return path;
            if (id == "windowsterminal.exe" && System.IO.Path.Combine(folders[^1], "wt.exe") is var terminal && System.IO.File.Exists(terminal)) return terminal;
            return Deeper(id);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    /// <summary>One and two folders deep where programs are installed: password managers
    /// and mail programs write no App Path. Looked through once.</summary>
    private static string? Deeper(string id) => installed.Value.GetValueOrDefault(id);

    private static readonly Lazy<Dictionary<string, string>> installed = new(() =>
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        (string Root, int Deep)[] roots =
        [
            (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), 2), (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), 2),
            // (The whole of the user's app data: only its first folders.)
            (System.IO.Path.Combine(local, "Programs"), 2), (local, 1),
        ];
        foreach (var (root, deep) in roots.Distinct())
        {
            if (root.Length == 0 || !System.IO.Directory.Exists(root)) continue;
            var how = new System.IO.EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = deep };
            try { foreach (var file in System.IO.Directory.EnumerateFiles(root, "*.exe", how)) all.TryAdd(System.IO.Path.GetFileName(file).Lower(), file); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { }
        }
        return all;
    });

    private static InstalledApp Read(string id, string path)
    {
        string? name = null;
        try { name = FileVersionInfo.GetVersionInfo(path).FileDescription; }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { }
        return new() { Name = string.IsNullOrWhiteSpace(name) ? System.IO.Path.GetFileNameWithoutExtension(id) : name.Trim(), Icon = Picture(path) };
    }

    private static ImageSource? Picture(string path)
    {
        if (SHGetFileInfo(path, 0, out var info, (uint)sizeof(FileInfo), 0x100) == 0 || info.Icon == 0) return null;
        try
        {
            var picture = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            picture.Freeze();
            return picture;
        }
        catch (Exception e) when (e is COMException or ArgumentException) { return null; }
        finally { DestroyIcon(info.Icon); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfo { public nint Icon; public int Index; public uint Attributes; public fixed ushort Name[260]; public fixed ushort Kind[80]; }
    [LibraryImport("shell32.dll", EntryPoint = "SHGetFileInfoW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint SHGetFileInfo(string path, uint attributes, out FileInfo info, uint size, uint what);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyIcon(nint icon);
}

// MARK: - Memory

internal sealed class NotesSection(AppModel model) : SettingsPart(model)
{
    private string draft = "";

    private void Change(Func<ValueList<ContextNote>, IEnumerable<ContextNote>> change, bool typed = false) =>
        Change(s => s with { ContextNotes = change(s.ContextNotes).ToValueList() }, redraw: !typed);

    protected override WpfElement Rows()
    {
        var name = Say("מה לזכור", "What to remember");
        var rows = new List<WpfElement>();
        foreach (var note in Model.Settings.ContextNotes)
        {
            var id = note.Id;
            var field = new FieldBox(note.Text, name, "", text => Change(all => all.Select(n => n.Id == id ? n with { Text = text } : n), typed: true));
            var on = new Switch(Say("פעיל", "On") + ": " + note.Text, note.Enabled, now => Change(all => all.Select(n => n.Id == id ? n with { Enabled = now } : n), typed: true)) { Margin = new Thickness(0, 0, 10, 0) };
            var row = new DockPanel();
            DockPanel.SetDock(on, Dock.Left);
            row.Children.Add(on);
            row.Children.Add(field);
            rows.Add(Forms.Row(row, Forms.IconButton("trash", Say("מחק", "Delete") + ": " + note.Text, () => Change(all => all.Where(n => n.Id != id)))));
        }
        FormButton? add = null;
        add = Forms.Button(Say("הוסף", "Add"), Add);
        add.IsEnabled = draft.Trim().Length > 0;
        rows.Add(Forms.Row(new FieldBox(draft, name, Say("למשל: הדפדפן המועדף שלי הוא Firefox", "For example: my preferred browser is Firefox"), text => { draft = text; add.IsEnabled = text.Trim().Length > 0; }, Add), add));
        return Forms.Section(Say("דברים שתמיד לזכור", "Always remember"), Say("בכל משימה Kite קורא אותם. לא לשמור כאן סיסמאות.", "Kite reads these in every task. Do not keep passwords here."), [.. rows]);
    }

    private void Add()
    {
        var t = draft.Trim();
        if (t.Length == 0) return;
        draft = "";
        Change(all => all.Append(new ContextNote(t)));
    }
}

/// <summary>What Kite learned: about the user, from its mistakes, the paths it
/// repeats, the recent conversation, and when it is being spoken to.
/// Everything stays on this PC; any of it can be deleted here.</summary>
internal sealed class MemorySettings : Decorator
{
    private readonly AppModel model;

    public MemorySettings(AppModel model)
    {
        this.model = model;
        Child = SettingsView.Groups(new NotesSection(model), new Live(Rows, (model, [nameof(AppModel.Memory), nameof(AppModel.ShortTerm), nameof(AppModel.AddressLearning)])));
    }

    private List<MemoryItem> Known => [.. model.Memory.Items.Where(i => i.Kind != MemoryItemKind.Lesson)];
    /// <summary>What the user showed is always listed; of the rest, the newest.</summary>
    private List<Routine> Routines
    {
        get
        {
            var all = model.Memory.Routines;
            return [.. all.Where(r => r.IsTaught).Reverse(), .. all.Where(r => !r.IsTaught).TakeLast(8).Reverse()];
        }
    }
    private List<MemoryItem> Lessons => [.. model.Memory.Items.Where(i => i.Kind == MemoryItemKind.Lesson)];

    private WpfElement Rows()
    {
        var (about, lessons, routines) = (Known, Lessons, Routines);
        var older = model.Memory.Routines.Count - routines.Count;
        var requests = model.ShortTerm.Entries.Count;
        var examples = model.AddressLearning.Examples;
        var clear = Forms.Button(Say("נקה", "Clear"), model.ClearShortTerm);
        clear.IsEnabled = requests > 0;
        var reset = Forms.Button(Say("אפס", "Reset"), model.ResetAddressLearning);
        reset.IsEnabled = examples > 0;
        return Ui.Column(0,
            Forms.Section(Say("מה Kite יודע עליך", "What Kite knows about you"), null, about.Count == 0
                ? [Forms.Note(Say("עוד לא. Kite ילמד תוך כדי עבודה, או תגיד לו \"תזכור ש…\".", "Nothing yet. Kite learns as it works, or tell it “remember that…”."))]
                : [.. about.Select(i => Row(i.Text, i.Kind == MemoryItemKind.Preference ? Say("העדפה", "Preference") : Say("עובדה", "Fact"), () => Delete(i)))]),
            Forms.Section(Say("לקחים מטעויות", "Lessons from mistakes"), null, lessons.Count == 0
                ? [Forms.Note(Say("אין עדיין. כשתתקן אותו, הוא ירשום כאן מה ללמוד.", "Nothing yet. When you correct Kite, it writes here what to learn."))]
                : [.. lessons.Select(i => Row(i.Text, null, () => Delete(i)))]),
            Forms.Section(Say("דרכים שעבדו", "Ways that worked"), Say("בקשה דומה בפעם הבאה הולכת בדרך שכבר עבדה, ומהר יותר.", "A similar request next time takes the way that worked, faster."), model.Memory.Routines.Count == 0
                ? [Forms.Note(Say("כשתבקש משהו שוב, Kite ילך בדרך שכבר עבדה.", "When you ask for something again, Kite takes the way that worked."))]
                : [.. routines.Select(r => Row(r.Request, Told(r), () => { model.Memory.Routines.RemoveAll(x => x.Id == r.Id); model.SaveMemory(); })),
                   older > 0 ? Forms.Note(Say($"ועוד {older} ישנות יותר", $"and {older} older ones")) : null]),
            Forms.Section(null, Say("הכול נשמר רק במחשב הזה. סיסמאות, קודים ומספרי כרטיס לא נשמרים לעולם.", "Everything stays on this PC. Passwords, codes and card numbers are never kept."),
                Forms.Row(Say("שיחה אחרונה (30 דק׳)", "Recent conversation (30 min)"), Say($"{requests} בקשות", $"{requests} requests"), clear),
                Forms.Row(Say("זיהוי מתי מדברים אליו", "Knowing when you talk to it"), examples == 0 ? Say("עוד לא למד", "Nothing learned yet") : Say($"למד מ־{examples} תשובות", $"Learned from {examples} answers"), reset)));
    }

    private static string Told(Routine r)
    {
        if (r.IsTaught) return Say($"הראית לי · {r.Steps.Count} צעדים", $"You showed me · {r.Steps.Count} steps");
        var seconds = (int)Math.Round(r.Seconds, MidpointRounding.AwayFromZero);
        return Say($"{(r.Runs == 1 ? "פעם אחת" : $"{r.Runs} פעמים")} · {seconds} שנ׳", $"{(r.Runs == 1 ? "once" : $"{r.Runs} times")} · {seconds} sec");
    }

    private static FrameworkElement Row(string text, string? detail, Action delete) => Forms.Row(Forms.Words(text, detail, lines: 2), Forms.IconButton("trash", Say("מחק", "Delete") + ": " + text, delete));

    private void Delete(MemoryItem item)
    {
        model.Memory.Items.RemoveAll(i => i.Id == item.Id);
        model.SaveMemory();
    }
}

// MARK: - Permissions

internal sealed class PermissionSection : Decorator
{
    private readonly AppModel model;
    private Job? watching;

    public PermissionSection(AppModel model)
    {
        this.model = model;
        Child = new Live(Rows, (model, [nameof(AppModel.PermissionsVersion)]), (SpeechModels.Current, [nameof(SpeechModels.IsReady)]));
        // The switch is in Windows' Settings: looked at again while this page is open.
        Loaded += (_, _) => watching = Job.Start(async cancel =>
        {
            var before = Permissions.Microphone;
            while (await MainActor.Sleep(2, cancel))
            {
                var now = Permissions.Microphone;
                if (now != before) model.RefreshPermissions();
                before = now;
            }
        });
        Unloaded += (_, _) => watching?.Cancel();
    }

    /// <summary>What Windows asks for, each with its state and the way to grant it. (The
    /// Mac's other two, the screen and control, need no permission here.)</summary>
    private static WpfElement Rows() => Forms.Section(Say("הרשאות", "Permissions"),
        Say("לראות את המסך וללחוץ Windows מרשה בלי לשאול. חלון שרץ כמנהל נשאר מחוץ להישג ידו של Kite.", "Windows lets programs see the screen and click without asking. A window that runs as administrator stays out of Kite’s reach."),
        [.. Permissions.AllKinds.Select(kind =>
        {
            var given = kind.State() == PermissionState.Granted;
            var words = Ui.Row(9, Theme.Icon(given ? "checkmark" : "exclamationmark.triangle", 14, given ? Look.Now.Good : Look.Now.Warn), Forms.Words(kind.Title(), given ? null : kind.Why()));
            return Forms.Row(words, given ? null : Forms.Button(Say("השלמה", "Finish"), () => AppDelegate.Shared?.ShowWelcome(WelcomeStep.Permissions)));
        })]);
}
