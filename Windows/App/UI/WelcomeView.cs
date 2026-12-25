using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Kitte.App;

/// <summary>The steps of the first run (<c>WelcomeView.Step</c> on the Mac). The last one is
/// Windows' own: on the Mac the notch is the place, and here the person chooses one.</summary>
public enum WelcomeStep { Talk, Work, Approve, More, Brain, Permissions, Place }

/// <summary>The first time Kitte opens: what it does, the brain, what it needs to hear, and
/// where it stays. One button on every screen, a way back, and the other language.
/// It comes back at the step it stopped at.</summary>
public sealed class WelcomeView : KittePage
{
    public enum Brain { Checking, Missing, Waiting, NoKey, SigningIn, Trying, Ready, Failed }

    public const string SavedStep = "SetupStep";
    public static readonly Size Size = new(500, 590);

    private readonly AppModel model;
    private readonly Action finish;
    private WelcomeStep step;
    private Brain brain = Brain.Checking;
    /// <summary>The key as it is pasted, until it is kept in the Credential Manager.</summary>
    private string pasted = "";
    private string? problem;
    private Job? watching;
    private Live? top, foot;
    private readonly PlanSignIn signIn = new();
    /// <summary>Codex with a key, and not with a ChatGPT plan.</summary>
    private bool byKey;
    private readonly Action<WelcomeStep>? moved;

