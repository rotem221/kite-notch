using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Kitte.App;

/// <summary>What <see cref="PCInfo"/> tells about this PC, asked from Windows directly.
/// Quick, from any thread, and never throws.</summary>
public sealed class PCFacts : IPCFacts
{
    private const string Version = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", Machine = @"HARDWARE\DESCRIPTION\System\BIOS";

    public string System
    {
        get
        {
            var build = Value(Version, "CurrentBuildNumber") ?? Environment.OSVersion.Version.Build.Plain();
            var name = Value(Version, "ProductName") ?? "Windows";
            // Windows 11 still calls itself 10 there.
            if ((build.Whole() ?? 0) >= 22000) name = name.With("Windows 10", "Windows 11");
            var version = Value(Version, "DisplayVersion") ?? Value(Version, "ReleaseId");
            var update = Value(Version, "UBR");
            return name + (version is null ? "" : " " + version) + $" (build {build}{(update is null ? "" : "." + update)})";
        }
    }

    /// <summary>What makers leave there when they fill in nothing.</summary>
    private static readonly string[] Empty = ["system manufacturer", "system product name", "to be filled by o.e.m.", "default string", "o.e.m.", "not applicable", "none"];

    public string? Model
    {
        get
        {
            var parts = new[] { Value(Machine, "SystemManufacturer"), Value(Machine, "SystemProductName") }
                .OfType<string>().Where(s => s.Length > 0 && !Empty.Contains(s.Lower())).ToList();
            // "HP HP Laptop": the maker is often in the model too.
            if (parts.Count == 2 && parts[1].Lower().Starts(parts[0].Lower())) parts.RemoveAt(0);
            return parts.Count == 0 ? null : parts.Joined(" ");
        }
    }

    private static string? Value(string key, string name)
    {
        try
        {
            using var opened = Registry.LocalMachine.OpenSubKey(key);
            return opened?.GetValue(name) switch { string s when s.Trim().Length > 0 => s.Trim(), int n => n.Plain(), _ => null };
        }
        catch (Exception) { return null; }
    }

    public double Memory
    {
        get
        {
            var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            return GlobalMemoryStatusEx(ref m) ? m.TotalPhysical : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        }
    }

    public int Processors => Environment.ProcessorCount;

    public PCDisk? Disk
    {
        get
        {
            try
            {
                var disk = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) is { Length: > 0 } root ? root : @"C:\");
                var letter = disk.Name.TrimEnd('\\');
                string? label = null;
                try { label = disk.VolumeLabel; } catch (Exception) { }
                // As the file windows write it.
                return new PCDisk(string.IsNullOrWhiteSpace(label) ? letter : $"{label} ({letter})", disk.AvailableFreeSpace, disk.TotalSize);
            }
            catch (Exception) { return null; }
        }
    }

    public PCBattery? Battery
    {
        get
        {
            // 128: there is none; 255: Windows does not know.
            if (!GetSystemPowerStatus(out var p) || p.Battery == 255 || (p.Battery & 128) != 0 || p.Percent > 100) return null;
            return new PCBattery(p.Percent, Charging: (p.Battery & 8) != 0, OnPower: p.OnPower == 1, MinutesLeft: p.OnPower == 1 || p.SecondsLeft <= 0 ? null : p.SecondsLeft / 60);
        }
    }

    public double Uptime => Environment.TickCount64 / 1000.0; // GetTickCount64
    public bool BatterySaver => GetSystemPowerStatus(out var p) && p.Saver == 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus { public uint Length, Load; public ulong TotalPhysical, FreePhysical, TotalPage, FreePage, TotalVirtual, FreeVirtual, FreeExtended; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte OnPower, Battery, Percent, Saver; public int SecondsLeft, SecondsWhenFull; }
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern bool GetSystemPowerStatus(out PowerStatus status);
}
