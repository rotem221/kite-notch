using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using SherpaOnnx;

namespace Kitte.App;

/// <summary>A piece of sound, and what the microphone makes of it.</summary>
/// <param name="Voice">Something like a voice, well above the room.</param>
/// <param name="Stir">Anything above the room: enough to begin to listen.</param>
public sealed record SoundPiece(float[] Samples, bool Voice, bool Stir, DateTime Ended);

/// <summary>What was understood. <paramref name="Began"/>: when its first word was said.</summary>
/// <param name="Final">The utterance is over; what comes next belongs to a new one.</param>
public sealed record Understood(string Text, DateTime? Began, bool Final);

/// <summary>Speech to text on the PC itself (sherpa-onnx), on a thread of its own.
///
/// How the timing works. The Hebrew recogniser hears 1.28 seconds at a time (and
/// 0.13 more, to know what follows), so one of them alone would show new words
/// that seldom, and a short "עצור" only after 1.44 s. So an utterance is heard
/// by four at once, "lanes" (<see cref="Lanes"/>): the same loaded model, each
/// given 0.32 s more silence before the sound than the one before it. They finish
/// their steps in turn, there is something new every 0.32 s, and the short word
/// is there after 0.8 s. The silence that follows the voice does the rest: at
/// most 0.45 s after the last word some lane has heard all of it. When the
/// utterance is over, all lanes get as much silence as their last step lacks, so
/// it comes out at once, and the text most of them agree on is the one that counts.
/// The English recogniser hears 0.32 s at a time and needs one lane.
///
/// Nothing is recognised while the room is quiet: the lanes are made when the
/// microphone hears something, with half a second of sound kept from before it
/// (without it the first letter is lost).</summary>
public sealed class SpeechEngine
{
    public static readonly SpeechEngine Shared = new();

    private const int Rate = Microphone.Rate;
    /// <summary>Sound kept from before the voice, in seconds.</summary>
    private const double Before = 0.5;
    /// <summary>Silence after the last sound that a lane must have heard to know the last word.</summary>
    private const double After = 0.4;

    private readonly BlockingCollection<Action> jobs = new(new ConcurrentQueue<Action>());

    private SpeechEngine() => new Thread(Work) { IsBackground = true, Name = "Kitte speech" }.Start();

    private void Work()
    {
        foreach (var job in jobs.GetConsumingEnumerable())
        {
            try { job(); }
            // One bad piece of sound must not make Kitte deaf: the utterance is dropped.
            catch (Exception e)
            {
                VoiceLog.Write($"speech recognition stumbled: {e.GetType().Name}");
                try { Drop(); } catch (Exception again) { MainActor.Report(again); }
            }
        }
    }

    // MARK: The model

    private OnlineRecognizer? recognizer;
    private SpeechModels? loaded;
    private volatile bool loading;
    /// <summary>The model is still being read from the disk: nothing can be understood yet.</summary>
    public bool IsLoading => loading;

    /// <summary>Loads the language ahead, so that the first word does not wait for it. It
    /// stays loaded. Gives the reason when it cannot be used, nothing when it can.</summary>
    public Task<string?> Prepare(SpeechModels models)
    {
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // (Asked here: the state of the files belongs to the main thread.)
        if (!models.IsReady) return Task.FromResult<string?>(Say("קובצי זיהוי הדיבור עוד לא במחשב.", "The speech recognition files are not on this PC yet."));
        loading = true;
        jobs.Add(() =>
        {
            // (What stays when it fails in a way nobody foresaw.)
            string? problem = Say("זיהוי הדיבור לא נפתח. אפשר לנסות שוב.", "Speech recognition did not open. You can try again.");
            try { problem = Load(models); }
            finally { loading = false; done.SetResult(problem); }
        });
        return done.Task;
    }