    /// <param name="moved">Told of every step, so that the window built anew in the other language is at the same one.</param>
    public WelcomeView(AppModel model, Action finish, WelcomeStep step = WelcomeStep.Talk, Action<WelcomeStep>? moved = null) : base(model)
    {
        this.moved = moved;
        this.model = model;
        this.finish = finish;
        this.step = Enum.IsDefined(step) ? step : WelcomeStep.Talk;
        Width = Size.Width;
        Height = Size.Height;
        // On a small screen, or one where everything is much enlarged, all of it is drawn smaller.
        MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 56);
    }

    protected override WpfElement Draw()
    {
        top = new Live(Top);
        foot = new Live(Foot);
        var whole = new DockPanel { Width = Size.Width - 56, Height = Size.Height - 56, Margin = new Thickness(28) };
        var bottom = Ui.Column(0, foot, Ways());
        DockPanel.SetDock(bottom, Dock.Bottom);
        whole.Children.Add(bottom);
        // (Words that came out longer than there is room for are drawn smaller, and not cut.)
        top.Width = Size.Width - 56;
        whole.Children.Add(new Viewbox { Child = top, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Top });
        return new Viewbox { Child = whole, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
    }

    protected override void Began()
    {
        // The files come in while another page is shown, too.
        Follow(SpeechModels.Current, () => { if (step == WelcomeStep.Permissions) Again(); }, nameof(SpeechModels.State));
        Watch();
    }

    protected override void Ended()
    {
        watching?.Cancel();
        signIn.Cancel();
    }

    /// <summary>The words and the button, for another moment of the same step.</summary>
    private void Again() { top?.Redraw(); foot?.Redraw(); }

    private void Go(WelcomeStep to)
    {
        // (A sign-in in the browser that was left open is over.)
        signIn.Cancel();
        if (brain == Brain.SigningIn) brain = Brain.NoKey;
        step = to;
        moved?.Invoke(to);
        Preferences.Set(SavedStep, (int)to);
        Child = null;
        Redraw();
        if (Theme.Moves && Child is { } now) { now.Opacity = 0; now.Move(OpacityProperty, 1, new Ease(0.25)); }
        Watch();
        // (Enter goes on: the button is the window's main one.) A screen reader is told where it is.
        if (heading is not null) Forms.Announce(this, heading);
    }

    // MARK: Parts

    private string? heading;

    private WpfElement Top() => step switch
    {
        WelcomeStep.Talk => Page(new WelcomePicture(WelcomePicture.Kind.Talk),
            Say($"לוחצים \u2066{Listen}\u2069 ומדברים", $"Press {Listen} and talk"),
            Say("הקיצור מתחיל הקשבה, ועוד פעם מפסיקה. אפשר גם לכתוב ל-Kitte, בלחיצה עליו או:", "The shortcut starts listening, and again stops it. You can also write to Kitte, with a click on it or:") + ListenShortcutRow.Keys(ShortcutAction.Write),
            Say("כשההקשבה פועלת, מה שנאמר נשלח למוח של Kitte כדי להבין אם פונים אליו.", "While it listens, what is said goes to Kitte’s brain, to tell whether you mean Kitte.")),
        WelcomeStep.Work => Page(new WelcomePicture(WelcomePicture.Kind.Work), Say("Kitte עובד מול העיניים", "Kitte works in front of you"),
            Say("הוא רואה את המסך, לוחץ ומקליד עם סמן משלו.", "It sees the screen, and clicks and types with its own cursor."),
            Say("בזמן משימה נשלחים צילומי מסך למוח שלו. בוחרים אותו עוד רגע.", "During a task, screenshots go to its brain. You choose it in a moment.")),
        WelcomeStep.Approve => Page(new WelcomePicture(WelcomePicture.Kind.Approve), Say("ההחלטה נשארת אצלך", "The decision stays yours"),
            Say("לפני שליחה, תשלום או מחיקה הוא מבקש אישור. לעצירה מיידית: Esc פעמיים.", "Before sending, paying or deleting, it asks. To stop it at once: Esc twice."),
            Say("הוא יכול לטעות, אז קוראים לפני שמאשרים.", "It can make mistakes, so read before you approve.")),
        WelcomeStep.More => Examples(),
        WelcomeStep.Brain => Chooser(),
        WelcomeStep.Permissions => PermissionsPage(),
        _ => PlacePage(),
    };
    private MoreAbilities Examples() { heading = MoreAbilities.Title; return new MoreAbilities(); }

    private string Listen => model.Settings.Shortcut(ShortcutAction.Listen).Title;

    private StackPanel Page(WpfElement? picture, string title, string text, string? note)
    {
        heading = title;
        if (picture is FrameworkElement p) { p.Margin = new Thickness(0, 0, 0, 12); p.HorizontalAlignment = HorizontalAlignment.Center; }
        return Ui.Column(9, picture, Heading(title),
            Forms.Text(text, Forms.Title3, Look.Now.Second).Centered(),
            note is null ? null : Forms.Text(note, Forms.Callout, Look.Now.Third).Centered().Above(2));
    }

    internal static TextBlock Heading(string title)
    {
        var t = Forms.Text(title, Forms.Title, weight: FontWeights.Bold).Centered();
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level1);
        return t;
    }

    private static FormButton MainButton(string title, Action action)
    {
        var button = Forms.Button(title, action, main: true);
        button.Width = 220;
        button.MinHeight = 40;
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.IsDefault = true;
        if (button.Content is TextBlock words) words.FontSize = Forms.Title3;
        return button;
    }

    /// <summary>The way back, where one is, and the other language: on every screen, so that a
    /// wrong choice is never more than a click away.</summary>
    private Grid Ways()
    {
        var look = Look.Now;
        var dots = Ui.Row(7, [.. Enum.GetValues<WelcomeStep>().Select(s => (WpfElement)Ui.Dot(7, s == step ? look.Accent : look.Control))]);
        dots.HorizontalAlignment = HorizontalAlignment.Center;
        dots.VerticalAlignment = VerticalAlignment.Center;
        PlainButton Way(string symbol, string text, Action action, HorizontalAlignment side) => new(Ui.Row(6, Theme.Icon(symbol, 11, look.Second), Forms.Text(text, Forms.Body, look.Second)), text, action, hint: false)
        { HorizontalAlignment = side, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(-8, 0, -8, 0) };
        var row = new Grid { Height = 28, Margin = new Thickness(0, 8, 0, -6), Children = { dots } };
        if (step > WelcomeStep.Talk) row.Children.Add(Way(Theme.Direction == FlowDirection.RightToLeft ? "chevron.right" : "chevron.left", Say("הקודם", "Back"), () => Go(step - 1), HorizontalAlignment.Left));
        var other = model.Settings.Language.Other();
        row.Children.Add(Way("globe", other.Title(), () => model.Settings = model.Settings with { Language = other }, HorizontalAlignment.Right));
        return row;
    }

    private FormButton? connect;

    /// <summary>The one button, and a quiet one under it where there is a choice.</summary>
    private WpfElement Foot()
    {
        connect = null;
        WpfElement main;
        switch (step)
        {
            case WelcomeStep.Brain:
                main = brain switch
                {
                    Brain.Checking or Brain.Trying => Waiting(),
                    Brain.Missing => MainButton(Say("התקנה", "Install"), Install),
                    Brain.Waiting => MainButton(Say("לפתוח שוב", "Open Again"), Install),
                    Brain.NoKey when OffersPlan => MainButton(Say("המשך עם ChatGPT", "Continue with ChatGPT"), SignInWithPlan),
                    Brain.SigningIn => MainButton(Say("לפתוח שוב", "Open Again"), SignInWithPlan),
                    Brain.NoKey => connect = MainButton(Say("חיבור", "Connect"), Connect),
                    Brain.Failed => MainButton(pasted.Length == 0 ? Say("לנסות שוב", "Try Again") : Say("חיבור", "Connect"), () => { if (pasted.Length == 0) _ = MainActor.Start(Check); else Connect(); }),
                    _ => MainButton(Say("המשך", "Continue"), Next),
                };
                if (connect is not null) connect.IsEnabled = pasted.Length > 0;
                break;
            case WelcomeStep.Permissions: main = MissingKind is { } missing ? Give(missing) : MainButton(Say("המשך", "Continue"), Next); break;
            case WelcomeStep.Place: main = MainButton(Say("מתחילים", "Start"), finish); break;
            default: main = MainButton(Say("המשך", "Continue"), Next); break;
        }
        // "Later", where something can wait.
        var canWait = step switch
        {
            WelcomeStep.Brain => brain != Brain.Ready,
            WelcomeStep.Permissions => MissingKind is not null && SpeechModels.Current.State is not (SpeechState.Downloading or SpeechState.Checking),
            _ => false,
        };
        var name = Say("אחר כך", "Not Now");
        var quiet = new PlainButton(Forms.Text(name, Forms.Body, Look.Now.Second), name, Next, hint: false) { HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(8, 2, 8, 2) };
        if (!canWait) quiet.Visibility = Visibility.Hidden;
        return Ui.Column(7, main, quiet);
    }

    private static FrameworkElement Waiting()
    {
        var busy = Forms.Progress(null, Say("רגע", "One moment"));
        busy.HorizontalAlignment = HorizontalAlignment.Center;
        return new Grid { Height = 40, Children = { busy } };
    }

    private void Next()
    {
        if (step == WelcomeStep.Place) finish(); else Go(step + 1);
    }

    // MARK: The brain

    private ProviderKind Kind => model.Settings.Provider.Kind;

    private bool HasPlan => Kind == ProviderKind.Codex;
    private bool OffersPlan => HasPlan && !byKey;
    private bool OnPlan => HasPlan && ChatGPTPlan.Shared.IsWanted;

    private WpfElement Chooser()
    {
        string name = Brand.Name(Kind), maker = Brand.Maker(Kind), program = Kind == ProviderKind.Codex ? "Codex" : "Claude Code";
        var (title, text) = brain switch
        {
            Brain.Checking => (Say("בוחרים מוח", "Choose a brain"), Say("עוד רגע.", "One moment.")),
            Brain.Missing when HasPlan => (Say("Codex עוד לא מותקן", "Codex is not installed yet"), Say("ייפתח חלון PowerShell שמתקין את Codex מהאתר של OpenAI. אחר כך מתחברים.", "A PowerShell window installs Codex from OpenAI’s site. Then you sign in.")),
            Brain.Missing => (Say($"{name} עוד לא מותקן", $"{name} is not installed yet"), Say($"ייפתח חלון PowerShell שמתקין את {program} מהאתר של {maker}. אחר כך מוסיפים מפתח.", $"A PowerShell window installs {program} from {maker}’s site. Then you add a key.")),
            Brain.Waiting => (Say("ממתין להתקנה", "Waiting for the installation"), Say("כשהיא תסתיים, המסך הזה ימשיך לבד.", "When it is done, this window goes on by itself.")),
            Brain.NoKey when OffersPlan => (Say("משתמשים במנוי ChatGPT שלך", "Use your ChatGPT plan"), Say("מאשרים בדפדפן, בדף של OpenAI. בלי מפתח, ולפי המגבלות של המנוי. Kitte עצמו חינם.", "You approve it in the browser, on OpenAI’s page. No key, and the limits of your plan apply. Kitte itself is free.")),
            Brain.SigningIn => (Say("ממשיכים בדפדפן", "Go on in the browser"), Say("אחרי האישור בדף של OpenAI, המסך הזה ימשיך לבד.", "After you approve on OpenAI’s page, this window goes on by itself.")),
            Brain.NoKey => (Say("מדביקים מפתח API", "Paste an API key"), Say($"יוצרים אותו באתר של {maker}, ומשלמים ישירות להם לפי שימוש.", $"Make it on {maker}’s site. You pay them for what you use.")),
            Brain.Trying => (Say($"בודק ש-{name} עונה", $"Checking that {name} answers"), Say("עוד רגע.", "One moment.")),
            Brain.Ready when OnPlan => (PlanRow.Title, PlanRow.Meaning),
            Brain.Failed when OnPlan => (Say($"{name} לא עונה", $"{name} does not answer"), Say("ההתחברות תקינה, אבל לא הגיעה תשובה. אולי הגעת למגבלת השימוש במנוי.", "The sign-in is fine, but no answer came. You may have reached your plan’s limit.")),
            Brain.Ready => (Say($"{name} מחובר", $"{name} is connected"), Say($"המפתח שמור במנהל האישורים של Windows. השימוש מחויב בחשבון שלך ב-{maker}.", $"The key is kept in Windows Credential Manager. Use is billed to your {maker} account.")),
            _ => (Say($"{name} לא עונה", $"{name} does not answer"), Say($"המפתח תקין, אבל לא הגיעה תשובה. אולי אין קרדיט בחשבון ב-{maker}.", $"The key is fine, but no answer came. The {maker} account may have no credit.")),
        };
        var asks = brain is (Brain.NoKey or Brain.Failed) && !(brain == Brain.NoKey ? OffersPlan : OnPlan);
        var page = Page(new WelcomePicture(WelcomePicture.Kind.Brain, Kind, Choose), title, text, asks ? null
            : HasPlan && brain is Brain.NoKey or Brain.SigningIn ? Say("Kitte הוא פרויקט עצמאי, ולא מוצר של OpenAI. השימוש במנוי לפי התנאים שלה.", "Kitte is independent, not an OpenAI product. OpenAI’s terms apply.")
            : Say("אפשר להחליף בכל רגע בהגדרות.", "You can change it any time in Settings."));
        if (asks) page.Children.Add(new KeyField(Kind, pasted, now => { var was = pasted.Length > 0; pasted = now; if (connect is not null) connect.IsEnabled = now.Length > 0; else if (was != now.Length > 0) foot?.Redraw(); }, problem, Connect).Above(12));
        if (brain == Brain.NoKey && OffersPlan && signIn.Problem is { Length: > 0 } told) page.Children.Add(Forms.Text(told, Forms.Callout, Look.Now.Bad).Centered());
        if (brain == Brain.NoKey && HasPlan)
            page.Children.Add(Forms.Link(OffersPlan ? Say("או עם מפתח API", "Or with an API key") : Say("או עם מנוי ChatGPT", "Or with your ChatGPT plan"), () => { byKey = !byKey; problem = null; Again(); }));
        else if (OnPlan && brain is Brain.Ready or Brain.Failed) page.Children.Add(Forms.Link(Say("ניהול השימוש ב-ChatGPT", "Manage usage in ChatGPT"), ChatGPTPlan.UsagePage));
        return page;
    }

    private void SignInWithPlan()
    {
        signIn.Begin(this, done =>
        {
            if (!done) { To(Brain.NoKey); return; }
            PlanRow.WasTold();
            model.BrainKeyChanged();
            _ = MainActor.Start(Check);
        });
        To(Brain.SigningIn);
    }

    private void To(Brain now) { brain = now; if (step == WelcomeStep.Brain) Again(); }

    private void Choose(ProviderKind kind)
    {
        if (kind == Kind) return;
        signIn.Cancel();
        byKey = false;
        model.Settings = model.Settings with { Provider = ProviderConfig.Defaults(kind) };
        pasted = "";
        problem = null;
        _ = MainActor.Start(Check);
    }

    private void Install()
    {
        BrainInstaller.Open(Kind);
        To(Brain.Waiting);
    }

    private void Connect()
    {
        if (pasted.Length > 0) _ = MainActor.Start(async () =>
        {
            var (asked, before) = (Kind, brain);
            if (before is Brain.Trying) return;
            To(Brain.Trying);
            var answer = await BrainKey.Take(pasted, asked);
            if (asked != Kind) return;
            problem = answer;
            if (problem is not null) { To(before); Forms.Announce(this, problem); return; }
            pasted = "";
            model.BrainKeyChanged();
            await Check();
        });
    }

    /// <summary>While a step waits for something outside Kitte, look for it.</summary>
    private void Watch()
    {
        watching?.Cancel();
        if (!IsOn || step is not (WelcomeStep.Brain or WelcomeStep.Permissions)) return;
        watching = Job.Start(async cancel =>
        {
            if (step == WelcomeStep.Brain && brain == Brain.Checking)
            {
                // Only Codex is here: start from it.
                if (Kind == ProviderKind.ClaudeCode && !BrainStatus.IsInstalled(ProviderKind.ClaudeCode) && BrainStatus.IsInstalled(ProviderKind.Codex)) Choose(ProviderKind.Codex); else await Check();
            }
            var before = Permissions.Microphone;
            while (await MainActor.Sleep(step == WelcomeStep.Brain ? 2.5 : 1, cancel))
            {
                if (step == WelcomeStep.Brain && brain == Brain.Waiting && BrainStatus.IsInstalled(Kind)) await Check();
                if (step != WelcomeStep.Permissions) continue;
                model.RefreshPermissions();
                var now = Permissions.Microphone;
                if (now != before) Again();
                before = now;
            }
        });
    }

    private async Task Check()
    {
        var asked = Kind;
        To(Brain.Checking);
        var status = await BrainStatus.Check(asked);
        // (Another one was chosen meanwhile: this answer is not about it.)
        if (asked != Kind) return;
        switch (status)
        {
            case BrainStatus.Missing: To(Brain.Missing); break;
            case BrainStatus.NoKey: To(Brain.NoKey); break;
            default:
                // A real question: the account may lack this model, or credit.
                To(Brain.Trying);
                var answered = await BrainStatus.Answering(model.Settings.Provider);
                if (asked != Kind) return;
                if (answered is null) { To(Brain.Failed); break; }
                if (answered != model.Settings.Provider.Model) model.Settings = model.Settings with { Provider = model.Settings.Provider with { Model = answered } };
                To(Brain.Ready);
                break;
        }
    }

    // MARK: Hearing

    // Looking at the screen and using the mouse need no permission on Windows. What is
    // left is hearing: the microphone's switch, and the files that turn speech into words.

    private static PermissionKind? MissingKind
    {
        get { foreach (var kind in Permissions.AllKinds) if (kind.State() != PermissionState.Granted) return kind; return null; }
    }

    private static bool Fetching => SpeechModels.Current.State is SpeechState.Downloading or SpeechState.Checking;

    /// <summary>The button that gives what is missing. While the files come in, the first run
    /// goes on: they arrive by themselves.</summary>
    private FormButton Give(PermissionKind kind) => kind switch
    {
        PermissionKind.Microphone => MainButton(Say("לפתוח את ההגדרה", "Open the Setting"), () => Permissions.OpenSettings(kind.Anchor() ?? Permissions.MicrophonePage)),
        _ when Fetching => MainButton(Say("המשך", "Continue"), Next),
        _ when SpeechModels.Current.State is SpeechState.Failed => MainButton(Say("לנסות שוב", "Try Again"), () => kind.Request()),
        _ => MainButton(Say("הורדה", "Download"), () => kind.Request()),
    };

    private WpfElement PermissionsPage()
    {
        var look = Look.Now;
        var missing = MissingKind;
        heading = missing is null ? Say("Kitte שומע", "Kitte can hear") : Say("כדי ש-Kitte ישמע", "So that Kitte can hear");
        var rows = new List<WpfElement>();
        foreach (var kind in Permissions.AllKinds)
        {
            var (here, given) = (kind == missing, kind.State() == PermissionState.Granted);
            var icon = Theme.Icon(kind.Symbol(), 18, here ? look.Accent : look.Second);
            icon.Width = 26;
            icon.TextAlignment = TextAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            var (line, colour) = (kind, SpeechModels.Current.State) switch
            {
                (PermissionKind.Speech, SpeechState.Downloading d) => (Say($"מוריד: {(int)(d.Part * 100)}%. אפשר להמשיך בינתיים", $"Downloading: {(int)(d.Part * 100)}%. You can go on meanwhile"), look.Second),
                (PermissionKind.Speech, SpeechState.Checking) => (Say("בודק את הקבצים", "Checking the files"), look.Second),
                (PermissionKind.Speech, SpeechState.Failed f) => (f.Reason, look.Bad),
                _ => (here ? kind.Explained() : kind.Why(), look.Second),
            };
            var words = Ui.Column(1, Forms.Text(kind.Title(), weight: here ? FontWeights.SemiBold : FontWeights.Normal), Forms.Text(line, Forms.Callout, colour));
            if (kind == PermissionKind.Speech && SpeechModels.Current.State is SpeechState.Downloading part)
            {
                var bar = Forms.Progress(part.Part, Say("הורדה", "Download"), 250);
                bar.HorizontalAlignment = HorizontalAlignment.Left;
                words.Children.Add(bar.Above(6));
            }
            words.VerticalAlignment = VerticalAlignment.Center;
            WpfElement state = kind == PermissionKind.Speech && Fetching
                ? Forms.IconButton("xmark", Say("ביטול ההורדה", "Cancel the download"), SpeechModels.Current.Cancel)
                : given ? Theme.Icon("checkmark", 16, look.Good).Named(Say("ניתן", "Given"), hint: false) : Ring(look.Edge);
            rows.Add(Forms.Row(Lead(icon, words), state));
        }
        var page = Page(null, heading, missing is null
            ? Say("הקול הופך למילים כאן, על המחשב.", "Sound is turned into words here, on the PC.")
            : Say("אפשר גם בלי: כותבים ל-Kitte, והוא עובד אותו דבר.", "It also works without: write to Kitte, and it does the same."), null);
        page.Children.Add(((FrameworkElement)Forms.Section(null, null, [.. rows])).Above(14));
        return page;
    }

    private static DockPanel Lead(FrameworkElement icon, FrameworkElement words)
    {
        var row = new DockPanel();
        icon.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(words);
        return row;
    }

    private static FrameworkElement Ring(Brush edge) => new System.Windows.Shapes.Ellipse { Width = 16, Height = 16, Stroke = edge, StrokeThickness = 1.5, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center };

    // MARK: Its place

    private StackPanel PlacePage()
    {
        heading = HomeChoice.Title;
        // The last choice, once nothing else is waiting.
        return Ui.Column(12, new HomeChoice(model), Forms.Section(null, null, new LoginItemToggle()));
    }

    /// <summary>For an update: Kitte only closes. Its installer waits for that, and opens the new
    /// copy. (On the Mac Kitte opens itself again, also after a permission; Windows closes no
    /// program for a permission.)</summary>
    public static void Reopen() => MainActor.Post(() => AppDelegate.Shared?.Quit());
}

