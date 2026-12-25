using System.Text;

namespace Kitte.Core;

// Only on Windows. The Hebrew recogniser there works in steps of 1.28 seconds,
// so one of them alone gives new words that seldom. Four of them hear the same
// sound, each 0.32 seconds behind the one before ("lanes"): they finish their
// steps in turn, and new words come every 0.32 seconds.

/// <summary>A word one lane heard. Times are seconds from the beginning of the utterance's sound.</summary>
public sealed record HeardWord(string Text, double Start, double End);

/// <summary>What one lane made of the utterance so far, and how much of its sound it has heard.</summary>
public sealed record LaneHearing(ValueList<HeardWord> Words, double Upto)
{
    public static readonly LaneHearing Nothing = new(ValueList<HeardWord>.Empty, 0);
    public string Text => Lanes.Text(Words);
}

public static class Lanes
{
    public const int Most = 4;
    /// <summary>A word that ended this close to the end of what the lane heard may go on ("המ", "לרו").</summary>
    public const double CutMargin = 0.2;
    /// <summary>A voice fades for a moment after the microphone no longer counts it as one:
    /// a lane that heard this much more has heard all of it.</summary>
    public const double Fade = 0.1;

    /// <summary>The silence a lane is given before the sound, in seconds.</summary>
    public static double Lead(int lane, int lanes, double step) => step * lane / lanes;

    /// <summary>The recogniser's pieces of words put together. A piece that begins
    /// with a space begins a word. <paramref name="lead"/> is the lane's own silence.</summary>
    public static ValueList<HeardWord> Words(IReadOnlyList<string> pieces, IReadOnlyList<float> times, double lead)
    {
        var words = new List<HeardWord>();
        for (var i = 0; i < pieces.Count; i++)
        {
            var at = Math.Max(0, (i < times.Count ? times[i] : times.Count > 0 ? times[^1] : 0) - lead);
            var starts = pieces[i].Length > 0 && pieces[i][0] is ' ' or '\u2581';
            var text = pieces[i].Trim(' ', '\u2581');
            if (starts || words.Count == 0) { words.Add(new(text, at, at)); continue; }
            words[^1] = words[^1] with { Text = words[^1].Text + text, End = at };
        }
        words.RemoveAll(w => w.Text.Length == 0);
        return words;
    }

    public static string Text(IEnumerable<HeardWord> words) => words.Select(w => w.Text).Joined(" ");

    /// <summary>The words that are surely whole: without a last one that may have been
    /// cut in the middle. When the voice stopped before the end of what the lane
    /// heard (<paramref name="voice"/>: until when it was heard), nothing is cut.</summary>
    public static ValueList<HeardWord> Whole(LaneHearing heard, double voice)
    {
        if (heard.Words.IsEmpty || heard.Words[^1].End <= heard.Upto - CutMargin || voice < heard.Upto - Fade) return heard.Words;
        return heard.Words.Take(heard.Words.Count - 1).ToValueList();
    }

    /// <summary>The words all lanes together stand for: those of the lane that differs
    /// least from the others, so that one lane's slip does not win. Between equals the
    /// longer one, then the later one in the list.</summary>
    public static int Agreed(IReadOnlyList<string> texts)
    {
        var words = texts.Select(t => t.Words().Select(Bare).ToArray()).ToArray();
        int best = 0, least = int.MaxValue;
        for (var i = 0; i < words.Length; i++)
        {
            var away = words.Sum(other => Distance(words[i], other));
            if (away > least || away == least && words[i].Length < words[best].Length) continue;
            (best, least) = (i, away);
        }
        return best;
    }

