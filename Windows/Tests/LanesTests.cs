namespace Kitte.Tests;

/// <summary>Only on Windows: several recognisers of the same sound, in turn.</summary>
public class LanesTests
{
    private static LaneHearing Lane(double upto, params (string text, double end)[] words) =>
        new(words.Select(w => new HeardWord(w.text, w.end, w.end)).ToValueList(), upto);

    [Test]
    public void PiecesBecomeWords()
    {
        var words = Lanes.Words([" תפ", "תח", " את", " הט", "קסט"], [1.0f, 1.2f, 1.4f, 1.6f, 1.8f], lead: 0.32);
        Same(Lanes.Text(words), "תפתח את הטקסט");
        Expect(Math.Abs(words[0].Start - 0.68) < 1e-6 && Math.Abs(words[0].End - 0.88) < 1e-6);
        // The first piece begins a word whether it says so or not, and a lone space is none.
        Same(Lanes.Text(Lanes.Words(["OP", "EN", "\u2581", "\u2581IT"], [0f, 0.1f, 0.2f, 0.3f], 0)), "OPEN IT");
        // A word before the sound itself: at its beginning.
        Same(Lanes.Words([" א"], [0.1f], lead: 0.96)[0].Start, 0.0);
        Expect(Lanes.Words([], [], 0).IsEmpty);
    }

    [Test]
    public void AWordThatMayBeCutIsLeftOut()
    {
        var lane = Lane(1.28, ("תסכם", 0.6), ("את", 0.8), ("המ", 1.2));
        Same(Lanes.Text(Lanes.Whole(lane, voice: 1.3)), "תסכם את");
        // The voice had stopped before: the word is whole.
        Same(Lanes.Text(Lanes.Whole(lane, voice: 1.1)), "תסכם את המ");
        // It ended long enough before the end of the sound.
        Same(Lanes.Text(Lanes.Whole(Lane(1.6, ("תסכם", 0.6), ("את", 1.3)), voice: 1.7)), "תסכם את");
    }

    [Test]
    public void ThePartialFollowsTheLaneThatHeardMost()
    {
        var partial = new LanePartial();
        Expect(!partial.Next(Lane(0.32), voice: 0.4));
        Expect(partial.Next(Lane(0.96, ("תפתח", 0.6), ("את", 0.9)), voice: 1.0));
        Same(partial.Text, "תפתח");
        Expect(partial.Next(Lane(1.28, ("תפתח", 0.6), ("את", 0.9), ("חי", 1.25)), voice: 1.3));
        Same(partial.Text, "תפתח את");
        // The same words again are nothing new.
        Expect(!partial.Next(Lane(1.6, ("תפתח", 0.6), ("את", 0.9), ("חירום", 1.5)), voice: 1.62));
        // The voice ended at 1.62; this lane heard past it.
        Expect(partial.Next(Lane(1.92, ("תפתח", 0.6), ("את", 0.9), ("חירום", 1.5)), voice: 1.62));
        Same(partial.Text, "תפתח את חירום");
        // Later lanes that spell it otherwise do not look like more talk…
        Expect(!partial.Next(Lane(2.24, ("תפתח", 0.6), ("את", 0.9), ("כרום", 1.5)), voice: 1.62));
        Same(partial.Text, "תפתח את חירום");
        // …more words do, and so does a voice that goes on.
        Expect(partial.Next(Lane(2.56, ("תפתח", 0.6), ("את", 0.9), ("כרום", 1.5), ("עכשיו", 1.7)), voice: 1.62));
        Expect(partial.Next(Lane(2.88, ("תפתח", 0.6), ("את", 0.9), ("חירום", 1.5), ("עכשיו", 1.7)), voice: 2.9));
    }

