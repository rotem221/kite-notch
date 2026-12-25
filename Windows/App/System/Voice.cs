namespace Kitte.App;

/// <summary>Listening: one request at a time, or always on. An utterance ends
/// after a short silence. The words come from <see cref="SpeechEngine"/>. (The
/// Mac's recogniser ends its own rounds, forgets words at a pause and refuses
/// more than a minute; this one does none of that, so there are no rounds here.)</summary>
public sealed class VoiceController : Observable
{
    private bool isListening, continuous;
    private string partial = "";
    private string? lastError;
    public bool IsListening { get => isListening; private set => Set(ref isListening, value); }
    public string Partial { get => partial; private set => Set(ref partial, value); }
    public string? LastError { get => lastError; set => Set(ref lastError, value); }
    /// <summary>Always-on: the microphone stays open and every pause ends an utterance.</summary>
    public bool Continuous { get => continuous; private set => Set(ref continuous, value); }

    private readonly SpeechEngine engine = SpeechEngine.Shared;
    /// <summary>The microphone writes into it on its own thread.</summary>
    private readonly SoundSink sink = new();
    private Microphone? microphone;

    /// <summary>One time of listening, with who wants to hear of it. (After it was
    /// stopped its last words may still come, when the next one has begun.)</summary>
    private sealed class Session(bool continuous, Action<string> onPartial, Action<string> onFinal, Action? onEnd)
    {
        public bool Continuous => continuous;
        public Action<string> OnPartial => onPartial;
        public Action<string> OnFinal => onFinal;
        public Action? OnEnd => onEnd;
        /// <summary>Stopped by the user in the middle of a word: what was said until then.</summary>
        public string? Leaving;
    }
    private Session? session;
    /// <summary>The files this session hears with.</summary>
    private SpeechModels? hearsWith;

    public VoiceController()
    {
        foreach (var models in new[] { SpeechModels.Hebrew, SpeechModels.English }) models.Leaving += () => FilesLeave(models);
    }

    /// <summary>The user removed the files in the middle of listening. It ends, with the
    /// reason, and half a sentence does not become a request.</summary>
    private void FilesLeave(SpeechModels models)
    {
        if (!IsListening || !ReferenceEquals(hearsWith, models)) return;
        VoiceLog.Write("the speech files are being removed: listening ends");
        LastError = NoFiles;
        Finish("");
    }
    private static string NoFiles => Say("קובצי זיהוי הדיבור לא במחשב. אפשר להוריד אותם בהגדרות של Kitte.", "The speech recognition files are not on this PC. You can download them in Kitte's settings.");

    /// <summary>The end of the utterance was asked for; its whole text is on the way.</summary>
    private bool ending;
    private Job? silenceTimer, endTimer, reopening;
    private IDisposable? deviceObserver;
    private bool wordsSinceOpened;
    /// <summary>When the utterance last handed over (or now being said) began.</summary>
    public DateTime? LastSpeechBegan { get; private set; }

    /// <summary>Starts listening. <paramref name="onPartial"/> gets live text,
    /// <paramref name="onFinal"/> the full utterance after ~2.4 s of silence (work already
    /// starts at shorter pauses) (or <c>StopListening</c>).</summary>
    public Task StartListening(string localeID, Action<string> onPartial, Action<string> onFinal, Action? onEnd = null) =>
        Open(localeID, new Session(false, onPartial, onFinal, onEnd));

    /// <summary>Always-on listening: stays open until <c>StopListening</c>. Each utterance
    /// (speech followed by a short silence) goes to <paramref name="onUtterance"/>.
    /// Recognition always runs on this PC.</summary>
    public Task StartContinuous(string localeID, Action<string> onPartial, Action<string> onUtterance, Action? onEnd = null) =>
        Open(localeID, new Session(true, onPartial, onUtterance, onEnd));

    /// <summary>At launch, and when the speech language changes: its files are read ahead, so
    /// that the first word does not wait a second for them. The microphone stays closed.</summary>
    public static void Warm(string localeID)
    {
        if (SpeechModels.For(localeID) is not { } models) return;
        SpeechModels.Current = models;
        if (models.IsReady) _ = SpeechEngine.Shared.Prepare(models);
    }

