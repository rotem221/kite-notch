using System.Text.Json.Serialization;

namespace Kitte.Core;

/// <summary>How an utterance sounded: average loudness of the speech (dBFS) and the
/// recognizer's average pitch feature. null when not measured.</summary>
public sealed record SpeechProfile(double? Level = null, double? Pitch = null);

/// <summary>Learns, from the user's own answers to "בשבילי?", which words and which
/// way of speaking (loudness, pitch) mean "I'm talking to Kitte". A small
/// naive-Bayes model kept on this PC (addressee.json). It decides only when
/// it has seen enough and is clearly sure; otherwise Kitte keeps asking.</summary>
public sealed class AddressLearning
{
    public const string FileName = "addressee.json";

    internal sealed class Gauss
    {
        [JsonPropertyName("n")] public int N { get; set; }
        [JsonPropertyName("mean")] public double Mean { get; set; }
        [JsonPropertyName("m2")] public double M2 { get; set; }
        public void Add(double x)
        {
            N++;
            var d = x - Mean;
            Mean += d / N;
            M2 += d * (x - Mean);
        }
        [JsonIgnore] public double Variance => N > 1 ? Math.Max(M2 / (N - 1), 1e-3) : 1;
        public double LogPDF(double x)
        {
            var v = Variance;
            return -0.5 * Math.Log(2 * Math.PI * v) - (x - Mean) * (x - Mean) / (2 * v);
        }
    }

    [JsonInclude, JsonPropertyName("yesWords")] internal Dictionary<string, int> YesWords { get; set; } = [];
    [JsonInclude, JsonPropertyName("noWords")] internal Dictionary<string, int> NoWords { get; set; } = [];
    [JsonInclude, JsonPropertyName("yesCount")] public int YesCount { get; private set; }
    [JsonInclude, JsonPropertyName("noCount")] public int NoCount { get; private set; }
    [JsonInclude, JsonPropertyName("yesLevel")] internal Gauss YesLevel { get; set; } = new();
    [JsonInclude, JsonPropertyName("noLevel")] internal Gauss NoLevel { get; set; } = new();
    [JsonInclude, JsonPropertyName("yesPitch")] internal Gauss YesPitch { get; set; } = new();
    [JsonInclude, JsonPropertyName("noPitch")] internal Gauss NoPitch { get; set; } = new();

    [JsonIgnore] public int Examples => YesCount + NoCount;

    public void Learn(string text, SpeechProfile profile, bool addressed)
    {
        var words = addressed ? YesWords : NoWords;
        foreach (var w in Memory.Keywords(text)) words[w] = words.GetValueOrDefault(w) + 1;
        if (addressed) YesCount++; else NoCount++;
        if (profile.Level is { } l) (addressed ? YesLevel : NoLevel).Add(l);
        if (profile.Pitch is { } p) (addressed ? YesPitch : NoPitch).Add(p);
    }

    /// <summary>log(P(addressed) / P(not)) for this utterance; null until there are at
    /// least 3 answers of each kind.</summary>
    public double? LogOdds(string text, SpeechProfile profile)
    {
        if (YesCount < 3 || NoCount < 3) return null;
        var odds = Math.Log((double)YesCount / NoCount);
        double vocab = YesWords.Keys.Union(NoWords.Keys).Count() + 1;
        double yesTotal = YesWords.Values.Sum(), noTotal = NoWords.Values.Sum();
        // Only words seen before say something: counting new ones made every
        // long sentence look like the side with fewer examples.
        foreach (var w in Memory.Keywords(text))
        {
            if (!YesWords.ContainsKey(w) && !NoWords.ContainsKey(w)) continue;
            odds += Math.Log((YesWords.GetValueOrDefault(w) + 1.0) / (yesTotal + vocab));
            odds -= Math.Log((NoWords.GetValueOrDefault(w) + 1.0) / (noTotal + vocab));
        }
        // The voice: how loud (near the microphone, facing it) and how pitched.
        if (profile.Level is { } l && YesLevel.N >= 3 && NoLevel.N >= 3)
            odds += Math.Max(-3, Math.Min(3, YesLevel.LogPDF(l) - NoLevel.LogPDF(l)));
        if (profile.Pitch is { } p && YesPitch.N >= 3 && NoPitch.N >= 3)
            odds += Math.Max(-2, Math.Min(2, YesPitch.LogPDF(p) - NoPitch.LogPDF(p)));
        return odds;
    }

    /// <summary>What to do with an utterance Kitte was unsure about: true = act,
    /// false = ignore, null = still ask.</summary>
    public bool? Settle(string text, SpeechProfile profile, double threshold = 2.5)
    {
        if (LogOdds(text, profile) is not { } o) return null;
        return o >= threshold ? true : o <= -threshold ? false : null;
    }
}
