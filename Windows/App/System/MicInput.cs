using System.Runtime.InteropServices;

namespace Kitte.App;

/// <summary>The loudness of the microphone Windows uses now. Nothing is recorded here.</summary>
public static unsafe class MicInput
{
#if KITTE_TEST_HOOKS
    /// <summary>Only for drawn pictures: a microphone on a PC that has none.</summary>
    private static double? drawn = double.TryParse(Environment.GetEnvironmentVariable("KITTE_MIC_SHOWN"), out var percent) ? percent / 100 : null;
#endif

    /// <summary>0…1, or null when this microphone has no loudness Windows controls.</summary>
    public static double? Level
    {
        get
        {
#if KITTE_TEST_HOOKS
            if (drawn is not null) return drawn;
#endif
            double? level = null;
            With(volume =>
            {
                float now = 0;
                // IAudioEndpointVolume.GetMasterVolumeLevelScalar
                if (((delegate* unmanaged[Stdcall]<nint, float*, int>)(*(nint**)volume)[9])(volume, &now) >= 0) level = Math.Clamp(now, 0, 1);
            });
            return level;
        }
    }

    /// <summary>False when it could not be changed.</summary>
    public static bool Set(double level)
    {
        var to = (float)Math.Clamp(level, 0, 1);
#if KITTE_TEST_HOOKS
        if (drawn is not null) { drawn = to; return true; }
#endif
        var done = false;
        // IAudioEndpointVolume.SetMasterVolumeLevelScalar
        With(volume => done = ((delegate* unmanaged[Stdcall]<nint, float, Guid*, int>)(*(nint**)volume)[7])(volume, to, null) >= 0);
        return done;
    }

    /// <summary>The volume of the default microphone, for as long as it is needed. Without a
    /// microphone nothing is called.</summary>
    private static void With(Action<nint> use)
    {
        var enumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"); // MMDeviceEnumerator
        var asEnumerator = new Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"); // IMMDeviceEnumerator
        var asVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A"); // IAudioEndpointVolume
        nint devices = 0, device = 0, volume = 0;
        try
        {
            if (StartMenu.CoCreateInstance(&enumerator, 0, 1 /* in process */, &asEnumerator, &devices) < 0 || devices == 0) return;
            // GetDefaultAudioEndpoint: what is recorded from, as "the default device" (what Microphone opens)
            if (((delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)(*(nint**)devices)[4])(devices, 1, 0, &device) < 0 || device == 0) return;
            // Activate
            if (((delegate* unmanaged[Stdcall]<nint, Guid*, uint, nint, nint*, int>)(*(nint**)device)[3])(device, &asVolume, 1, 0, &volume) < 0 || volume == 0) return;
            use(volume);
        }
        finally
        {
            if (volume != 0) Marshal.Release(volume);
            if (device != 0) Marshal.Release(device);
            if (devices != 0) Marshal.Release(devices);
        }
    }
}
