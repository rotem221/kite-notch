namespace Kitte.Tests;

using static Fakes;
using static FirstStep.Clarity;

/// <summary>The work starts when there is something to do in the words, not by their
/// number; "wait" at the start of a spoken request ends with the words, not with
/// the clock; and the pause after a step is by what the step does.</summary>
public sealed class FirstStepTests
{
    // Starts when there is something to do

    /// <summary>The words at which a sentence said in one flow starts the work.</summary>
    private static string? Starts(string sentence)
    {
        var u = new UtteranceTracker(quick: true);
        var w = sentence.Words();
        for (var i = 1; i <= w.Length; i++) if (u.Flow(w.Take(i).Joined(" ")) is UtteranceTracker.Step.StartTask(var t)) return t;
        return null;
    }

    [Test] public void ClearWordsStartAtOnce()
    {
        Same(Starts("תפתח את הפתקים ותכתוב פתק חדש עם רשימת קניות"), "תפתח את הפתקים");
        Same(Starts("open the calculator and add five to seven"), "open the calculator");
        Same(Starts("אני רוצה שתפתח לי את ספארי ותחפש מתכון"), "אני רוצה שתפתח לי את ספארי");
        Same(Starts("open the edit form of the second row and save"), "open the edit form of the second");
        Same(Starts("תשנה את הכמות של העגבניות לעשר ותשמור"), "תשנה את הכמות של העגבניות");
        Same(Starts("תפתח את העריכה של המלפפון ותשמור"), "תפתח את העריכה של המלפפון");
    }

    [Test] public void TheWayInDoesNot()
    {
        Same(Starts("אני רוצה שתעשה לי משהו עכשיו"), null);
        Same(Starts("תקשיב רגע אני צריך שתעזור לי עם"), null);
        Same(Starts("אני רוצה שאתה תעשה לי רגע תפתח את המחשבון ותחשב"), "אני רוצה שאתה תעשה לי רגע תפתח את המחשבון");
        Same(Starts("i want you to please just open"), null);
    }

    [Test] public void NeverHeldBackForGood() =>
        Expect(Starts("אני רוצה עכשיו לספר לך על הדוח של אתמול כי הוא לא נראה טוב בכלל") is not null);

    [Test] public void AShortClearRequestStartsAtABreath()
    {
        var u = new UtteranceTracker(quick: true);
        var none = UtteranceTracker.Step.None.It;
        Same(u.Pause("תפתח ספארי"), new UtteranceTracker.Step.StartTask("תפתח ספארי"));
        Same(u.End("תפתח ספארי"), none);
        Same(u.Pause("תפתח לי"), none);
        Same(u.Pause("כן"), none);
        Same(u.Pause("תעצור"), none);
        Same(u.Pause("scroll down"), new UtteranceTracker.Step.StartTask("scroll down"));
        Same(u.End("scroll down"), none);
        Same(u.Pause("תכתוב", minWords: int.MaxValue), none);
    }

    [Test] public void WhatEachWordIs()
    {
        foreach (var t in new[] { "תלחץ על הכפתור", "תגלול למטה", "ותמחק את השורה", "אתה יכול לפתוח את המייל", "send it to dana" }) Same(FirstStep.ClarityOf(t), Clear, t);
        foreach (var t in new[] { "תפתח", "תפתח את", "אני רוצה", "תקשיב", "אתה יכול", "תעשה לי", "תפתח לי בבקשה את" }) Same(FirstStep.ClarityOf(t), Opening, t);
        foreach (var t in new[] { "מה כתוב כאן", "how much is it" }) Same(FirstStep.ClarityOf(t), Unknown, t);
    }

    // Waiting for the rest of the words

    private static async Task<(string Text, double Took)> Run(Func<AgentLoop, FakeDelegate, Task> act)
    {
        var session = new FakeSession([ToolTurn(Call("wait", Obj(("duration", 2)), id: "w")), EndTurn("ok")]);
        var d = new FakeDelegate { Speaking = true };
        var loop = new AgentLoop(session, new FakeScreen(), new FakeInput(), d, new SafetyPolicy(), new AgentOptions());
        var began = DateTime.UtcNow;
        var end = MainActor.Start(() => loop.Run(SpeechIntent.EarlyTask("אני רוצה שתעשה")));
        await act(loop, d);
        await end;
        var texts = session.Inputs.Skip(1).Take(1).SelectMany(i => i.ToolResults).SelectMany(r => r.Content).OfType<ResultContent.Text>().Select(t => t.Value);
        return (texts.Joined("\n"), (DateTime.UtcNow - began).TotalSeconds);
    }

    [Test] public async Task GoesOnWhenThereIsSomethingToDo()
    {
        var (text, took) = await Run(async (loop, d) =>
        {
            await MainActor.Sleep(0.15);
            loop.Note(SpeechIntent.StillSpeaking("אני רוצה שתעשה לי"), said: "אני רוצה שתעשה לי");
            await MainActor.Sleep(0.3);
            loop.Note(SpeechIntent.StillSpeaking("אני רוצה שתעשה לי סדר תפתח את הפתקים"), said: "אני רוצה שתעשה לי סדר תפתח את הפתקים");
            d.Speaking = false;
        });
        Expect(!text.Has("finished speaking"));
        Expect(took > 0.4);
    }

    [Test] public async Task IsToldThatTheSentenceIsOver()
    {
        var (text, took) = await Run(async (loop, d) =>
        {
            await MainActor.Sleep(0.2);
            loop.FinishedSpeaking();
            d.Speaking = false;
        });
        Expect(text.Has("finished speaking"));
        Expect(took < 1.5);
    }

