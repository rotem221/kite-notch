using System.Windows;
using System.Windows.Controls;

namespace Kitte.App;

/// <summary>What Kitte is and who made it, in the words the settings page and the menu share.</summary>
public static class About
{
    public static string Made => Say("נוצר באהבה על ידי רותם ועמית דדון, מתוך צורך אמיתי.", "Made with love by Rotem and Amit Dadon, out of a real need.");
    public static string Shared => Say("פורסם לציבור כקוד פתוח, לשימוש של כולם.", "Released to the public as open source, for everyone.");
    public static string Wish => Say("שהמחשב יקשיב לך, ולא להפך.", "So the computer listens to you, and not the other way around.");
    public static string Legal => Say("© 2026 יוצרי Kitte. בלי אחריות. פרויקט עצמאי, לא של Anthropic,\u200F OpenAI או Microsoft.", "© 2026 the Kitte authors. Without warranty. An independent project, not of Anthropic, OpenAI or Microsoft.");

    private const string Code = "https://github.com/rotem221/kite-notch";
    /// <summary>The site has the same page in both languages.</summary>
    private static string Page(string name) => "https://kitte.app/" + Say("he/", "") + name;

    public sealed record Line(string Title, string Symbol, string Detail, string Address);

    public static IReadOnlyList<Line> Links =>
    [
        new(Say("האתר של Kitte", "The Kitte site"), "globe", "kitte.app", Page("")),
        new(Say("היוצרים", "The makers"), "person.2", "dnp.co.il", "https://dnp.co.il"),
        new(Say("הקוד", "The code"), "chevron.left.forwardslash.chevron.right", "GitHub", Code),
    ];

    /// <summary>The licence and the notices travel beside the program; else they are on the web.</summary>
    public static IReadOnlyList<Line> Papers =>
    [
        new(Say("רישיון", "License"), "doc.text", "GPL-3.0", Beside("LICENSE.txt") ?? Code + "/blob/main/LICENSE"),
        new(Say("קרדיטים", "Credits"), "star", "", Beside("CREDITS.txt") ?? Code + "/blob/main/docs/CREDITS.md"),
        new(Say("תנאי שימוש", "Terms"), "checkmark.seal", "", Page("terms.html")),
        new(Say("פרטיות", "Privacy"), "lock", "", Page("privacy.html")),
    ];

    private static string? Beside(string file)
    {
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, file);
        return System.IO.File.Exists(path) ? path : null;
    }

    /// <summary>"About Kitte" in the menu: the same page. (macOS has a panel of its own for this.)</summary>
    public static void ShowPanel() => AppDelegate.Shared?.ShowSettings(SettingsPage.About);
}

/// <summary>The About page in Settings.</summary>
public sealed class AboutView : Decorator
{
    public AboutView()
    {
        var look = Look.Now;
        var picture = KitteScene.Icon(64);
        picture.HorizontalAlignment = HorizontalAlignment.Center;
        var top = Ui.Column(0,
            picture,
            Forms.Text("Kitte", 24, weight: FontWeights.Bold).Centered().Above(4),
            Forms.Text(Say($"גרסה {Updater.Shared.Version}", $"Version {Updater.Shared.Version}"), brush: look.Second).Centered(),
            Forms.Text(About.Made, weight: FontWeights.Medium).Centered().Above(8),
            Forms.Text(About.Wish, brush: look.Second).Centered().Above(2));
        top.Margin = new Thickness(0, 0, 0, 16);
        var papers = Forms.Section(null, null, [.. About.Papers.Select(Row)]);
        papers.Margin = new Thickness(0, 0, 0, 10);
        var foot = Ui.Column(2, Forms.Quiet(About.Shared).Centered(), Forms.Quiet(About.Legal).Centered());
        foot.Margin = new Thickness(14, 0, 14, 14);
        Child = SettingsView.Groups(top, Forms.Section(null, null, [.. About.Links.Select(Row)]), papers, foot);
    }

    private static FrameworkElement Row(About.Line line)
    {
        var look = Look.Now;
        var icon = new Border { Width = 20, Child = Theme.Icon(line.Symbol, 15, look.Second) };
        return new RowPress(Ui.Spread(10, Ui.Row(9, icon, Forms.Text(line.Title, lines: 1)), Forms.Text(line.Detail, brush: look.Second, lines: 1), Theme.Icon("arrow.up.right", 11, look.Third)), line.Title, () => Forms.Open(line.Address)) { MinHeight = 36, Padding = new Thickness(14, 7, 14, 7) };
    }
}
