namespace Kitte.App;

// The loudness of the microphone: another app turned it down, and Kitte offers to raise it.
public sealed partial class AppModel
{
    /// <summary>The microphone is turned down to this percent: "raise it?" waits for a yes.</summary>
    public int? MicOffer
    {
        get => micOffer;
        private set { Put(ref micOffer, value); if (value is not null) PillMinimized = false; }
    }
    private int? micOffer;
    private Job? micOfferTask;
    /// <summary>"No" holds until the microphone is turned on again.</summary>
    private bool micOfferRefused;

    /// <summary>For the log: a number only.</summary>
    private static string MicLevelLine => MicInput.Level is { } level ? $", microphone level {MicVolume.Percent(level)}%" : "";

    /// <summary>Another app turned the microphone down: Kitte asks to raise it. False
    /// when that is not the trouble, or something else waits for a yes.</summary>
    private bool OfferLouder()
    {
        if (MicInput.Level is not { } level || !MicVolume.IsLow(level) || micOfferRefused || IsRunning
            || PendingConfirmation is not null || PendingQuestion is not null || PendingMaybe is not null) return false;
        VoiceLog.Write($"microphone level {MicVolume.Percent(level)}%: offering to raise it");
        BubbleLine = null;
        MicOffer = MicVolume.Percent(level);
        Engage(20);
        Sounds.Play(InterfaceSound.Wait);
        micOfferTask?.Cancel();
        micOfferTask = Job.After(20, () => MicOffer = null);
        return true;
    }

    public void ResolveMicOffer(bool yes)
    {
        if (MicOffer is null) return;
        DropMicOffer();
        if (!yes) { micOfferRefused = true; return; }
        Engage();
        var now = SetMicrophone(MicVolume.Good);
        Voice.Refresh();
        if (now is { } percent) ShowOnScreen(Say($"העליתי את המיקרופון ל־{percent}%.", $"I raised the microphone to {percent}%."), anchor: null, seconds: 4);
        else TellNotHearing(Say("לא הצלחתי להעלות את המיקרופון. אפשר לעשות את זה בהגדרות Windows › מערכת › צליל › קלט.", "I could not raise the microphone. You can do it in Windows Settings › System › Sound › Input."));
    }

    /// <summary>Another question came up: a "yes" now is for that one.</summary>
    private void DropMicOffer()
    {
        micOfferTask?.Cancel();
        MicOffer = null;
    }

    /// <summary>The percent it is at now, or null when this microphone can't be set.</summary>
    private static int? SetMicrophone(double level)
    {
        if (!MicInput.Set(level) || MicInput.Level is not { } now) return null;
        VoiceLog.Write($"microphone level set to {MicVolume.Percent(now)}%");
        return MicVolume.Percent(now);
    }

    public string MicrophoneVolume(double? level)
    {
        if (MicInput.Level is not { } before) return "Windows does not control how loud this microphone is; it may have a button of its own.";
        if (level is not { } to) return $"The microphone is at {MicVolume.Percent(before)}%.";
        if (SetMicrophone(to) is not { } now) return $"It could not be changed; it is at {MicVolume.Percent(before)}%.";
        return $"The microphone was at {MicVolume.Percent(before)}% and is now at {now}%.";
    }

    #if KITTE_TEST_HOOKS
    /// <summary>Test hook: as if a voice came in faint.</summary>
    public void TestMicOffer() => OfferLouder();
    #endif
}
