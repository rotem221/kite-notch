using System.Windows;
using System.Windows.Controls;

namespace Kitte.App;

/// <summary>Signing in with ChatGPT, from the first run or from Settings: the browser
/// opens, and Kitte waits until the person comes back from it.</summary>
internal sealed class PlanSignIn
{
    public bool Waiting { get; private set; }
    public string? Problem { get; private set; }
    private Job? work;

    /// <summary>(Pressed again: OpenAI's page opens again.)</summary>
    /// <param name="from">Its window comes to the front again at the end.</param>
    /// <param name="ended">Told also when it did not work: then <see cref="Problem"/> says why.</param>
    public void Begin(WpfElement from, Action<bool> ended)
    {
        work?.Cancel();
        Waiting = true;
        Problem = null;
        work = Job.Start(async cancel =>
        {
            var told = await ChatGPTPlan.Shared.SignIn(Forms.Open, cancel: cancel);
            if (cancel.IsCancellationRequested) return;
            Waiting = false;
            Problem = told;
            Window.GetWindow(from)?.Activate();
            if (told is { Length: > 0 }) Forms.Announce(from, told);
            ended(told is null);
        });
    }

    public void Cancel()
    {
        work?.Cancel();
        work = null;
        Waiting = false;
        Problem = null;
    }
}

/// <summary>The plan in Settings: one row, for signing in or for what is in use now.</summary>
internal sealed class PlanRow : Decorator
{
    private const string Told = "ChatGPTPlanTold";

    private readonly AppModel model;
    private readonly Action changed;
    private readonly PlanSignIn signIn = new();
    private readonly Live inside;
    private bool leaving;
    private string? note;

    public PlanRow(AppModel model, Action changed)
    {
        this.model = model;
        this.changed = changed;
        Child = inside = new Live(Draw, (model, [nameof(AppModel.IsRunning)]));
        // (Put into the group again when the page is drawn again: that is not leaving it.)
        Unloaded += (_, _) => Job.After(0.5, () => { if (!IsLoaded && signIn.Waiting) { signIn.Cancel(); inside.Redraw(); } });
    }

    /// <summary>What it means that the plan is used. OpenAI asks that it be told once.</summary>
    public static string Meaning => Say("הבקשות ל-Codex נספרות במנוי שלך, לפי המגבלות שלו. אפשר לראות ולהגביל את השימוש של Kitte בהגדרות של ChatGPT.", "What Kitte asks Codex counts toward your plan and its limits. You can see and limit Kitte’s use in ChatGPT’s settings.");
    public static string Title => Say("Kitte משתמש במנוי ChatGPT שלך", "You’re using your ChatGPT plan");
    /// <summary>Shown once, here or at the first run.</summary>
    public static void WasTold() => Preferences.Set(Told, true);

    private WpfElement Draw()
    {
        var plan = ChatGPTPlan.Shared;
        FrameworkElement row;
        if (signIn.Waiting)
            row = Forms.Row(Say("ממשיכים בדפדפן", "Go on in the browser"), null, Forms.Progress(null, Say("ממתין", "Waiting")),
                Forms.Button(Say("ביטול", "Cancel"), () => { signIn.Cancel(); inside.Redraw(); }));
        else if (plan.IsWanted)
        {
            var leave = Forms.Button(Say("התנתקות", "Sign Out"), Leave);
            leave.IsEnabled = !leaving;
            row = Forms.Row(plan.IsOn ? Say("בשימוש: מנוי ChatGPT", "Using ChatGPT plan") : Say("ההתחברות ל-ChatGPT הסתיימה", "The ChatGPT sign-in has ended"), plan.Email,
                plan.IsOn ? Forms.Link(Say("ניהול השימוש", "Manage usage"), ChatGPTPlan.UsagePage) : Forms.Button(Say("התחברות מחדש", "Sign In Again"), Begin, main: true), leave);
        }
        else
            row = Forms.Row(Say("שימוש במנוי ChatGPT שלך", "Use your ChatGPT plan"), Say("בלי מפתח, לפי המגבלות של המנוי", "No key; the limits of your plan apply"),
                Forms.Button(Say("המשך עם ChatGPT", "Continue with ChatGPT"), Begin));
        var trouble = signIn.Problem ?? note;
        var whole = trouble is { Length: > 0 } ? Ui.Column(0, row, Ui.Box(Forms.Text(trouble, Forms.Callout, Look.Now.Bad), null, 0, new Thickness(14, 0, 14, 10))) : row;
        // (A task that is running keeps what it began with.)
        whole.IsEnabled = !model.IsRunning;
        return whole;
    }

    private void Begin()
    {
        note = null;
        signIn.Begin(this, done =>
        {
            inside.Redraw();
            if (!done) return;
            var first = !Preferences.Bool(Told);
            WasTold();
            model.BrainKeyChanged();
            var window = Window.GetWindow(this);
            changed();
            if (first) Forms.Tell(window, Title, Meaning, Say("הבנתי", "Got it"));
        });
        inside.Redraw();
    }

    private void Leave()
    {
        leaving = true;
        inside.Redraw();
        _ = MainActor.Start(async () =>
        {
            var confirmed = await ChatGPTPlan.Shared.SignOut();
            leaving = false;
            note = confirmed ? null : Say("Kitte מנותק, אבל OpenAI לא אישרה את זה. אפשר לנתק אותו גם בהגדרות של ChatGPT.", "Kitte is signed out, but OpenAI did not confirm it. You can also disconnect it in ChatGPT’s settings.");
            inside.Redraw();
            model.BrainKeyChanged();
            changed();
        });
    }
}
