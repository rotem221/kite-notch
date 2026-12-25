using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Kitte.App;

/// <summary>Which other apps are recording from a microphone right now (a Teams,
/// Zoom or Meet call…). Windows notes it in the registry for its own privacy
/// page: an app that holds the microphone has no time at which it stopped.</summary>
public static partial class MicUsage
{
    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    /// <summary>The apps' <c>AppId</c>s ("ms-teams.exe"), without Kitte and the parts of Windows.</summary>
    public static IReadOnlyList<string> OtherAppsUsingInput()
    {
        var names = new List<string>();
        void Add(string? id) { if (id is not null && !names.Contains(id)) names.Add(id); }
        try
        {
            using var store = Registry.CurrentUser.OpenSubKey(Store);
            if (store is null) return names;
            foreach (var family in store.GetSubKeyNames())
            {
                if (family == "NonPackaged") continue;
                using var app = store.OpenSubKey(family);
                if (Holds(app)) Add(ProgramOf(family));
            }
            using var plain = store.OpenSubKey("NonPackaged");
            foreach (var name in plain?.GetSubKeyNames() ?? [])
            {
                using var app = plain!.OpenSubKey(name);
                // The whole path, with # where the backslashes were.
                if (Holds(app)) Add(Running(name.Replace('#', '\\')));
            }
        }
        // (Also a program that ends while it is looked at.)
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        return names;
    }

    private static bool Holds(RegistryKey? app) =>
        app?.GetValue("LastUsedTimeStart") is long and not 0 && app.GetValue("LastUsedTimeStop") is long and 0;

    /// <summary>A program that crashed, or a PC that lost its power, leaves "still
    /// holds it" behind: only a program that runs counts.</summary>
    private static string? Running(string path)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        // The parts of Windows (dictation's listener…) are left out.
        if (path.StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase)) return null;
        var file = Path.GetFileName(path).Lower();
        if (file.Length == 0 || string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) || file is "kitte.exe" or "kite.exe") return null;
        var all = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file));
        foreach (var p in all) p.Dispose();
        return all.Length > 0 ? file : null;
    }

    /// <summary>The program of a Store app that runs now, by the name of its package.</summary>
    private static string? ProgramOf(string family)
    {
        // (Asked every few seconds during a call: the first answer is kept while it still runs.)
        if (known.TryGetValue(family, out var before) && Running(before) is { } still) return still;
        string? found = null;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (found is not null || p.Id == Environment.ProcessId) continue;
                var handle = OpenProcess(QueryLimited, false, p.Id);
                if (handle == 0) continue;
                try
                {
                    var size = 256u;
                    var text = new char[size];
                    if (GetPackageFamilyName(handle, ref size, text) == 0 && size > 1
                        && string.Equals(new string(text, 0, (int)size - 1), family, StringComparison.OrdinalIgnoreCase)) found = p.ProcessName.Lower() + ".exe";
                }
                finally { CloseHandle(handle); }
            }
        }
        if (found is not null) known[family] = found;
        return found;
    }
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> known = new();

    private const uint QueryLimited = 0x1000;
    [LibraryImport("kernel32.dll")] private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int GetPackageFamilyName(nint process, ref uint size, [Out] char[] name);
}
