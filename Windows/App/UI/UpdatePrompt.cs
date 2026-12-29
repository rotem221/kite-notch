using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Kitte.App;

/// <summary>Tells the person there is a new version and offers to install it. A small
/// window in the corner of the screen, at a quiet moment: it never takes the
/// keyboard, never covers a task or a call, and nothing is installed without a
/// click. "Later" puts it off for a day. It stays while the update comes in
/// and is installed, and once Kitte has reopened it says that it is done.
/// Nothing of it without a place where versions are published.</summary>
public sealed class UpdatePrompt
{
    public static readonly UpdatePrompt Shared = new();
    private const string Later = "UpdateAskAgain", Until = "UpdateAskAgainUntil";
    private const string Done = "UpdatedTo", News = "UpdatedNotes";
    private KitteWindow? window;

    /// <summary>Kept for the copy that opens next, which tells the person it is done.</summary>
    public static void Remember(AppRelease release)
    {
        Preferences.Set(News, release.Notes);
        Preferences.Set(Done, release.Version.ToString());
        // (Kitte closes right after.)
        Preferences.Save();
    }

    /// <summary>Right after an update: "Kitte is up to date", once. It leaves by itself.</summary>
    public void ShowDone(AppModel model, double after = 1)
    {
        if (Preferences.String(Done) is not { } saved) return;
        var notes = Preferences.String(News) ?? "";
        Preferences.Remove(Done);
        Preferences.Remove(News);
        var version = Updater.Shared.Version;
        if (saved != version) return;
        Job.After(after, () =>
        {
            if (window is not null) return;
            Show(model, new UpdatePromptView.UpdatedTo(version, AppRelease.Headline(notes)));
            if (window?.Content is WpfElement view) Forms.Announce(view, UpdatePromptView.DoneTitle(version));
        });
    }

    /// <summary>Waits for a quiet moment, then shows the window.</summary>
    public void Offer(AppRelease release, AppModel model) => _ = MainActor.Start(async () =>
    {
        while (!Quiet(model)) await MainActor.Sleep(60);
        // It may have been installed from Settings, or put off, meanwhile.
        if (Updater.Shared.Available != release || window is not null || !MayAsk(release)) return;
        Show(model);
    });


    public static bool MayAsk(AppRelease release, DateTime? now = null) =>
        Preferences.String(Later) != release.Version.ToString() || !Preferences.Has(Until) || Seconds(now ?? DateTime.UtcNow) >= Preferences.Double(Until);

    private static double Seconds(DateTime at) => (at.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds;

    private static bool Quiet(AppModel model) => !model.IsEngaged && MicUsage.OtherAppsUsingInput().Count == 0;

    private void Show(AppModel model, UpdatePromptView.UpdatedTo? updated = null)
    {
        var view = new UpdatePromptView(model, updated, later: PutOff, close: Close);
        var mine = window = new KitteWindow { Title = "Kitte", Content = view, SizeToContent = SizeToContent.WidthAndHeight, Opacity = 0 };
        mine.SizeChanged += (_, _) => Fit(mine);
        mine.Show();
        Fit(mine);
        mine.Raise();
        mine.Move(WpfElement.OpacityProperty, 1, new Ease(0.25));
    }

    /// <summary>As tall as its words, in the corner by the clock.</summary>
    private static void Fit(KitteWindow window)
    {
        if (window.ActualHeight < 40) return;
        var place = Corner.Place(new Size(window.ActualWidth, window.ActualHeight), gap: 12 - UpdatePromptView.Room);
        window.MoveTo(place.Origin);
    }

    private void PutOff()
    {
        if (Updater.Shared.Available is { } r)
        {
            Preferences.Set(Later, r.Version.ToString());
            Preferences.Set(Until, Seconds(DateTime.UtcNow) + 20 * 3600);
        }
        Close();
    }

    private void Close()
    {
        window?.Close();
        window = null;
    }
}

public sealed class UpdatePromptView : Decorator
{
    /// <summary>The update is done, and this copy is the new one.</summary>
    public sealed record UpdatedTo(string Version, string News);

    public new const double Width = 270;
    /// <summary>Around the card, for its shadow.</summary>
    public const double Room = 14;

    private readonly AppModel model;
    private readonly UpdatedTo? updated;
    private readonly Action later, close;
    private readonly Updater updater = Updater.Shared;
    private readonly Live card;
    private Bar? bar;
    private TextBlock? line;
    private Job? staying;

    public static string DoneTitle(string version) => Say($"Kitte עודכן לגרסה {version}", $"Kitte was updated to {version}");

    public UpdatePromptView(AppModel model, UpdatedTo? updated, Action later, Action close)
    {
        this.model = model;
        this.updated = updated;
        this.later = later;
        this.close = close;
        Child = card = new Live(Card);
        IDisposable? following = null, language = null;
        Loaded += (_, _) =>
        {
            following ??= updater.Follow(Moved, nameof(Updater.Phase));
            language ??= model.Follow(() => { if (FlowDirection != Theme.Direction) Again(); }, nameof(AppModel.Settings));
            Look.Changed += Again;
            if (updated is not null) staying ??= Job.Start(Stay);
        };
        Unloaded += (_, _) =>
        {
            following?.Dispose();
            language?.Dispose();
            following = language = null;
            Look.Changed -= Again;
            staying?.Cancel();
        };
    }

