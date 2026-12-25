namespace Kitte.Tests;

public sealed class AddresseeTests
{
    private readonly AddressContext idle = new();
    private readonly AddressContext engaged = new(engaged: true);
    private readonly AddressContext afterTask = new(engaged: true, afterTask: true);

    private static void IsFor(string text, AddressContext c) => Same(Addressee.Decide(text, c), new AddressVerdict.Addressed(text), text);
    private static void IsIgnored(string text, AddressContext c, string note) => Expect(Addressee.Decide(text, c) is AddressVerdict.Ignore, $"{note}: {text}");
    private static bool Addressed(string text, AddressContext c) => Addressee.Decide(text, c) is AddressVerdict.Addressed;

    [Test] public void WakeWordOpensAndIsRemoved()
    {
        Same(Addressee.AfterWakeWord("קייט תפתח את הפתקים"), "תפתח את הפתקים");
        Same(Addressee.AfterWakeWord("היי קייט, מה כתוב פה"), "מה כתוב פה");
        Same(Addressee.AfterWakeWord("Hey Kitte open Edge"), "open edge");
        Same(Addressee.AfterWakeWord("קייט"), "");
        Same(Addressee.AfterWakeWord("היי קייט מה השעה"), "מה השעה");
        Same(Addressee.AfterWakeWord("כעת מה השעה"), "מה השעה"); // how Hebrew hears "קייט"
        Same(Addressee.AfterWakeWord("תפתח את הפתקים"), null);
        Same(Addressee.Decide("קייט", idle), new AddressVerdict.Addressed(""));
    }

    [Test] public void ClearComputerRequestsCountWithoutTheName()
    {
        IsFor("תפתח את הכרום", idle);
        IsFor("מה כתוב פה על המסך", idle);
        IsFor("אתה שומע אותי?", idle);
        IsFor("open the settings window", idle);
    }

    /// <summary>The names that things have on Windows.</summary>
    [Test] public void WindowsOwnNamesAreThingsOnTheScreen()
    {
        foreach (var x in new[] { "פנקס הרשימות", "פנקס רשימות", "סייר הקבצים", "אקספלורר", "אדג'", "סל המיחזור", "שורת המשימות", "תפריט התחל", "מנהל המשימות", "צייר", "הצייר", "אאוטלוק", "ההגדרות", "File Explorer", "Notepad" })
            Same(Addressee.Score($"תפתח לי את {x} עכשיו"), Addressee.Score("תפתח לי את הכרום עכשיו"), x);
        foreach (var x in new[] { "notepad", "file explorer", "edge", "the recycle bin", "the start menu", "task manager", "paint", "the taskbar", "settings" })
            Same(Addressee.Score($"open {x} for me"), Addressee.Score("open chrome for me"), x);
        Expect(Addressee.Score("תמחק את מה שבסל המיחזור") > Addressee.Score("תמחק את מה שהוא אמר"));
        // "Draw a cat" speaks of a cat, not of the program Paint.
        Same(Addressee.Score("צייר לי חתול יפה"), Addressee.Score("סמן לי חתול יפה"));
    }

    [Test] public void TalkToOthersIsIgnored()
    {
        IsIgnored("כן אני אחזור אליך עוד מעט", idle, "call talk not ignored");
        IsIgnored("מה אתה אוכל היום בערב", idle, "chat not ignored");
        IsIgnored("אממ", engaged, "filler not ignored");
        IsIgnored("אני בשיחה רגע", engaged, "call phrase not ignored");
    }

    [Test] public void HalfClearRequestAsksFirst() =>
        // An imperative with nothing on the screen named.
        Same(Addressee.Decide("תבדוק מתי זה מתחיל", idle), new AddressVerdict.Maybe("תבדוק מתי זה מתחיל"));

