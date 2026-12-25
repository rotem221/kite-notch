using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Kitte.App;

/// <summary>What Kitte is and whose it is, in the words the settings page and the menu share.</summary>
public static class About
{
    // (The Mac's page names a person and a site. Nothing here does.)
    public static string Made => Say("נוצר באהבה, מתוך צורך אמיתי.", "Made with love, out of a real need.");
    public static string Shared => Say("קוד פתוח, לשימוש של כולם.", "Open source, for everyone.");
    public static string Legal => Say("© 2026 יוצרי Kitte. רישיון GPL-3.0, בלי אחריות. פרויקט עצמאי, לא של Anthropic,\u200F OpenAI או Microsoft.", "© 2026 the Kitte authors. GPL-3.0, without warranty. An independent project, not of Anthropic, OpenAI or Microsoft.");

    /// <summary>Where the code is published ("owner/name" on GitHub), and Kitte's site: written
    /// into the program when it is built, or empty.</summary>
    public static string Repository { get; } = Written("KitteRepository");
    public static string Site { get; } = Written("KitteSite");

    private static string Written(string name) =>
        (typeof(About).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == name)?.Value ?? "").Trim().TrimEnd('/');

    /// <summary>The licence and the notices travel beside the program; the rest is shown only
    /// when there is a place for it.</summary>
    public static IReadOnlyList<(string Title, string Address)> Papers
    {
        get
        {
            var all = new List<(string, string)>
            {
                (Say("רישיון", "License"), Beside("LICENSE.txt") ?? "https://www.gnu.org/licenses/gpl-3.0.html"),
            };
            if (Beside("CREDITS.txt") is { } credits) all.Add((Say("קרדיטים", "Credits"), credits));
            if (Repository.Length > 0) all.Add((Say("הקוד", "Code"), "https://github.com/" + Repository));
            if (Site.Length > 0)
            {
                var page = (Site.Starts("https://") ? Site : "https://" + Site) + "/" + Say("he/", "");
                all.Add((Say("תנאי שימוש", "Terms"), page + "terms.html"));
                all.Add((Say("פרטיות", "Privacy"), page + "privacy.html"));
            }
            return all;
        }
    }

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
        var picture = KitteScene.Icon(88);
        picture.HorizontalAlignment = HorizontalAlignment.Center;
        var words = Ui.Column(4, Forms.Text(About.Made, Forms.Title3, weight: FontWeights.Medium).Centered(), Forms.Text(About.Shared, Forms.Title3, look.Second).Centered());
        var papers = Ui.Row(18, [.. About.Papers.Select(p => Forms.Link(p.Title, p.Address))]);
        papers.HorizontalAlignment = HorizontalAlignment.Center;
        var whole = Ui.Column(0,
            picture,
            Forms.Text("Kitte", 26, weight: FontWeights.Bold).Centered().Above(12),
            Forms.Text(Say($"גרסה {Updater.Shared.Version}", $"Version {Updater.Shared.Version}"), brush: look.Second).Centered().Above(2),
            words.Above(26),
            Forms.Text(About.Legal, Forms.Callout, look.Second).Centered().Above(34),
            papers.Above(10));
        whole.VerticalAlignment = VerticalAlignment.Center;
        whole.Margin = new Thickness(32, 0, 32, 32);
        Child = whole;
    }
}