    /// <summary>How many words have to be changed, added or left out to make one text of the other.</summary>
    public static int Distance(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var row = Enumerable.Range(0, b.Count + 1).ToArray();
        for (var i = 1; i <= a.Count; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Count; j++)
            {
                var change = corner + (string.Equals(a[i - 1], b[j - 1], StringComparison.Ordinal) ? 0 : 1);
                corner = row[j];
                row[j] = Math.Min(change, Math.Min(row[j], row[j - 1]) + 1);
            }
        }
        return row[b.Count];
    }

    /// <summary>For every word of <paramref name="a"/>, which word of <paramref name="b"/> stands in its
    /// place (or -1): the two texts laid side by side with as few differences as can be.</summary>
    public static int[] Beside(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var away = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count; i >= 0; i--)
            for (var j = b.Count; j >= 0; j--)
                away[i, j] = i == a.Count ? b.Count - j : j == b.Count ? a.Count - i
                    : Math.Min(away[i + 1, j + 1] + (string.Equals(a[i], b[j], StringComparison.Ordinal) ? 0 : 1), Math.Min(away[i + 1, j], away[i, j + 1]) + 1);
        var beside = Enumerable.Repeat(-1, a.Count).ToArray();
        for (int i = 0, j = 0; i < a.Count && j < b.Count;)
        {
            if (away[i, j] == away[i + 1, j + 1] + (string.Equals(a[i], b[j], StringComparison.Ordinal) ? 0 : 1)) beside[i++] = j++;
            else if (away[i, j] == away[i + 1, j] + 1) i++;
            else j++;
        }
        return beside;
    }

    /// <summary>One lane's words, each spelled as most lanes spell it. When they are divided
    /// a name Kitte knows wins ("קייט" and not "קיץ"); otherwise it stays as it was shown (<paramref name="shown"/>), so that a word already on the
    /// screen does not change back and forth with every lane that finishes.</summary>
    public static ValueList<HeardWord> Voted(ValueList<HeardWord> words, IReadOnlyList<ValueList<HeardWord>> others, ValueList<HeardWord> shown, IReadOnlySet<string>? names = null)
    {
        var mine = words.Select(w => Bare(w.Text)).ToArray();
        var voices = others.Select(o => (Words: o, Beside: Beside(mine, o.Select(w => Bare(w.Text)).ToArray()))).ToArray();
        var before = Beside(mine, shown.Select(w => Bare(w.Text)).ToArray());
        var voted = new List<HeardWord>();
        for (var i = 0; i < words.Count; i++)
        {
            var spelled = new List<string> { words[i].Text };
            // (The last word of a lane that has heard less may be cut.)
            foreach (var (o, beside) in voices)
                if (beside[i] >= 0 && (beside[i] < o.Count - 1 || i == words.Count - 1)) spelled.Add(o[beside[i]].Text);
            var groups = spelled.GroupBy(Bare).ToArray();
            var most = groups.Max(g => g.Count());
            groups = groups.Where(g => g.Count() == most).ToArray();
            var old = before[i] >= 0 ? shown[before[i]].Text : null;
            var group = groups.FirstOrDefault(g => names?.Contains(g.Key) == true)
                ?? groups.FirstOrDefault(g => old is not null && string.Equals(g.Key, Bare(old), StringComparison.Ordinal)) ?? groups[0];
            voted.Add(words[i] with { Text = old is not null && string.Equals(group.Key, Bare(old), StringComparison.Ordinal) ? old : group.First() });
        }
        return voted.ToValueList();
    }

    /// <summary>Where to cut talk that goes on and on: in the longest pause between two words of
    /// its last <paramref name="within"/> seconds. How many words stay, and the time
    /// from which on a word belongs to what follows.</summary>
    public static (int Words, double At) Cut(ValueList<HeardWord> words, double upto, double within = 3)
    {
        if (words.IsEmpty) return (0, upto);
        (int Words, double At) best = (words.Count, Math.Min(upto, words[^1].End + 0.12));
        // (The end of the sound is a pause only when it has lasted for a while.)
        var longest = upto - words[^1].End - 0.3;
        for (var i = words.Count - 1; i > 0; i--)
        {
            var (end, next) = (words[i - 1].End, words[i].Start);
            if (next < upto - within) break;
            if (next - end <= longest) continue;
            (longest, best) = (next - end, (i, (end + next) / 2));
        }
        return best;
    }

    /// <summary>The words of the names Kitte knows, for <see cref="Voted"/>.</summary>
    public static IReadOnlySet<string> Names(IEnumerable<string> names) =>
        names.SelectMany(n => n.Words()).Select(Bare).Where(w => w.Length > 1).ToHashSet(StringComparer.Ordinal);

    /// <summary>A full stop or a comma is no other word.</summary>
    internal static string Bare(string word) => word.Trim('.', ',', '?', '!', ':', ';').Lower();

    /// <summary>The English recogniser writes in capitals: "OPEN THE FILE I'LL READ"
    /// becomes "Open the file I'll read".</summary>
    public static string English(string text)
    {
        var words = text.Words();
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i].Lower();
            var first = i == 0 || string.Equals(w, "i", StringComparison.Ordinal) || w.Starts("i'");
            words[i] = first && w.Length > 0 ? w[..1].Upper() + w[1..] : w;
        }
        return words.Joined(" ");
    }
}