    private void Again() => card.Redraw();

    /// <summary>More of it came in: the bar goes on from where it is.</summary>
    private void Moved()
    {
        if (updated is not null) return;
        if (bar is not null && line is not null && updater.Phase is UpdatePhase.Downloading d) { bar.Go(d.Part); line.Text = Languages.Mark + Detail; }
        else Again();
    }

    private string? Problem => updated is null && updater.Phase is UpdatePhase.Failed f ? f.Reason : null;

    private WpfElement Card()
    {
        FlowDirection = Theme.Direction;
        var look = Look.Now;
        TextElement.SetForeground(this, look.Text);
        bar = null;

        var icon = new Grid { Width = 38, Height = 38, VerticalAlignment = VerticalAlignment.Top };
        var kite = KitteScene.Icon(34);
        kite.HorizontalAlignment = HorizontalAlignment.Left;
        kite.VerticalAlignment = VerticalAlignment.Top;
        icon.Children.Add(kite);
        if (updated is not null)
        {
            var tick = Theme.Icon("checkmark", 9, Brushes.White);
            tick.HorizontalAlignment = HorizontalAlignment.Center;
            tick.VerticalAlignment = VerticalAlignment.Center;
            icon.Children.Add(new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Theme.Brush("#28A745"), Child = tick, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom });
        }
        line = Forms.Text(Problem ?? Detail, Forms.Callout, look.Second, lines: Problem is null ? 1 : 3);
        var words = Ui.Column(1, Forms.Text(Title, weight: FontWeights.SemiBold), line);
        words.VerticalAlignment = VerticalAlignment.Center;
        words.Margin = new Thickness(10, 0, 0, 0);
        var head = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(words);

        var inside = Ui.Column(10, head, Below());
        var ground = Ui.Box(inside, look.Floating, 14, new Thickness(12), look.Line);
        ground.Effect = Ui.Shadow(Room, 3, 0.28);
        ground.Margin = new Thickness(Room);
        ground.Width = Width;
        return ground;
    }

    private FrameworkElement Below()
    {
        if (updated is not null) return new SolidButton(Say("מעולה", "Great"), close, wide: true) { Height = 28 };
        switch (updater.Phase)
        {
            case UpdatePhase.Downloading d:
                bar = new Bar(d.Part) { Height = 6, Margin = new Thickness(0, 9, 0, 9) };
                return bar.Named(Say("הורדה", "Download"), hint: false);
            case UpdatePhase.Installing or UpdatePhase.Checking:
                // The bar once all of it is here: it breathes until Kitte closes.
                var full = new Bar(1) { Height = 6, Margin = new Thickness(0, 9, 0, 9) };
                if (Theme.Moves) full.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.35, TimeSpan.FromSeconds(0.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
                full.Unloaded += (_, _) => full.BeginAnimation(OpacityProperty, null);
                return full.Named(Say("התקנה", "Installing"), hint: false);
            case UpdatePhase.Failed:
                return new SolidButton(Say("סגירה", "Close"), close, wide: true) { Height = 28 };
            default:
                return Pair(new SolidButton(Say("עדכון עכשיו", "Update Now"), () =>
                {
                    if (updater.Available is { } r) _ = MainActor.Start(() => updater.Install(r, busy: () => model.IsRunning, reopen: WelcomeView.Reopen));
                }, SolidButton.Blue, wide: true), Say("מחר", "Later"));
        }
    }

    /// <summary>What to do, and beside it a way to put it off.</summary>
    private DockPanel Pair(SolidButton main, string notNow)
    {
        main.Height = 28;
        var wait = new SolidButton(notNow, later) { Height = 28, Margin = new Thickness(8, 0, 0, 0) };
        var row = new DockPanel();
        DockPanel.SetDock(wait, Dock.Right);
        row.Children.Add(wait);
        row.Children.Add(main);
        return row;
    }

    /// <summary>Long enough to read, and longer while the pointer is on it.</summary>
    private async Task Stay(CancellationToken cancel)
    {
        var left = 9.0;
        while (left > 0)
        {
            if (!await MainActor.Sleep(0.25, cancel)) return;
            if (!IsMouseOver) left -= 0.25;
        }
        close();
    }

    private string Title => updated is not null ? DoneTitle(updated.Version)
        : Problem is not null ? Say("Kitte לא עודכן", "Kitte was not updated")
        : updater.Phase switch
        {
            UpdatePhase.Downloading => Say("מוריד את העדכון", "Downloading the update"),
            UpdatePhase.Installing => Say("מתקין את העדכון", "Installing the update"),
            _ => Say($"יש גרסה חדשה: {updater.Available?.Version}", $"New version: {updater.Available?.Version}"),
        };

    private string Detail => updated is not null ? updated.News.Length == 0 ? Say("הכול מוכן", "Everything is ready") : updated.News
        : updater.Phase switch
        {
            UpdatePhase.Downloading d => Say($"{(int)(d.Part * 100)}% · אפשר להמשיך לעבוד", $"{(int)(d.Part * 100)}% · You can keep working"),
            UpdatePhase.Installing => Say("Kitte ייסגר לרגע וייפתח מחדש", "Kitte will reopen in a moment"),
            _ => updater.Available is { } r ? AppRelease.Headline(r.Notes) : Say("כמה שניות", "A few seconds"),
        };
}