/// <summary>Installs Claude Code or Codex when it is missing: a PowerShell window runs
/// the maker's own installer.</summary>
public static class BrainInstaller
{
    public static string Script(ProviderKind kind, string last = """Write-Host "Done. No need to sign in here: close this window and go back to Kitte." """)
    {
        var (name, from, installer) = kind == ProviderKind.Codex
            ? ("Codex", "chatgpt.com", "irm https://chatgpt.com/codex/install.ps1 | iex")
            : ("Claude Code", "claude.ai", "irm https://claude.ai/install.ps1 | iex");
        // In a PowerShell of its own: whatever way the maker's script ends, this window
        // stays and says how it went.
        return $$"""
            Clear-Host
            Write-Host "Installing {{name}} from {{from}} ..."
            & "$PSHOME\powershell.exe" -NoProfile -ExecutionPolicy Bypass -Command '$ProgressPreference = "SilentlyContinue"; $ErrorActionPreference = "Stop"; {{installer}}'
            if ($LASTEXITCODE -ne 0) {
                Write-Host ""
                Write-Host "The installation did not finish. Check the internet connection and try again."
                return
            }
            Write-Host ""
            {{last}}
            """;
    }

    public static void Open(ProviderKind kind) => Run($"Install {Brand.Name(kind)}", Script(kind));