    [Test] public void InAConversationEverythingCounts()
    {
        IsFor("ועכשיו את השני", engaged);
        Same(Addressee.Decide("תודה", engaged), AddressVerdict.EndConversation.It);
        Same(Addressee.Decide("זהו", engaged), AddressVerdict.EndConversation.It);
    }

    [Test] public void RoomTalkDuringAConversationIsNotAnInstruction()
    {
        IsIgnored("לא נראה לי שיש ברירה", engaged, "room talk acted on");
        IsIgnored("אני לא יודע רק האח שלי עם הכלב שלו אומר הוא בגינה", engaged, "room talk acted on");
        IsFor("תגדיל את זה", engaged);
        IsFor("ועכשיו תפתח את השני", engaged);
    }

    /// <summary>A recognizer may write "\u200Fתפתחי את המחשבון": still a clear request, no name needed.</summary>
    [Test] public void DirectionMarksFromSpeechAreIgnored() => IsFor("\u200Fתפתחי את המחשבון", new AddressContext());

    /// <summary>Natural requests that no rule names one by one: the form of the verb,
    /// "לי", and things on a computer carry them.</summary>
    [Test] public void UnlistedRequestsAreUnderstood()
    {
        foreach (var t in new[] { "תארגני לי את הקבצים בתיקייה", "תצייר סמיילי באמצע המסך", "תציג על המסך את התשובה", "אני רוצה שתפתח לי את היומן", "תשמיע לי שיר בספוטיפיי" }) IsFor(t, idle);
        // An unlisted verb with nothing else: asks, does not act on its own.
        Same(Addressee.Decide("תזמין לי מונית", idle), new AddressVerdict.Maybe("תזמין לי מונית"));
        // Once in a conversation, the same form is enough.
        IsFor("ועכשיו תכווץ אותו", engaged);
    }

    [Test] public void RoomTalkWithTheSameLettersIsNot()
    {
        foreach (var t in new[] { "תמיד אמרתי לך שזה יקר", "תודה רבה על הארוחה", "תביא לי את המים", "אני רוצה ללכת לישון", "תמונה יפה יצאה לך", "תגיד לו שאני מגיע" })
            IsIgnored(t, idle, "room talk acted on");
    }

    /// <summary>While a task runs, a longer sentence from the room must not slip into it.</summary>
    [Test] public void LongRoomSentencesDoNotCorrectARunningTask()
    {
        foreach (var t in new[] { "הוא אמר שהמסך שלו נשבר אתמול", "אני חושב שהחלון בסלון פתוח" }) IsIgnored(t, engaged, "slipped in");
        IsFor("לא, תפתח את הקובץ השני", engaged);
        IsFor("תעשה אותו יותר גדול בבקשה", engaged);
    }

    /// <summary>Talk to another app must not slip into a running task.</summary>
    [Test] public void ShortTalkToOthersDoesNotSlipIntoATask()
    {
        foreach (var t in new[] { "תגיד חולצה של", "אתה יכול", "כן נכון" }) IsIgnored(t, engaged, "slipped in");
        foreach (var t in new[] { "לא, ההוא", "דווקא השני", "יותר גדול" }) IsFor(t, engaged);
    }

    /// <summary>A stray word from the room must not cancel an approval.</summary>
    [Test] public void StrayWordsDoNotSettleAnApproval()
    {
        var approving = new AddressContext(engaged: true, awaitingAnswer: true, awaitingYesNo: true);
        foreach (var t in new[] { "אין", "רגע אני בטלפון", "מה נשמע אצלך" }) IsIgnored(t, approving, "settled by");
        foreach (var t in new[] { "כן", "לא", "עצור" }) IsFor(t, approving);
    }

    [Test] public void HearingCheckIsAnsweredAtOnce() => IsFor("\u200Fשומע אותי", new AddressContext());

