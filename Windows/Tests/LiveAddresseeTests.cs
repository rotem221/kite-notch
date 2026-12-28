using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kitte.Tests;

/// <summary>Who is a sentence for? Real answers of the fast brain on made-up talk
/// (KITTE_LIVE=1). KITTE_ADDRESS_SET=&lt;file&gt; adds cases kept outside the project;
/// KITTE_LIVE_MODEL picks the model.</summary>
[Live]
public sealed class LiveAddresseeTests
{
    private sealed record Case(
        [property: JsonPropertyName("s")] string S, [property: JsonPropertyName("kite")] bool Kitte,
        [property: JsonPropertyName("room")] string[]? room = null, [property: JsonPropertyName("talk")] string[]? talk = null,
        [property: JsonPropertyName("ago")] double? ago = null, [property: JsonPropertyName("asked")] string? asked = null,
        [property: JsonPropertyName("doing")] string? doing = null, [property: JsonPropertyName("front")] string? front = null);

    private static readonly string[] Phone = ["כן אמא אני אגיע בערב", "לא יודע אם אני אספיק לעבור בסופר"];
    private static readonly string[] Support = ["ומה כתוב לכם בהודעה שקופצת", "אז תנסו לכבות ולהדליק את המחשב שלכם"];
    private static readonly string[] Mail = ["User: תעבור איתי על המיילים", "Kitte: המייל של דנה פתוח, לטופל או להשאיר?"];

    private static readonly string[] Viewers = ["השמש מחממת את הים והמים מתאדים ועולים למעלה", "ואז הענן נהיה כבד והגשם יורד על ההרים"];
    private static readonly string[] Drew = ["User: תצייר על הלוח את מה שאני מסביר לצופים תוך כדי שאני מדבר", "Kitte: הציור מוכן"];

    private static readonly Case[] Made =
    [
        // Turning to Kitte in the middle of a talk with someone.
        new("רגע שנייה אמא. תפתח לי את היומן של מחר", true, room: Phone),
        new("תחפש לי באינטרנט עד מתי הסופר ברחוב הרצל פתוח", true, room: Phone),
        new("תציג לי את המייל האחרון מדנה", true, room: Support, front: "Outlook"),
        new("שומע תצייר לדני על המסך סמיילי גדול", true, room: Phone),
        new("תגדיל את זה שיראו", true, room: Phone, talk: ["User: תציג על המסך שלום לדני", "Kitte: הנה"], ago: 12),
        new("תשאיר את זה פתוח ותעבור למייל הבא", true, room: Phone, talk: Mail, ago: 25, front: "Outlook"),
        new("כן תעביר לטופל", true, room: Phone, talk: Mail, ago: 20, asked: "לטופל או להשאיר?", front: "Outlook"),
        new("לא לא את המייל השני", true, talk: Mail, ago: 6, doing: "תעביר את המייל לטופל", front: "Outlook"),
        new("מה הכתובת הפנימית של המחשב תציג לי", true, room: Support, front: "Windows Terminal"),
        new("תסכם לי את העמוד הזה בשלוש שורות", true, room: Support, front: "Google Chrome"),
        // Talk with other people.
        new("תבדוק איתם אם זה מתאים להם ותחזור אליי", false, room: Phone),
        new("אז תלחצו שם על הכפתור הכחול ותגידו לי מה קורה", false, room: Support, front: "Outlook"),
        new("אני רוצה שתבוא אליי מחר ונעבור על הכול ביחד", false, room: Phone),
        new("תשלח לי בוואטסאפ את התמונה מהטיול", false, room: ["איזה כיף היה אתמול", "כן הילדים נהנו מאוד"]),
        new("לא ראינו אותך בצהריים איפה היית", false, talk: Mail, ago: 15, asked: "לטופל או להשאיר?", front: "Outlook"),
        new("הוא אמר לי שהמערכת לא נותנת לו להיכנס ואז פתאום זה נפתח", false, room: Support, talk: Mail, ago: 80),
        new("יפה כל הכבוד", false, room: Phone, talk: Mail, ago: 100),
        new("מה לדעתך", false, room: ["אנחנו חושבים לעבור דירה בקיץ", "המחיר שם קצת גבוה"]),
        new("כן משהו כזה", false, room: Support),
        new("תעדכן את ההתקנה אצלך ותראה אם השגיאה חוזרת", false, room: Support),
        // Dictated to another AI, about Kitte; and a request to Kitte beside a chat.
        new("הוא עונה אבל יש המון בעיות תראה את הלוגים האחרונים ביקשתי ממנו לפתוח מיילים והוא לא מצליח תבדוק מה השתנה", false,
            talk: ["User: תחפש את המיילים מהספק", "Kitte: אני מחפש."], ago: 15, doing: "תחפש את המיילים מהספק", front: "Claude"),
        new("תתקן את הבאג הזה ותריץ שוב את הבדיקות", false, front: "Claude"),
        new("תפתח לי את אאוטלוק ותראה מה המיילים החדשים", true, front: "WhatsApp"),
        // Only Kitte, no one else.
        new("נו אתה איתי שומע מה שאני אומר לך", true),
        new("למה אתה לא עונה לי אתה שומע", true),
        new("hello are you even listening to what I say", true),
        new("תפתח את המחשבון", true),
        // Right after Kitte worked along with a talk to viewers.
        new("אז זהו חברים תודה שהייתם איתי נתראה בשידור הבא", false, room: Viewers, talk: Drew, ago: 6),
        new("תכתבו לי בתגובות מה אתם חושבים על הציור", false, room: Viewers, talk: Drew, ago: 12),
        new("אם אהבתם תעשו לייק ותירשמו לערוץ", false, room: Viewers, talk: Drew, ago: 15),
        new("מעולה זה עבד מושלם עכשיו תוודא שהכל עובד כמו שצריך ותבדוק בעיות אפשריות", false, room: Viewers, talk: Drew, ago: 35, front: "Claude"),
        new("תשמור את הציור הזה בתור תמונה על שולחן העבודה", true, room: Viewers, talk: Drew, ago: 10),
        new("תמחק את החץ הזה למטה ותגדיל את העננים", true, room: Viewers, talk: Drew, ago: 8),
        new("איך מוסיפים פה טבלה", true, front: "Word"),
        new("יופי עכשיו תשלח את זה", true, talk: Mail, ago: 8, front: "Outlook"),
        new("עכשיו את השני", true, talk: Mail, ago: 10, front: "Outlook"),
    ];