    /// <summary>These lines, in a PowerShell window that stays open.</summary>
    internal static void Run(string name, string script)
    {
        try
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Kitte");
            System.IO.Directory.CreateDirectory(folder);
            var file = System.IO.Path.Combine(folder, name + ".ps1");
            // (Windows PowerShell reads UTF-8 only with the mark at its start.)
            System.IO.File.WriteAllText(file, script, new UTF8Encoding(true));
            var start = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = true, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            };
            foreach (var one in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-NoExit", "-File", file }) start.ArgumentList.Add(one);
            Process.Start(start)?.Dispose();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            VoiceLog.Write($"the window for a brain did not open: {e.GetType().Name}");
        }
    }
}

/// <summary>Where a key is pasted, what is wrong with it, and where to get one.</summary>
public sealed class KeyField : Decorator
{
    public KeyField(ProviderKind kind, string pasted, Action<string> changed, string? problem = null, Action? submit = null)
    {
        MaxWidth = 380;
        var maker = Brand.Maker(kind);
        Child = Ui.Column(7,
            new FieldBox(pasted, Say("מפתח API", "API key"), kind == ProviderKind.Codex ? "sk-…" : "sk-ant-…", changed, submit, secret: true),
            problem is null ? null : Forms.Text(problem, Forms.Callout, Look.Now.Bad).Centered(),
            Forms.Link(Say($"יצירת מפתח באתר של {maker}", $"Make a key on {maker}’s site"), BrainKey.Page(kind).ToString()));
    }
}