    private async Task Open(string localeID, Session mine)
    {
        if (IsListening) return;
        if (SpeechModels.For(localeID) is not { } models)
        {
            LastError = Say($"זיהוי דיבור לא זמין לשפה {localeID}.", $"Speech recognition is not available for {localeID}.");
            return;
        }
        SpeechModels.Current = models;
        if (!await Permissions.RequestMicrophoneAndSpeech())
        {
            LastError = Permissions.Microphone == PermissionState.Granted
                ? NoFiles : NoAccess;
            return;
        }
        if (IsListening) return;
        session = mine;
        hearsWith = models;
        Partial = "";
        ending = false;
        extensions = 0;
        utteranceStart = null;
        Continuous = mine.Continuous;
        LastError = null;
        // Before the microphone is really open: a Bluetooth one takes a second,
        // and the user sees at once that Kitte heard the click.
        IsListening = true;
        engine.Begin(u => Handle(mine, u));
        // Sound that comes while the model is still being read waits for it.
        var ready = engine.Prepare(models);
        // Another app in a call, or a device that is just changing: the first
        // try can fail. (Without permission there is nothing to try again.)
        openingSince = DateTime.UtcNow;
        for (var attempt = 1; !await OpenMicrophone(mine); attempt++)
        {
            if (session != mine) return;
            if (attempt == OpenTries || Permissions.Microphone != PermissionState.Granted) { openingSince = null; Quit(); return; }
            LastError = null; // not yet a failure
            await MainActor.Sleep(attempt < 4 ? 0.3 : 1.5);
            if (session != mine) return;
        }
        if (session == mine) openingSince = null;
        if (await ready is { } problem)
        {
            if (session != mine) return;
            LastError = problem;
            Quit();
            return;
        }
        if (session != mine) return;
        // (The time the model took is no time in which nothing was heard.)
        sink.Opened();
        // Headphones connected or taken out: another microphone from now on.
        deviceObserver ??= Microphone.WhenDefaultChanges(() => MainActor.Post(MicrophoneChanged));
        if (!mine.Continuous && Partial.Length == 0) ArmSilenceTimer(initial: true);
    }

    private static string NoAccess => Say("אין לי גישה למיקרופון. מדליקים אותה בהגדרות › פרטיות ואבטחה › מיקרופון, גם לאפליקציות שולחן העבודה.", "I have no access to the microphone. Turn it on in Settings › Privacy & security › Microphone, also for desktop apps.");

    /// <summary>Eleven or so seconds in all.</summary>
    private const int OpenTries = 10;
    private DateTime? openingSince;

    /// <summary>It never began: nobody is told that it ended.</summary>
    private void Quit()
    {
        session = null;
        IsListening = false;
        Continuous = false;
        Partial = "";
        Hush();
        engine.Stop(last: false);
    }

    private void Hush()
    {
        reopening?.Cancel();
        silenceTimer?.Cancel();
        silenceTimer = null;
        endTimer?.Cancel();
        endTimer = null;
        microphone?.Close();
        microphone = null;
    }

    /// <summary>False, with the reason in <c>LastError</c>, when there is nothing to listen with.</summary>
    private async Task<bool> OpenMicrophone(Session mine)
    {
        microphone?.Close();
        microphone = null;
        sink.Opened();
        wordsSinceOpened = false;
        Microphone? opened = null;
        var (open, problem, code) = await Microphone.Open(sink.Append, () => MainActor.Post(() => { if (microphone == opened && opened is not null) MicrophoneChanged(); }));
        opened = open;
        if (open is not null)
        {
            // Stopped, or opened by someone else, while the device was waking up.
            if (session != mine || microphone is not null) { open.Close(); return session == mine; }
            microphone = open;
            return true;
        }
        VoiceLog.Write($"the microphone did not open: {problem} ({code})");
        if (session == mine) LastError = problem switch
        {
            // A PC with no microphone (a desktop computer).
            Microphone.Problem.Missing => Say("לא נמצא מיקרופון. אפשר לחבר אחד, או לכתוב ל-Kitte.", "No microphone was found. Connect one, or type to Kitte."),
            Microphone.Problem.Refused => NoAccess,
            Microphone.Problem.Busy => Say("המיקרופון תפוס על ידי תוכנה אחרת.", "Another program is holding the microphone."),
            _ when Permissions.Microphone != PermissionState.Granted => NoAccess,
            _ => Say($"המיקרופון לא נפתח (שגיאה {code}).", $"The microphone did not open (error {code})."),
        };
        return false;
    }