/// <summary>Which words are shown while the user talks. The lane that finished last
/// has heard the most, so its words count; how each is spelled, all decide.</summary>
public sealed class LanePartial(IReadOnlySet<string>? names = null)
{
    private ValueList<HeardWord> shown = ValueList<HeardWord>.Empty;
    private double heardUpto;

    /// <summary>What is shown now.</summary>
    public ValueList<HeardWord> Words => shown;
    public string Text => Lanes.Text(shown);
    /// <summary>How much of the utterance they stand for.</summary>
    public double Upto => heardUpto;

    /// <summary>A lane finished a step. True when there is something new to show.</summary>
    public bool Next(LaneHearing heard, double voice, params IReadOnlyList<LaneHearing> others)
    {
        var words = Lanes.Whole(heard, voice);
        // Once a lane has heard the voice to its end, the ones after it only
        // hear the same again: another spelling of theirs is settled at the
        // end, and does not count as if the user were still talking. Only a last
        // word that had been cut ("המחשב", now "המחשבון") is still put right.
        var over = heardUpto > voice + Lanes.Fade;
        if (over && words.Count <= shown.Count)
        {
            if (words.Count < shown.Count || words.Count == 0) return false;
            var (cut, whole) = (Lanes.Bare(shown[^1].Text), words[^1]);
            if (Lanes.Bare(whole.Text).Length <= cut.Length || !whole.Text.Starts(cut)) return false;
            shown = shown.Take(shown.Count - 1).Append(whole).ToValueList();
            return true;
        }
        // A lane that is unsure of its last word takes nothing back.
        if (words.Count == 0 && shown.Count > 0) return false;
        heardUpto = heard.Upto;
        words = Lanes.Voted(words, others.Select(o => o.Words).ToArray(), shown, names);
        var changed = !string.Equals(Lanes.Text(words), Text, StringComparison.Ordinal);
        shown = words;
        return changed;
    }
}

/// <summary>How many lanes this PC can carry. One that is too slow for them goes
/// down to two and then to one by itself, and comes back up when it has long
/// been quick again (right after the computer starts everything is slow).</summary>
public sealed class LanePace(int most = Lanes.Most)
{
    private readonly int most = most;
    public int Count { get; private set; } = most;
    private double sound, work, easy;

    /// <summary>So much sound was heard, and it took so long. True when the number changed.</summary>
    public bool Took(double soundSeconds, double workSeconds)
    {
        sound += soundSeconds;
        work += workSeconds;
        if (sound < 1) return false;
        var (heard, took) = (sound, work);
        (sound, work) = (0, 0);
        if (took > heard)
        {
            easy = 0;
            if (Count == 1) return false;
            Count /= 2;
            return true;
        }
        easy = took * 4 < heard ? easy + heard : 0;
        if (Count >= most || easy < 60) return false;
        easy = 0;
        Count *= 2;
        return true;
    }

    /// <summary>The lanes that go on when there are to be fewer: still evenly apart.</summary>
    public static bool Keeps(int lane, int before, int now) => now >= before || lane % (before / now) == 0;
}
