namespace Kite.Core;

/// <summary>What Kite can do, as it is shown to someone new: in the first-run screens
/// and in the guide that runs on the screen.</summary>
public enum Ability { Talk, Text, Work, Tell, Teach, Follow, Approve }

public static class Abilities
{
    public static readonly IReadOnlyList<Ability> All = Enum.GetValues<Ability>();

    public static string RawValue(this Ability a) => a switch
    {
        Ability.Talk => "talk",
        Ability.Text => "text",
        Ability.Work => "work",
        Ability.Tell => "tell",
        Ability.Teach => "teach",
        Ability.Follow => "follow",
        _ => "approve",
    };

    public static Ability? From(string? raw)
    {
        foreach (var a in All) if (a.RawValue() == raw) return a;
        return null;
    }

    public static string Title(this Ability a) => a switch
    {
        Ability.Talk => Say("שואלים ומקבלים תשובה", "Ask and get an answer"),
        Ability.Text => Say("מסמנים טקסט ואומרים מה לעשות", "Select text and say what to do"),
        Ability.Work => Say("נותנים לו עבודה שלמה", "Give it a whole job"),
        Ability.Tell => Say("הוא אומר כשמשהו קורה", "It tells you when something happens"),
        Ability.Teach => Say("מראים לו פעם אחת", "Show it once"),
        Ability.Follow => Say("הוא עובד תוך כדי שמדברים", "It works while you talk"),
        _ => Say("ההחלטה נשארת אצלך", "The decision stays yours"),
    };

    public static string Line(this Ability a) => a switch
    {
        Ability.Talk => Say("פשוט מדברים. ואפשר לכתוב, בלחיצה על הסמל ליד השעון:", "Just talk. Or write, with a click on the icon by the clock:") + $" \u2066{new AppSettings().Shortcut(ShortcutAction.Write).Title}\u2069",
        Ability.Text => Say("הטקסט החדש נכנס במקום הישן. אפשר גם לתקן, לסכם או לתרגם.", "The new text replaces the old one. It can also fix, sum up or translate."),
        Ability.Work => Say("הוא רואה את המסך, לוחץ ומקליד עם סמן משלו.", "It sees the screen, and clicks and types with its own cursor."),
        Ability.Tell => Say("ממשיכים לעבוד, והוא שם לב במקומך.", "Go on working while it keeps an eye on things."),
        Ability.Teach => Say("עושים את זה מולו ואומרים ״סיימתי״. בפעם הבאה הוא עושה לבד.", "Do it while it watches and say “I’m done”. Next time it does it by itself."),
        Ability.Follow => Say("מסבירים לאחרים, והוא מבצע על המסך. בסוף: ״קייט, סיימתי״.", "Explain to others while it does it on the screen. At the end: “Kite, I’m done”."),
        _ => Say("לפני שליחה, תשלום או מחיקה הוא שואל. לעצירה מיידית: Esc פעמיים.", "Before sending, paying or deleting, it asks. To stop it at once: Esc twice."),
    };

    /// <summary>Something to say, word for word.</summary>
    public static string Example(this Ability a) => a switch
    {
        Ability.Talk => Say("כמה זה 18 כפול 23?", "What is 18 times 23?"),
        Ability.Text => Say("תקצר", "Make it shorter"),
        Ability.Work => Say("תהפוך את המיילים למשימות", "Turn these emails into tasks"),
        Ability.Tell => Say("תגיד לי כשההורדה נגמרת", "Tell me when the download is done"),
        Ability.Teach => Say("תראה איך אני מכין דוח", "Watch how I make a report"),
        Ability.Follow => Say("תצייר את מה שאני מסביר", "Draw while I explain"),
        _ => Say("תכתוב לדנה שאני מאחר", "Write to Dana that I’m late"),
    };
}