    /// <summary>Why nothing is heard, when something is wrong.</summary>
    public HearingTrouble? Trouble
    {
        get
        {
            if (IsListening && openingSince is { } since) return (DateTime.UtcNow - since).TotalSeconds > 2 ? HearingTrouble.NotOpening : null;
            if (!IsListening || engine.IsLoading) return null;
            var (seconds, peak, voice) = sink.SinceOpened;
            return HearingTrouble.Now(open: seconds, peak: peak, voice: voice, words: wordsSinceOpened);
        }
    }
    /// <summary>Words came before, and now a voice is heard and none come.</summary>
    public HearingTrouble? LaterTrouble(bool toKitte) =>
        !IsListening || engine.IsLoading || !wordsSinceOpened || Partial.Length > 0 ? null : HearingTrouble.Later(voice: sink.VoiceSinceWords, toKitte: toKitte, room: MicLevel.Shared.Room);
    public bool IsNoisy => HearingTrouble.IsLoud(MicLevel.Shared.Room);
    /// <summary>The recognition begins afresh, when nothing is being said to it.</summary>
    public void Refresh() { if (IsListening && Partial.Length == 0 && !ending) engine.Restart(); }
    public string ChannelsLine => sink.ChannelsLine;

    /// <summary>Opens the microphone and the recognition afresh, still listening.</summary>
    public void Reopen()
    {
        if (!IsListening || session is not { } mine) return;
        _ = MainActor.Start(async () =>
        {
            if (session != mine) return;
            engine.Restart();
            if (!await OpenMicrophone(mine) && session == mine) Finish(Partial);
        });
    }

    private void MicrophoneChanged()
    {
        if (!IsListening || session is not { } mine) return;
        reopening?.Cancel();
        reopening = Job.Start(async cancel =>
        {
            // Several changes come together while a device connects.
            if (!await MainActor.Sleep(0.5, cancel) || session != mine) return;
            VoiceLog.Write("the microphone changed: opening it again");
            engine.Restart();
            for (var attempt = 1; attempt <= 5; attempt++)
            {
                if (await OpenMicrophone(mine)) { if (session == mine) LastError = null; return; }
                if (attempt == 5) break;
                if (!await MainActor.Sleep(1, cancel) || session != mine) return;
            }
            if (session == mine) Finish(Partial);
        });
    }

    /// <summary>Loudness and pitch of what was said since the last call.</summary>
    public SpeechProfile TakeSpeechProfile() => sink.TakeProfile();

    private void Handle(Session from, Understood heard)
    {
        var text = heard.Text;
        if (from.Leaving is { } before)
        {
            if (heard.Final) Deliver(from, text.Length > 0 ? text : before);
            return;
        }
        if (from != session) return;
        if (heard.Final) { Whole(from, text, heard.Began); return; }
        if (text.Length == 0) return;
        wordsSinceOpened = true;
        sink.WordsCame();
        utteranceStart = heard.Began ?? utteranceStart ?? DateTime.UtcNow;
        LastSpeechBegan = utteranceStart;
        Partial = text;
        // Always-on: room talk is not written to disk, only its length.
        VoiceLog.Write($"partial: {VoiceLog.Said(text)}");
        from.OnPartial(text);
        if (session == from && !ending) ArmSilenceTimer(initial: false);
    }

    /// <summary>Names the user says to Kitte (apps, sites). The running apps are added by
    /// the app. (On the Mac the recogniser is told of them. This one was tried with
    /// such a list, and it repaired no name. Here they decide when the lanes are
    /// divided between two spellings; the rest is left to the brain, which knows
    /// that names arrive misheard.)</summary>
    public static IReadOnlyList<string> Vocabulary { get; set; } = CommonNames;
    /// <summary>Names in the app Kitte last looked at (memory only).</summary>
    public static IReadOnlyList<string> OnScreen { get; set; } = [];
    public static IReadOnlyList<string> CommonNames =>
    [
        "IT", "IT Alert", "IT Alerts", "Alert", "Alerts", "Inbox",
        "ג'ימייל", "Gmail", "אאוטלוק", "Outlook", "וואטסאפ", "WhatsApp", "כרום", "Chrome", "אדג'", "Edge",
        "צייר", "Paint", "פתקים", "מחשבון", "יוטיוב", "YouTube", "גוגל", "Google", "פייסבוק", "אינסטגרם",
        "טלגרם", "זום", "Zoom", "טימס", "Teams", "אקסל", "Excel", "וורד", "Word", "פאוורפוינט", "סלאק", "Slack",
        "פיגמה", "Figma", "נוטיון", "Notion", "ספוטיפיי", "Spotify", "סייר הקבצים", "Explorer", "טרמינל", "Terminal",
        "צ'אט ג'י פי טי", "ChatGPT", "קלוד", "Claude", "דרייב", "Drive", "לוח שנה", "תזכורות", "הודעות",
    ];