    [Test] public void DuringACallItAsksInsteadOfActing()
    {
        var call = new AddressContext(inCall: true);
        // A clear request asks "for me?"; call talk is ignored; nothing runs on its own.
        Same(Addressee.Decide("תפתח את הכרום", call), new AddressVerdict.Maybe("תפתח את הכרום"));
        IsIgnored("כן אני שומע אותך מה שלומך", call, "call talk acted on");
        IsIgnored("נדבר על זה מחר בבוקר", call, "call talk acted on");
        Same(Addressee.Decide("קייט תפתח את הכרום", call), new AddressVerdict.Addressed("תפתח את הכרום"));
        IsFor("כן", new AddressContext(inCall: true, awaitingAnswer: true));
    }

    [Test] public void AppNamesHelp()
    {
        Expect(Addressee.Score("תפעיל את spotify", ["spotify"]) > Addressee.Score("תפעיל את זה"));
        Expect(Addressed("תפעיל את spotify", new AddressContext(appNames: ["spotify"])), "app request not addressed");
    }

    // An answer, or work

    [Test] public void QuestionsGetAnAnswer()
    {
        foreach (var t in new[] { "מה מזג האוויר מחר", "כמה זה 9 כפול 6?", "תסביר לי מה כתוב פה", "\u200Fאיך מגיעים לתל אביב" }) Expect(SpeechIntent.WantsAnswer(t), t);
    }

    [Test] public void WorkOrdersEndQuietly()
    {
        foreach (var t in new[] { "תפתח את המחשבון", "תשלח לדני הודעה שאני מאחר", "תסגור את כל החלונות" }) Expect(!SpeechIntent.WantsAnswer(t), t);
    }

    // Long requests in the middle of a conversation, and talk to people in the room

    [Test] public void RequestsAreHeard()
    {
        foreach (var t in new[]
        {
            "תשמע אני רוצה בבקשה שתיכנס לאינטרנט ובעצם תבדוק לי אילו מסלולי הליכה יש בצפון",
            "לך רגע לעשות מחקר באינטרנט איך אנחנו אופים לחם שיהיה פריך מבחוץ",
            "יופי עכשיו אני רוצה בעצם שתחפש לי מידע הדוד מחר טס לחופשה ביוון",
            "אני אשמח שתחפש",
            "טוב אז ככה מה שאני צריך זה לבדוק לי כמה עולה כרטיס רכבת לחיפה ביום ראשון",
        }) Expect(Addressed(t, engaged), t);
    }

    [Test] public void RoomTalkIsNot()
    {
        foreach (var t in new[]
        {
            "נועה נועה תראי של יואב תראי מה שרון תסתכלי היא מראה לך איך היא מציירת את הבית",
            "אני אמרתי היא לא בכיוון שלהם אין מה לעשות אי אפשר לסיים עד הבוקר תראה איזה גשם",
            "היה לנו טיול ממש נחמד בשבת ליד האגם והמים היו קרים",
        }) Expect(!Addressed(t, engaged), t);
    }

    /// <summary>"שומע, אני רוצה שתגלול למטה" right after a task (heard as "תגיד לו למטה") was ignored.</summary>
    [Test] public void ScrollFollowUps()
    {
        foreach (var t in new[] { "שומע אני רוצה שתגיד לו למטה", "שומע אני רוצה שתגלול למטה", "תגלול למטה", "שומע תעלה למעלה" }) Expect(Addressed(t, afterTask), t);
    }

    /// <summary>Apps where speech is dictated to a person or to another AI, by the names of their programs.</summary>
    [Test] public void ChatAppsAreKnown()
    {
        foreach (var a in new[] { "claude.exe", "chatgpt.exe", "whatsapp.exe", "whatsapp.root.exe", "ms-teams.exe", "slack.exe", "telegram.exe", "Discord.exe" }) Expect(Addressee.IsChatApp(a), a);
        foreach (var a in new[] { "winword.exe", "chrome.exe", "explorer.exe", null }) Expect(!Addressee.IsChatApp(a), a);
    }
}