    // Pauses by what the action does

    [Test] public void OnlyWhatOpensNothingIsShort()
    {
        static double Idle(string name, JSONValue input) => ScreenSettling.Work(ComputerAction.Parse(name, input)).Idle;
        foreach (var s in new[] { "Tab", "Left", "Escape", "BackSpace", "Delete", "Page_Down", "shift+Down" }) Same(Idle("key", Obj(("text", s))), 0.3, s);
        foreach (var s in new[] { "Return", "ctrl+t", "ctrl+v", "ctrl+shift+a", "space" }) Same(Idle("key", Obj(("text", s))), 0.6, s);
        Same(Idle("left_click", Obj(("coordinate", [1, 1]))), 0.6);
    }

    /// <summary>"All of them except…": what limits the request is still being said.</summary>
    [Test] public void ALimitIsWaitedFor()
    {
        foreach (var t in new[] { "תמחק את כל הקבצים חוץ", "delete all the files except", "תשלח לדני את הדוח אבל", "תקנה את הכרטיס הזה רק", "send the report to Dan but", "תמחק את הקובץ הזה אם" })
        {
            Expect(!FirstStep.Ready(t, next: null), t);
            Expect(FirstStep.ClarityOf(t) != Clear, t);
        }
        Expect(!FirstStep.Ready("תמחק את כל הקבצים", next: "חוץ"));
        Expect(!FirstStep.Ready("delete all the files", next: "unless"));
        Expect(VoiceCommands.MayTurn("חוץ מהראשון") && VoiceCommands.MayTurn("only if it is cheap"));
        Expect(FirstStep.Ready("תמחק את כל הקבצים חוץ מהקובץ הראשון", next: null));
    }

    [Test] public void TheSameRequestSaidAgain()
    {
        Expect(SpeechIntent.IsAgain("תפתח את הפתקים", "נו תפתח את הפתקים"));
        Expect(!SpeechIntent.IsAgain("תפתח את זה", "תסגור את זה"));
        Expect(!SpeechIntent.IsAgain("דנה תביאי לי מים", "יוסי מתי הפגישה"));
    }

    // Letter keys (Core/LetterKeys.cs)

    private const nint English = 1, Hebrew = 2, German = 3, French = 4;

    /// <summary>Four made-up keyboards, with the keys the tests ask about.</summary>
    private static string Writes(nint layout, ushort key, bool shift) => (layout, key) switch
    {
        (Hebrew, >= 0x41 and <= 0x5A) => shift ? ((char)key).ToString() : key switch { 0x52 => "ר", 0x41 => "ש", _ => "ק" },
        (Hebrew, 0xBF) => shift ? "?" : ".",
        (_, >= 0x41 and <= 0x5A) => ((char)(shift ? key : key + 32)).ToString(),
        (French, 0x31) => shift ? "1" : "&",
        (German, 0x37) => shift ? "/" : "7",
        (German, 0xBF) => shift ? "'" : "#",
        (_, >= 0x30 and <= 0x39) => shift ? "!@#$%^&*("[Math.Max(0, key - 0x31)].ToString() : ((char)key).ToString(),
        (English, 0xBF) => shift ? "?" : "/",
        _ => "",
    };
    private static (ushort, bool)? Find(nint layout, char sign) => (layout, sign) switch { (German, '/') => (0x37, true), (French, '1') => (0x31, true), _ => null };
    private static LetterKeys.Way Way(string key, nint now, params nint[] all) => LetterKeys.For(KeyMapping.Parse(key), now, all, Writes, Find);

    /// <summary>"r" with a Hebrew keyboard: the window goes over to the user's English one.</summary>
    [Test] public void ALetterIsTakenToAKeyboardThatHasIt()
    {
        Same(Way("r", Hebrew, Hebrew, English), new LetterKeys.Way.InLayout(English));
        Same(Way("/", Hebrew, Hebrew, German, English), new LetterKeys.Way.InLayout(English));
        Same<LetterKeys.Way>(Way("r", English, English, Hebrew), LetterKeys.Way.AsItIs.It);
        // What comes out right anyway changes nothing.
        foreach (var k in new[] { "1", "shift+r", "?" }) Same<LetterKeys.Way>(Way(k, Hebrew, Hebrew, English), LetterKeys.Way.AsItIs.It, k);
    }

    [Test] public void ShortcutsAndNamedKeysStayAsTheyAre()
    {
        foreach (var k in new[] { "ctrl+r", "ctrl+shift+t", "alt+a", "return", "space", "left", "f5", "shift" })
            Same<LetterKeys.Way>(Way(k, Hebrew, Hebrew, English), LetterKeys.Way.AsItIs.It, k);
    }

    /// <summary>No keyboard is ever added: without an English one the key goes as it did.</summary>
    [Test] public void NothingIsAddedToTheUsersKeyboards()
    {
        Same<LetterKeys.Way>(Way("r", Hebrew, Hebrew), LetterKeys.Way.AsItIs.It);
        // A console does not tell its keyboard.
        Same<LetterKeys.Way>(Way("r", 0, Hebrew, English), LetterKeys.Way.AsItIs.It);
    }

    [Test] public void ASignIsFoundWhereTheKeyboardHasIt()
    {
        Same(Way("/", German, German, English), new LetterKeys.Way.OnKey(0x37, true));
        // A digit stays its own key: a game would get Shift with it.
        Same<LetterKeys.Way>(Way("1", French, French, English), LetterKeys.Way.AsItIs.It);
    }
}