    /// <summary>Times the end was put off because the microphone still heard a voice.</summary>
    private int extensions;
    /// <summary>When the current utterance's first words came (room talk can go on
    /// for minutes; a request to Kitte is short).</summary>
    private DateTime? utteranceStart;
    private double SinceStart => utteranceStart is { } s ? (DateTime.UtcNow - s).TotalSeconds : 0;

    private void ArmSilenceTimer(bool initial)
    {
        if (!initial)
        {
            extensions = 0;
            // Long talk is cut into pieces, so a request said in the middle
            // of it is not lost in one endless utterance.
            if (Continuous && SinceStart > 20)
            {
                VoiceLog.Write("utterance too long; cut");
                End(cut: true);
                return;
            }
        }
        silenceTimer?.Cancel();
        // Longer wait before the first word.
        var wait = initial ? 8 : Continuous ? SinceStart > 12 ? 0.9 : 1.6 : 2.4;
        // (A slow PC gives its words in longer steps: a wait shorter than one
        // would end the sentence in the middle.)
        silenceTimer = Job.After(Math.Max(wait, engine.Interval + 0.5), SilenceFired);
    }

    private void SilenceFired()
    {
        if (!IsListening || ending) return;
        // The recogniser lags behind the voice: while the microphone
        // still hears speech, the words are on their way.
        if (SinceStart <= 12 && MicLevel.Shared.SinceVoice < 0.9 && extensions < 4)
        {
            extensions++;
            silenceTimer?.Cancel();
            silenceTimer = Job.After(0.5, SilenceFired);
            return;
        }
        VoiceLog.Write($"silence timer{(extensions > 0 ? $" (after {extensions} waits for the voice)" : "")}");
        // (Long talk is not waited for. When the user is still talking, it is cut at
        // their last breath and not in the middle of what they are saying now.)
        if (Partial.Length == 0 && !Continuous) Finish(""); else End(cut: Continuous && MicLevel.Shared.SinceVoice < 0.5);
    }

    /// <summary>Asks for the whole text of the utterance. It comes within a tenth of a
    /// second; if it does not, what was shown counts.</summary>
    private void End(bool cut)
    {
        if (session is not { } mine) return;
        silenceTimer?.Cancel();
        ending = true;
        engine.End(cut);
        endTimer?.Cancel();
        endTimer = Job.After(2, () => { if (ending && session == mine) { VoiceLog.Write("the last words did not come"); Whole(mine, Partial, null); } });
    }

    /// <summary>The utterance is over and this is all of it. Always-on: it is handed over
    /// and listening goes on.</summary>
    private void Whole(Session from, string text, DateTime? began)
    {
        if (!ending) return;
        ending = false;
        endTimer?.Cancel();
        // (When the lanes agree on nothing, what the user saw is what was said.)
        text = (text.Trim().Length > 0 ? text : Partial).Trim();
        if (began is not null) LastSpeechBegan = began;
        if (!from.Continuous) { Finish(text); return; }
        utteranceStart = null;
        Partial = "";
        if (text.Length > 0) from.OnFinal(text);
    }

    /// <summary>Ends listening and delivers what was heard.</summary>
    public void StopListening()
    {
        if (!IsListening || session is not { } mine) return;
        // In the middle of a request to Kitte, the last word may still be on its way.
        if (mine.Continuous || Partial.Length == 0 && MicLevel.Shared.SinceVoice > 1.5) { Finish(Partial); return; }
        mine.Leaving = Partial;
        Leave(last: true);
        _ = Job.After(1, () => { if (mine.Leaving is { } shown) Deliver(mine, shown); });
    }

    private void Finish(string text)
    {
        if (!IsListening || session is not { } mine) return;
        mine.Leaving = text;
        Leave(last: false);
        Deliver(mine, text);
    }