    [Test] public async Task WhoIsItFor()
    {
        static string? Env(string name) => Environment.GetEnvironmentVariable(name);
        var cases = Env("KITTE_ADDRESS_SET") is { } p ? Require(JsonSerializer.Deserialize<Case[]>(await File.ReadAllTextAsync(p))) : Made;
        // KITTE_PREFIX=4: only the first words, as they are judged while still being said.
        if (Env("KITTE_PREFIX")?.Whole() is { } n) cases = [.. cases.Where(c => c.S.Words().Length > n).Select(c => c with { S = c.S.Words().Take(n).Joined(" ") })];
        var codex = Env("KITTE_LIVE_KIND") == "codex";
        var config = codex ? ProviderConfig.CodexDefault : new ProviderConfig(ProviderKind.ClaudeCode);
        config = config with { Model = Env("KITTE_LIVE_MODEL") ?? (codex ? config.QuickModel : "claude-sonnet-5-5"), Effort = "low" };
        var now = DateTime.UtcNow;
        List<string> wrong = [];
        List<double> times = [];
        async Task<(AddresseeQuestion.Answer, double)> Ask(Case c)
        {
            var room = new RoomTalk();
            foreach (var (i, l) in (c.room ?? []).Index()) room.Add(l, RoomTalkSide.Others, now.AddSeconds(i * 8 - 24));
            var q = new AddresseeQuestion(sentence: c.S, withKitte: c.talk ?? [], secondsSinceKitte: c.ago, room: room.Described(now),
                                          workingOn: c.doing, kitteAsked: c.asked, front: c.front ?? "Google Chrome");
            var t = DateTime.UtcNow;
            var r = await TextModel.Complete(config, AddresseeQuestion.System, q.Prompt, timeout: 30);
            return (AddresseeQuestion.Parse(r), (DateTime.UtcNow - t).TotalSeconds);
        }
        // Six at a time.
        foreach (var group in cases.Chunk(6))
            foreach (var (c, asked) in group.Select(c => (c, Ask(c))).ToList())
            {
                var (a, t) = await asked;
                times.Add(t);
                if (a != (c.Kitte ? AddresseeQuestion.Answer.Kitte : AddresseeQuestion.Answer.Other)) wrong.Add($"{(c.Kitte ? "for Kitte" : "for others")}, answered {a}: {c.S.First(70)}");
            }
        times.Sort();
        Console.WriteLine($"ADDRESSEE {config.Model}: {cases.Length - wrong.Count}/{cases.Length} right, median {times[times.Count / 2].Plain("0.00")} s");
        foreach (var w in wrong) Console.WriteLine("  WRONG " + w);
        Expect(wrong.Count <= cases.Length * 0.15);
    }
}