/// <summary>What else it can do: three examples, one after another. A click on a
/// sentence shows its own.</summary>
public sealed class MoreAbilities : Decorator
{
    public static readonly IReadOnlyList<Ability> Shown = [Ability.Text, Ability.Tell, Ability.Teach];
    public static string Title => Say("ועוד דברים שאפשר להגיד", "More things to say");

    private int at;
    private readonly Grid picture = new() { Height = WelcomePicture.Size.Height, Margin = new Thickness(0, 0, 0, 6) };
    private readonly Live list;
    private Job? turning;

    public MoreAbilities()
    {
        list = new Live(Sentences);
        Child = Ui.Column(6, picture, WelcomeView.Heading(Title), list,
            Forms.Text(Say("לכל הדוגמאות, בכל רגע: ״מה אתה יודע לעשות?״", "For all the examples, at any time: “What can you do?”"), Forms.Callout, Look.Now.Third).Centered().Above(2));
        Play();
        Loaded += (_, _) => Wait();
        Unloaded += (_, _) => turning?.Cancel();
    }

    private WpfElement Sentences() => Ui.Column(2, [.. Shown.Select((a, i) =>
    {
        var on = i == at;
        var text = Say($"״{a.Example()}״", $"“{a.Example()}”") + (a == Ability.Text ? Say(" · על טקסט מסומן", " · on selected text") : "");
        var button = new PlainButton(Forms.Text(text, Forms.Title3, on ? Look.Now.Text : Look.Now.Second, on ? FontWeights.SemiBold : FontWeights.Normal).Centered(), text, () => Show(i), hint: false)
        { HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(8, 1, 8, 1) };
        AutomationProperties.SetHelpText(button, a.Line());
        if (on) AutomationProperties.SetItemStatus(button, Say("מוצג עכשיו", "Shown now"));
        return (WpfElement)button;
    })]);

    private void Show(int i)
    {
        at = i;
        Play();
        list.Redraw();
        Wait();
    }

    private void Play()
    {
        var old = picture.Children.Count > 0 ? picture.Children[^1] : null;
        var now = new KitteScenePlayer(Shown[at].Scene(), WelcomePicture.Size.Width) { HorizontalAlignment = HorizontalAlignment.Center };
        picture.Children.Add(now);
        if (old is null) return;
        now.Opacity = 0;
        now.Move(OpacityProperty, 1, new Ease(0.35, System.Windows.Media.Animation.EasingMode.EaseInOut), () => picture.Children.Remove(old));
    }

    private void Wait()
    {
        turning?.Cancel();
        if (!Theme.Moves) return;
        turning = Job.After(Shown[at].Scene().Seconds(), () => Show((at + 1) % Shown.Count));
    }
}