    private void Leave(bool last)
    {
        utteranceStart = null;
        session = null;
        ending = false;
        IsListening = false;
        Continuous = false;
        Hush();
        engine.Stop(last);
    }

    /// <summary>Once for each time of listening.</summary>
    private void Deliver(Session from, string text)
    {
        if (from.Leaving is null) return;
        from.Leaving = null;
        text = text.Trim();
        // (Unless listening has begun anew meanwhile.)
        if (session is null) Partial = "";
        if (text.Length > 0) from.OnFinal(text);
        from.OnEnd?.Invoke();
    }
}

/// <summary>The microphone's loudness right now, 0…1 (for the glow around the kite).
/// Written by the microphone's thread, read by the screen.</summary>
public sealed class MicLevel
{
    public static readonly MicLevel Shared = new();
    private readonly Lock gate = new();
    private double value;
    private DateTime at = DateTime.MinValue;

    private double floor = -60;
    private DateTime voiceAt = DateTime.MinValue;
    /// <summary>The last eight seconds, to tell the room from the words.</summary>
    private readonly Queue<double> lately = new();

    /// <summary>How loud it is between the words, dB.</summary>
    public double Room
    {
        get
        {
            double[] levels;
            lock (gate) levels = [.. lately];
            if (levels.Length < 25) return -100;
            Array.Sort(levels);
            return levels[levels.Length / 10];
        }
    }

    /// <summary>True when it sounds like a voice.</summary>
    /// <param name="seconds">How long the piece is.</param>
    /// <param name="louder">How much a quiet microphone is made louder, dB.</param>
    /// <param name="stir">Anything that stands out of the room at all.</param>
    public bool Set(double db, double seconds, double louder, out bool stir)
    {
        // -55 dB (a quiet room) … -15 dB (talking close): 0 … 1.
        var v = Math.Clamp((db + 55) / 40, 0, 1);
        lock (gate)
        {
            value = v;
            at = DateTime.UtcNow;
            // The room's own level, followed slowly (within about two seconds);
            // a voice stands well above it.
            if (db < floor) floor = db; else floor += (db - floor) * (1 - Math.Exp(-seconds / 2.1));
            var voice = db > floor + 10 && db + louder > -52;
            stir = voice || db > floor + 6 && db + louder > -65;
            if (voice) voiceAt = at;
            lately.Enqueue(db);
            if (lately.Count > 200) lately.Dequeue();
            return voice;
        }
    }

    /// <summary>Seconds since the microphone last heard something like a voice.</summary>
    public double SinceVoice { get { lock (gate) return (DateTime.UtcNow - voiceAt).TotalSeconds; } }

    /// <summary>0 once the microphone has been silent (or off) for a moment.</summary>
    public double Current { get { lock (gate) return (DateTime.UtcNow - at).TotalSeconds < 0.3 ? value : 0; } }
}

/// <summary>What the microphone's thread does with every piece of sound: measures it and
/// hands it to the recogniser. No sound is kept here.</summary>
public sealed class SoundSink
{
    private readonly Lock gate = new();
    private MicMix mix = new();
    /// <summary>What came in since the microphone opened.</summary>
    private DateTime openedAt = DateTime.UtcNow;
    private double peak = -200, voiceSeconds;
    private double[] loudest = [];
    private int used;
    /// <summary>Seconds of voice since the last words, and of quiet since that voice.</summary>
    private double unread, quiet;

    public void WordsCame() { lock (gate) (unread, quiet) = (0, 0); }
    public double VoiceSinceWords { get { lock (gate) return unread; } }

    /// <summary>The microphone was opened (again).</summary>
    public void Opened() { lock (gate) { (mix, loudest, used, openedAt, peak, voiceSeconds) = (new(), [], 0, DateTime.UtcNow, -200, 0); (unread, quiet) = (0, 0); } }

    public (double Seconds, double Peak, double Voice) SinceOpened
    {
        get { lock (gate) return ((DateTime.UtcNow - openedAt).TotalSeconds, peak, voiceSeconds); }
    }

    /// <summary>For the log: numbers only.</summary>
    public string ChannelsLine
    {
        get { lock (gate) return $"microphone: {loudest.Length} channels, loudest {loudest.Select(l => ((int)l).Plain()).Joined("/")} dB, using {used + 1}, voice {voiceSeconds.Plain("0.0")} s"; }
    }