    [Test]
    public void ACutLastWordIsPutRight()
    {
        var partial = new LanePartial();
        Expect(partial.Next(Lane(2.2, ("תפתח", 0.6), ("את", 0.9), ("המחשב", 1.9)), voice: 1.9));
        Expect(partial.Next(Lane(2.5, ("תפתח", 0.6), ("את", 0.9), ("המחשבון", 2.0)), voice: 1.9));
        Same(partial.Text, "תפתח את המחשבון");
        // Never the other way.
        Expect(!partial.Next(Lane(2.8, ("תפתח", 0.6), ("את", 0.9), ("המחשב", 2.0)), voice: 1.9));
        Same(partial.Text, "תפתח את המחשבון");
        // The voice fades: a lane that heard hardly more than it may have cut the word.
        Same(Lanes.Text(Lanes.Whole(Lane(2.0, ("את", 0.9), ("המחשב", 1.9)), voice: 1.92)), "את");
    }

    [Test]
    public void AWordOnTheScreenDoesNotChangeBackAndForth()
    {
        var one = Lane(2.0, ("קיץ,", 0.5), ("תפתח", 1.0), ("את", 1.4), ("חירום", 1.9));
        var two = Lane(1.7, ("קייט", 0.5), ("תפתח", 1.0), ("את", 1.4));
        var three = Lane(1.4, ("קייט,", 0.5), ("תפתח", 1.0));
        // Most lanes spell it so, also when the one that heard most does not.
        Same(Lanes.Text(Lanes.Voted(one.Words, [two.Words, three.Words], ValueList<HeardWord>.Empty)), "קייט תפתח את חירום");
        // As it was shown, with its comma.
        Same(Lanes.Text(Lanes.Voted(one.Words, [two.Words, three.Words], three.Words)), "קייט, תפתח את חירום");
        // Divided: what is shown stays.
        Same(Lanes.Text(Lanes.Voted(one.Words, [two.Words], two.Words)), "קייט תפתח את חירום");
        Same(Lanes.Text(Lanes.Voted(two.Words, [one.Words], one.Words)), "קיץ, תפתח את");
        // …unless one of the two is a name Kitte knows. Never against most lanes.
        Same(Lanes.Text(Lanes.Voted(two.Words, [one.Words], one.Words, Lanes.Names(["קייט", "לוח שנה"]))), "קייט תפתח את");
        Same(Lanes.Text(Lanes.Voted(two.Words, [one.Words, one.Words], one.Words, Lanes.Names(["קייט"]))), "קיץ, תפתח את");
        // A last word that another lane has cut has no say.
        var cut = Lane(1.2, ("קייט", 0.5), ("תפ", 1.0));
        Same(Lanes.Text(Lanes.Voted(two.Words, [cut.Words, cut.Words], ValueList<HeardWord>.Empty)), "קייט תפתח את");
        Same(Lanes.Beside(["a", "b", "c"], ["a", "x", "c"]), [0, 1, 2]);
        Same(Lanes.Beside(["a", "c"], ["a", "b", "c"]), [0, 2]);
        Same(Lanes.Beside(["b", "c"], ["c"]), [-1, 0]);
        Same(Lanes.Beside([], ["c"]), []);
    }

    [Test]
    public void LongTalkIsCutWhereTheUserTookABreath()
    {
        ValueList<HeardWord> words = [new("א", 17, 17.6), new("ב", 17.9, 18), new("ג", 18.9, 19), new("ד", 19.2, 19.4)];
        var (count, at) = Lanes.Cut(words, 19.8);
        Same(count, 2);
        Expect(Math.Abs(at - 18.45) < 1e-6);
        // Nothing but a pause that is too long ago: after the last word.
        Same(Lanes.Cut([new("א", 1, 1.2), new("ב", 15, 19.7)], 19.8).Words, 2);
        // A pause right now.
        Same(Lanes.Cut(words, 20.4).Words, 2);
        Same(Lanes.Cut([new("א", 19, 19.1), new("ב", 19.3, 19.4)], 20.4).Words, 2);
        Same(Lanes.Cut([], 5), (0, 5.0));
    }