    /// <summary>Lets go of a language: its files are free, and its memory too, when the
    /// answer comes. What was asked before is still done first.</summary>
    public Task Release(SpeechModels models)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        jobs.Add(() =>
        {
            try
            {
                if (!ReferenceEquals(loaded, models)) return;
                Drop();
                recognizer?.Dispose();
                (recognizer, loaded) = (null, null);
            }
            finally { done.SetResult(); }
        });
        return done.Task;
    }

    private string? Load(SpeechModels models)
    {
        if (ReferenceEquals(loaded, models) && recognizer is not null) return null;
        Drop();
        recognizer?.Dispose();
        (recognizer, loaded) = (null, null);
        var clock = Stopwatch.StartNew();
        try
        {
            // Looked for before a recogniser is made: one whose library is not there fails twice, now, where
            // it is caught, and once more when .NET clears it away, where nothing can catch it and Kitte ends.
            if (!NativeLibrary.TryLoad("sherpa-onnx-c-api", typeof(OnlineRecognizer).Assembly, null, out _)) throw new DllNotFoundException();
            // The files' names reach the recogniser through Windows' old one-byte text.
            if (Readable(models.Folder) is not { } folder)
                return Say("שם התיקייה של Windows לא מתאים לזיהוי הדיבור.", "The name of your Windows folder does not work with speech recognition.");
            var c = new OnlineRecognizerConfig { DecodingMethod = "greedy_search" };
            c.FeatConfig.SampleRate = Rate;
            c.FeatConfig.FeatureDim = 80;
            c.ModelConfig.Transducer.Encoder = Path.Combine(folder, "encoder.int8.onnx");
            c.ModelConfig.Transducer.Decoder = Path.Combine(folder, "decoder.int8.onnx");
            c.ModelConfig.Transducer.Joiner = Path.Combine(folder, "joiner.int8.onnx");
            c.ModelConfig.Tokens = Path.Combine(folder, "tokens.txt");
            c.ModelConfig.ModelType = "zipformer2";
            c.ModelConfig.Provider = "cpu";
            // More than four do not help, and the user's own program needs the rest.
            c.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 4, 2, 4);
            // A model that ends its own utterances is not wanted: the voice decides when one is over.
            c.EnableEndpoint = 0;
            var fresh = new OnlineRecognizer(c);
            // It reports nothing when it could not read the files; it then makes no streams either.
            using (var trial = fresh.CreateStream())
            {
                if (trial.Handle == IntPtr.Zero)
                {
                    fresh.Dispose();
                    MainActor.Post(models.Distrust);
                    return Say("קובצי זיהוי הדיבור לא נפתחו. אני בודק אותם.", "The speech recognition files did not open. I am checking them.");
                }
                // The first step is slow; it is done now and not on the user's first word.
                trial.AcceptWaveform(Rate, new float[(int)((models.Step + 0.3) * Rate)]);
                while (fresh.IsReady(trial)) fresh.Decode(trial);
            }
            (recognizer, loaded) = (fresh, models);
            pace = new LanePace(models.Step > 0.5 ? Lanes.Most : 1);
            VoiceLog.Write($"speech recognition ready ({models.Language.Code()}, {c.ModelConfig.NumThreads} threads, {clock.ElapsedMilliseconds} ms)");
            return null;
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or TypeInitializationException)
        {
            VoiceLog.Write($"speech recognition did not load: {e.GetType().Name}");
            return Say("רכיב זיהוי הדיבור חסר. כדאי להתקין את Kitte מחדש.", "The speech recognition part is missing. Try installing Kitte again.");
        }
    }

    /// <summary>The recogniser takes a file's name as UTF-8, and .NET hands it over in the
    /// one-byte text of Windows. Both are the same when Kitte runs with UTF-8 as
    /// that text (app.manifest), or when the name has only plain letters. A user
    /// called "דנה" on an older set-up gets the short name of the folder (DANA~1).</summary>
    private static string? Readable(string folder)
    {
        if (System.Text.Ascii.IsValid(folder) || !OperatingSystem.IsWindows() || GetACP() == 65001) return folder;
        var text = new char[1024];
        var n = GetShortPathName(folder, text, text.Length);
        var name = n > 0 && n < text.Length ? new string(text, 0, n) : "";
        return name.Length > 0 && System.Text.Ascii.IsValid(name) ? name : null;
    }
    [DllImport("kernel32.dll")] private static extern uint GetACP();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetShortPathNameW")] private static extern int GetShortPathName(string path, [Out] char[] name, int size);

    // MARK: Listening

    private Action<Understood>? tell;

    /// <summary>From now on what is heard goes to <paramref name="understood"/> (on the main
    /// thread, in order). Whoever listened before gets nothing more.</summary>
    public void Begin(Action<Understood> understood) => jobs.Add(() => { Drop(); Forget(); (carried, carriedFrom) = ("", null); tell = understood; });

    /// <summary>The microphone was opened again, perhaps in the middle of a sentence. What was
    /// said until now is understood to its end and stays; what comes is added to it.</summary>
    public void Restart() => jobs.Add(() =>
    {
        if (tell is not null && lanes.Count > 0 && Last() is { IsEmpty: false } words)
        {
            carried = Text(words);
            carriedFrom ??= Began(words);
            Report([], final: false);
        }
        Drop();
        Forget();
    });
    /// <summary>Text of this utterance from before the microphone was opened again.</summary>
    private string carried = "";
    private DateTime? carriedFrom;

    /// <summary>A piece of sound. From the microphone's thread.</summary>
    public void Feed(SoundPiece piece) => jobs.Add(() => Hear(piece));

    /// <summary>The utterance is over: its whole text comes as <c>Final</c>, also when it is empty.
    /// <paramref name="cut"/>: the user is still talking and only a part is taken;
    /// the word being said now opens the next one.</summary>
    public void End(bool cut = false) => jobs.Add(() => Finish(cut));

    /// <summary>Listening is over. With <paramref name="last"/>, what was said until now still comes.</summary>
    public void Stop(bool last) => jobs.Add(() => { if (last) Finish(cut: false); Drop(); Forget(); (carried, carriedFrom) = ("", null); tell = null; });

    private sealed class Lane(OnlineStream stream, double lead)
    {
        public readonly OnlineStream Stream = stream;
        public readonly double Lead = lead;
        public int Steps;
        public LaneHearing Heard = LaneHearing.Nothing;
        /// <summary>How much of the utterance it has worked through.</summary>
        public double Upto(double step) => Math.Max(0, Steps * step - Lead);
    }

    private List<Lane> lanes = [];
    private LanePace pace = new();
    private LanePartial partial = new();
    /// <summary>Names the user is likely to say now. They decide between two spellings.</summary>
    private IReadOnlySet<string> names = Lanes.Names([]);

    /// <summary>The last seconds of sound. Places in it are counted in samples since
    /// listening began, so a lane can be given what was said before it existed.</summary>
    private readonly float[] kept = new float[5 * Rate];
    private long heard;
    /// <summary>Where the utterance's sound begins, and until where all belongs to the one before it.</summary>
    private long began, taken;
    private long lastVoice, lastStir, stirBefore;
    private DateTime now;

    private double At(long place) => (place - began) / (double)Rate;

    private void Forget()
    {
        (heard, began, taken) = (0, 0, 0);
        lastVoice = lastStir = stirBefore = -Rate;
    }

    private void Drop()
    {
        foreach (var lane in lanes) lane.Stream.Dispose();
        lanes = [];
        partial = new();
    }

    private void Hear(SoundPiece piece)
    {
        if (tell is null || recognizer is null || loaded is null) return;
        var samples = piece.Samples;
        for (var i = 0; i < samples.Length; i++) kept[(heard + i) % kept.Length] = samples[i];
        heard += samples.Length;
        now = piece.Ended;
        if (piece.Voice) lastVoice = heard;
        if (piece.Stir) (stirBefore, lastStir) = (lastStir, heard);

        var clock = Stopwatch.StartNew();
        if (lanes.Count == 0)
        {
            // Twice within a fifth of a second: a single click opens nothing.
            if (!piece.Stir || heard - stirBefore > Rate / 5) return;
            Open(stirBefore - samples.Length - (long)(Before * Rate));
        }
        else foreach (var lane in lanes) lane.Stream.AcceptWaveform(Rate, samples);
        Step();
        Pace(samples.Length / (double)Rate, clock.Elapsed.TotalSeconds);

        // A door, a cough, a long hum: no words, so there is nobody to end it.
        if (partial.Words.IsEmpty && (heard - lastStir > 1.7 * Rate || At(heard) > 30)) Drop();
    }

    private void Open(long from, double silence = 0)
    {
        from = Math.Max(from, Math.Max(0, heard - kept.Length));
        began = from;
        names = Lanes.Names(VoiceController.Vocabulary.Concat(VoiceController.OnScreen).Append("קייט").Append("Kite").Append("Kitte"));
        partial = new(names);
        var count = pace.Count;
        var sound = Kept(from);
        for (var k = 0; k < count; k++)
        {
            var lane = new Lane(recognizer!.CreateStream(), Lanes.Lead(k, count, loaded!.Step) + silence);
            if (lane.Lead > 0) lane.Stream.AcceptWaveform(Rate, new float[(int)(lane.Lead * Rate)]);
            lane.Stream.AcceptWaveform(Rate, sound);
            lanes.Add(lane);
        }
    }

    private float[] Kept(long from)
    {
        var sound = new float[heard - from];
        for (var i = 0; i < sound.Length; i++) sound[i] = kept[(from + i) % kept.Length];
        return sound;
    }

    /// <summary>Every lane that has enough sound for a step does it.</summary>
    private void Step()
    {
        Lane? furthest = null;
        foreach (var lane in lanes)
            if (Decode(lane) && (furthest is null || lane.Heard.Upto > furthest.Heard.Upto)) furthest = lane;
        if (furthest is not null && partial.Next(furthest.Heard, At(lastVoice), lanes.Where(l => l != furthest).Select(l => l.Heard).ToArray())) Report(partial.Words, final: false);
    }

    private bool Decode(Lane lane)
    {
        var any = false;
        while (recognizer!.IsReady(lane.Stream)) { recognizer.Decode(lane.Stream); lane.Steps++; any = true; }
        if (!any) return false;
        var result = recognizer.GetResult(lane.Stream);
        // (What belongs to the utterance before this one was already handed over.)
        lane.Heard = new(Lanes.Words(result.Tokens, result.Timestamps, lane.Lead).Where(w => w.Start >= At(taken)).ToValueList(), lane.Upto(loaded!.Step));
        return true;
    }

    private void Finish(bool cut)
    {
        if (tell is null) return;
        ValueList<HeardWord> words = [];
        if (cut && !partial.Words.IsEmpty)
        {
            // Where the user took a breath, and what was said after it opens the next one.
            var (count, at) = Lanes.Cut(partial.Words, partial.Upto);
            words = partial.Words.Take(count).ToValueList();
            taken = Math.Max(taken, began + (long)(at * Rate));
        }
        else if (lanes.Count > 0)
        {
            words = Last();
            // What comes next begins after the last word, not half a second before now.
            if (!words.IsEmpty) taken = Math.Max(taken, began + (long)((words[^1].End + 0.12) * Rate));
        }
        Report(words, final: true);
        Drop();
        if (!cut) return;
        // A recogniser that begins in the middle of speech makes something else of the
        // first word. So it hears the last second again, and its words are left out.
        Open(Math.Min(taken, heard) - Rate, silence: 0.3);
        Step();
    }

    /// <summary>All that was said until now.</summary>
    private ValueList<HeardWord> Last()
    {
        // Silence, until each lane has heard past the last sound. (After a pause
        // the microphone's own silence has done it, and nothing is left to do.)
        var until = Math.Min(At(heard), At(Math.Max(lastVoice, lastStir))) + After;
        var clock = Stopwatch.StartNew();
        foreach (var lane in lanes)
            for (var i = 0; i < 16 && lane.Upto(loaded!.Step) < until; i++)
            {
                lane.Stream.AcceptWaveform(Rate, new float[Rate * 16 / 100]);
                Decode(lane);
            }
        if (clock.ElapsedMilliseconds > 400) VoiceLog.Write($"the last words took {clock.ElapsedMilliseconds} ms");
        var best = lanes[Lanes.Agreed(lanes.Select(l => l.Heard.Text).ToArray())];
        return Lanes.Voted(best.Heard.Words, lanes.Where(l => l != best).Select(l => l.Heard.Words).ToArray(), partial.Words, names);
    }

    private DateTime? Began(ValueList<HeardWord> words) => words.IsEmpty ? null : now.AddSeconds(At(began) + words[0].Start - 0.2 - At(heard));

    private string Text(ValueList<HeardWord> words)
    {
        var text = Lanes.Text(words);
        return carried.Length == 0 ? text : text.Length == 0 ? carried : carried + " " + text;
    }

    private void Report(ValueList<HeardWord> words, bool final)
    {
        var text = Text(words);
        if (loaded?.Language == AppLanguage.English) text = Lanes.English(text);
        var what = new Understood(text, carriedFrom ?? Began(words), final);
        if (final) (carried, carriedFrom) = ("", null);
        var to = tell!;
        MainActor.Post(() => to(what));
    }

    /// <summary>A PC that is too slow for its lanes goes on with fewer.</summary>
    private void Pace(double sound, double work)
    {
        var before = pace.Count;
        if (!pace.Took(sound, work)) return;
        VoiceLog.Write($"speech recognition: {pace.Count} lanes instead of {before}");
        // More of them begin with the next utterance.
        if (lanes.Count <= pace.Count) return;
        var stay = new List<Lane>();
        for (var k = 0; k < lanes.Count; k++)
            if (LanePace.Keeps(k, lanes.Count, pace.Count)) stay.Add(lanes[k]); else lanes[k].Stream.Dispose();
        lanes = stay;
    }

    /// <summary>How long new words may take to come, in seconds: the voice waits at least as long.</summary>
    public double Interval => (loaded?.Step ?? 0.32) / Math.Max(1, pace.Count);
}