    private double levelSum, pitchSum;
    private int levelCount, pitchCount;

    private static double Level(float[] samples)
    {
        double sum = 0;
        foreach (var s in samples) sum += s * s;
        return 20 * Math.Log10(Math.Max(Math.Sqrt(sum / Math.Max(1, samples.Length)), 1e-7));
    }

    public void Append(float[][] channels, DateTime ended)
    {
        var levels = channels.Select(Level).ToArray();
        var seconds = channels[0].Length / (double)Microphone.Rate;
        int channel;
        float gain;
        lock (gate)
        {
            // Two channels become the one that hears best. A device with one is
            // counted twice: on a PC a quiet microphone is common, and it is
            // then made louder in the same way.
            (channel, gain) = mix.Next(levels.Length > 1 ? levels : [levels[0], levels[0]], seconds);
            if (levels.Length == 1) channel = 0;
            used = channel;
            loudest = loudest.Length == levels.Length ? loudest.Zip(levels, Math.Max).ToArray() : levels;
        }
        var samples = channels[channel];
        var db = levels[channel];
        // The level is measured as it came: it is what is learned about how the
        // user talks to Kitte, and what the light around the kite shows.
        var voice = MicLevel.Shared.Set(db, seconds, 20 * Math.Log10(gain), out var stir);
        var louder = gain > 1 ? Array.ConvertAll(samples, s => Math.Clamp(s * gain, -1, 1)) : samples;
        SpeechEngine.Shared.Feed(new SoundPiece(louder, voice, stir, ended));
        var pitch = voice ? Pitch(samples) : null;
        lock (gate)
        {
            peak = Math.Max(peak, db);
            if (voice) { voiceSeconds += seconds; unread += seconds; quiet = 0; }
            // Six quiet seconds: whoever spoke has given up, or was not speaking to Kitte.
            else if ((quiet += seconds) > 6) (unread, quiet) = (0, 0);
            // Loudness of the speech (pieces above a quiet gate), for learning
            // how the user sounds when talking to Kitte.
            if (db > -55) { levelSum += db; levelCount++; }
            if (pitch is { } p) { pitchSum += p; pitchCount++; }
        }
    }

    /// <summary>How high the voice is, or nothing when there is no clear tone in it: the
    /// logarithm of its frequency over 200 Hz, as Apple's recogniser counts it.
    /// (sherpa-onnx does not measure it.) Found by sliding the sound over itself.</summary>
    internal static double? Pitch(float[] samples)
    {
        // Every second sample is enough for 70 to 400 Hz.
        const double rate = Microphone.Rate / 2.0;
        var n = samples.Length / 2;
        var x = new float[n];
        float mean = 0;
        for (var i = 0; i < n; i++) { x[i] = (samples[2 * i] + samples[2 * i + 1]) / 2; mean += x[i]; }
        mean /= Math.Max(1, n);
        for (var i = 0; i < n; i++) x[i] -= mean;
        int least = (int)(rate / 400), most = Math.Min((int)(rate / 70), n - 80), best = 0;
        double strongest = 0;
        var like = new double[Math.Max(0, most) + 1];
        for (var lag = least; lag <= most; lag++)
        {
            double both = 0, a = 1e-9, b = 1e-9;
            for (var i = 0; i + lag < n; i++) { both += x[i] * x[i + lag]; a += x[i] * x[i]; b += x[i + lag] * x[i + lag]; }
            like[lag] = both / Math.Sqrt(a * b);
            if (like[lag] > strongest) (strongest, best) = (like[lag], lag);
        }
        if (strongest < 0.6) return null;
        // Two periods look as alike as one: the first one that is nearly as good is meant.
        for (var lag = least + 1; lag < best; lag++)
            if (like[lag] > strongest * 0.9 && like[lag] >= like[lag - 1] && like[lag] >= like[lag + 1]) { best = lag; break; }
        return Math.Log(rate / best / 200);
    }

    /// <summary>How the speech since the last call sounded; starts a new window.</summary>
    public SpeechProfile TakeProfile()
    {
        lock (gate)
        {
            var profile = new SpeechProfile(Level: levelCount >= 3 ? levelSum / levelCount : null, Pitch: pitchCount >= 3 ? pitchSum / pitchCount : null);
            (levelSum, levelCount, pitchSum, pitchCount) = (0, 0, 0, 0);
            return profile;
        }
    }
}
