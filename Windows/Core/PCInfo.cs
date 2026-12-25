using System.Globalization;
using System.Runtime.InteropServices;

namespace Kitte.Core;

/// <summary>A disk as the user knows it. Sizes in bytes.</summary>
public sealed record PCDisk(string Name, double Free, double Total);

/// <summary><paramref name="MinutesLeft"/>: null when Windows does not know (or on power).</summary>
public sealed record PCBattery(int Percent, bool Charging, bool OnPower, int? MinutesLeft);

/// <summary>What <see cref="PCInfo"/> asks Windows. The app implements it; every answer
/// may be null when Windows has none. Called off or on the main thread, so it
/// must be quick and never throw.</summary>
public interface IPCFacts
{
    /// <summary>"Windows 11 Pro 24H2 (build 26100.2314)".</summary>
    string System { get; }
    /// <summary>The maker and model of the PC, "LENOVO ThinkPad X1".</summary>
    string? Model { get; }
    /// <summary>Installed memory, in bytes.</summary>
    double Memory { get; }
    int Processors { get; }
    /// <summary>The disk Windows is on.</summary>
    PCDisk? Disk { get; }
    /// <summary>Null on a PC without one.</summary>
    PCBattery? Battery { get; }
    /// <summary>Seconds since Windows started.</summary>
    double Uptime { get; }
    bool BatterySaver { get; }
}

/// <summary>Quick facts about this PC, read directly (no screen, no Terminal), so
/// "how much space is left?" or "how's the battery?" is answered at once.
/// (Unlike macOS, Windows tells no program that the computer is hot.)</summary>
public static class PCInfo
{
    /// <summary>Set once by the app. Without it only what .NET itself knows is told.</summary>
    public static IPCFacts Reader { get; set; } = new PlainFacts();

    public static string Summary()
    {
        var p = Reader;
        var lines = new List<string> { p.System };
        if (p.Model is { Length: > 0 } model) lines.Add($"Model: {model}");
        lines.Add($"Memory: {Gb(p.Memory)} RAM, {p.Processors.Plain()} CPU cores");
        if (p.Disk is { } d) lines.Add($"Disk \"{d.Name}\": {Gb(d.Free)} free of {Gb(d.Total)}");
        if (p.Battery is { } battery) lines.Add(Told(battery));
        var up = (long)p.Uptime;
        lines.Add(string.Create(CultureInfo.InvariantCulture, $"Up for {up / 86400} d {up % 86400 / 3600} h {up % 3600 / 60} min"));
        if (p.BatterySaver) lines.Add("Battery saver is on");
        return lines.Joined("\n");
    }

    /// <summary>In units of 1024, as Windows itself shows disks and memory.</summary>
    internal static string Gb(double bytes)
    {
        var g = bytes / (1024.0 * 1024 * 1024);
        return g >= 100 ? Math.Round(g, MidpointRounding.AwayFromZero).Plain("0") + " GB" : g.Plain("0.0") + " GB";
    }

    internal static string Told(PCBattery b)
    {
        var s = $"Battery: {b.Percent.Plain()}%" + (b.Charging ? ", charging" : b.OnPower ? ", on power" : ", on battery");
        if (!b.OnPower && b.MinutesLeft is > 0 and var mins) s += $", about {(mins / 60).Plain()} h {(mins % 60).Plain()} min left";
        return s;
    }

    private sealed class PlainFacts : IPCFacts
    {
        public string System => RuntimeInformation.OSDescription;
        public string? Model => null;
        public double Memory => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        public int Processors => Environment.ProcessorCount;
        public PCDisk? Disk
        {
            get
            {
                try
                {
                    var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    var d = new DriveInfo(Path.GetPathRoot(home) is { Length: > 0 } root ? root : home);
                    return new PCDisk(d.Name, d.AvailableFreeSpace, d.TotalSize);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
            }
        }
        public PCBattery? Battery => null;
        public double Uptime => Environment.TickCount64 / 1000.0;
        public bool BatterySaver => false;
    }
}