    [Test]
    public void NothingIsTakenBackToSilence()
    {
        var partial = new LanePartial();
        Expect(partial.Next(Lane(0.96, ("עצור", 0.5)), voice: 1.0));
        Expect(!partial.Next(Lane(1.28, ("עצו", 1.2)), voice: 1.3));
        Same(partial.Text, "עצור");
    }

    [Test]
    public void OneLanesSlipDoesNotWin()
    {
        string[] texts = ["לסכם לי את המסמך", "תסכם לי את המסמך", "תסכם לי את המסמך", "תסכם לי את המסך"];
        Same(texts[Lanes.Agreed(texts)], "תסכם לי את המסמך");
        // The one in the middle, when all differ.
        texts = ["תכתוב מה ילד ענה שאני מאחר", "לכתוב מה הילד הנע שאני מאחר", "תכתוב מה הילד ענה שאני מאחר"];
        Same(texts[Lanes.Agreed(texts)], "תכתוב מה הילד ענה שאני מאחר");
        // A full stop is no difference; a word only one of them heard in a noise is not said.
        Same(Lanes.Agreed(["עצור.", "עצור", "עצור", "אצור"]), 2);
        Same(Lanes.Agreed(["", "כן", "", ""]), 3);
        // Two that do not agree: the longer one.
        Same(Lanes.Agreed(["תפתח את", "תפתח"]), 0);
        Same(Lanes.Agreed(["קייט"]), 0);
    }

    [Test]
    public void DistanceCountsWords()
    {
        Same(Lanes.Distance(["a", "b", "c"], ["a", "c"]), 1);
        Same(Lanes.Distance(["a", "b"], ["x", "b", "y"]), 2);
        Same(Lanes.Distance([], ["a"]), 1);
        Same(Lanes.Distance(["a"], []), 1);
    }

    [Test]
    public void ASlowPCCarriesFewerLanes()
    {
        var pace = new LanePace();
        Same(pace.Count, 4);
        // One slow step inside a good second changes nothing.
        Expect(!pace.Took(0.04, 0.3));
        for (var i = 0; i < 30; i++) Expect(!pace.Took(0.04, 0.01));
        Same(pace.Count, 4);
        Expect(Slows(pace));
        Same(pace.Count, 2);
        Expect(Slows(pace));
        Same(pace.Count, 1);
        Expect(!Slows(pace));
        Same(pace.Count, 1);
        // A long quick time brings them back.
        var back = 0;
        for (var i = 0; i < 65; i++) if (pace.Took(1, 0.1)) back++;
        Same(back, 1);
        Same(pace.Count, 2);
        // The English one never has more than one.
        var single = new LanePace(1);
        Expect(!single.Took(1, 2));
        for (var i = 0; i < 100; i++) single.Took(1, 0.01);
        Same(single.Count, 1);
    }

    private static bool Slows(LanePace pace) { var slowed = false; for (var i = 0; i < 26; i++) slowed |= pace.Took(0.04, 0.05); return slowed; }

    [Test]
    public void TheLanesThatStayAreEvenlyApart()
    {
        Same(Enumerable.Range(0, 4).Where(k => LanePace.Keeps(k, 4, 2)), [0, 2]);
        Same(Enumerable.Range(0, 2).Where(k => LanePace.Keeps(k, 2, 1)), [0]);
        Same(Enumerable.Range(0, 4).Where(k => LanePace.Keeps(k, 4, 4)), [0, 1, 2, 3]);
        Same(Lanes.Lead(3, 4, 1.28), 0.96);
    }

    [Test]
    public void EnglishIsWrittenAsPeopleWrite()
    {
        Same(Lanes.English("OPEN THE FILE I'LL READ IT AND I WAIT"), "Open the file I'll read it and I wait");
        Same(Lanes.English(""), "");
        Same(Lanes.English("I'M HERE"), "I'm here");
    }
}
