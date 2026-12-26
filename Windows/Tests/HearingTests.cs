namespace Kitte.Tests;

/// <summary>Hearing while another app has the microphone.</summary>
public sealed class HearingTests
{
    [Test] public void OneChannelStaysAsItIs() => Same(new MicMix().Next([-60], 0.02), (0, 1f));

    [Test] public void ASilentFirstChannelIsNotUsed()
    {
        var m = new MicMix();
        Same(m.Next([-140, -40, -42], 0.02).Channel, 1);
        // A small difference does not switch; a clear one does, soon.
        for (var i = 0; i < 50; i++) m.Next([-140, -42, -40], 0.02);
        Same(m.Channel, 1);
        for (var i = 0; i < 50; i++) m.Next([-140, -140, -40], 0.02);
        Same(m.Channel, 2);
    }

    [Test] public void QuietIsMadeLouderAndLoudIsLeft()
    {
        var m = new MicMix();
        Expect(m.Next([-48, -48, -48], 0.02).Gain > 9);
        Same(m.Next([-20, -20, -20], 0.02).Gain, 1f);
        // The room between words does not come up at once.
        for (var i = 0; i < 100; i++) m.Next([-60, -60, -60], 0.02);
        Same(m.Next([-60, -60, -60], 0.02).Gain, 1f);
    }

    [Test] public void TroubleIsSaidOnlyWhenThereIsSome()
    {
        Expect(HearingTrouble.Now(open: 2, peak: -140, voice: 0, words: false) is null);
        Expect(HearingTrouble.Now(open: 5, peak: -140, voice: 0, words: false) == HearingTrouble.Silent);
        Expect(HearingTrouble.Now(open: 60, peak: -50, voice: 1, words: false) is null);   // nobody spoke
        Expect(HearingTrouble.Now(open: 9, peak: -30, voice: 5, words: false) == HearingTrouble.NoWords);
        Expect(HearingTrouble.Now(open: 60, peak: -30, voice: 40, words: true) is null);
    }

    // The microphone that another app turned down.

    [Test] public void RaisingIsOfferedOnlyWhenItWasTurnedDown()
    {
        Expect(MicVolume.IsLow(0.47));
        Expect(MicVolume.IsLow(0));
        Expect(!MicVolume.IsLow(0.82));
        Expect(!MicVolume.IsLow(MicVolume.Good));
        // A microphone Windows does not control.
        Expect(!MicVolume.IsLow(null));
    }

    [Test] public void APercentIsALoudness()
    {
        Same(MicVolume.Level(percent: 80), 0.8);
        Same(MicVolume.Level(percent: 100), 1.0);
        Expect(MicVolume.Level(percent: 0) is null);
        Expect(MicVolume.Level(percent: 180) is null);
        Expect(MicVolume.Level(percent: double.NaN) is null);
        Same(MicVolume.Percent(0.470588), 47);
    }

    [Test] public void TheToolIsOffered() => Expect(KitteTools.All.Any(t => t.Name == KitteTools.MicrophoneVolume));
}
