using System.Diagnostics;
using Microsoft.Win32;

namespace Kitte.App;

/// <summary>Opening Kitte when the PC starts. Windows keeps the choice (Settings ›
/// Apps › Startup), so it is always read from there, never saved here.</summary>
public sealed class LoginItem : Observable
{
    public static readonly LoginItem Shared = new();

    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// <summary>What the user chose in Settings or in Task Manager for each of them.</summary>
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Name = KeptNames.StartsWithWindows;

    public enum Standing { NotRegistered, Enabled, RequiresApproval }

    private Standing status = Read();
    public Standing Status { get => status; private set { if (Set(ref status, value)) { Changed(nameof(IsOn)); Changed(nameof(NeedsApproval)); } } }
    private bool failed;
    public bool Failed { get => failed; private set => Set(ref failed, value); }

    public bool IsOn => Status is Standing.Enabled or Standing.RequiresApproval;
    /// <summary>Turned off for Kitte in Windows' own list: only there can it be allowed.</summary>
    public bool NeedsApproval => Status == Standing.RequiresApproval;

    public void Refresh() => Status = Read();

    /// <summary>It starts with Windows, but from a file that is no longer there: Kitte was called Kite.exe before,
    /// or its folder was moved. What the user chose stays, and points here.</summary>
    public static void Mend()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Run, writable: true);
            if (key?.GetValue(Name) is string old && !System.IO.File.Exists(old.Trim().Trim('"'))) key.SetValue(Name, Command);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { }
    }

    public void Set(bool on)
    {
        Failed = false;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Run);
            if (on) key.SetValue(Name, Command); else key.DeleteValue(Name, throwOnMissingValue: false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { Failed = true; }
        Refresh();
        if (NeedsApproval) Failed = false;
    }

    public static void OpenSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { VoiceLog.Write("the startup page of Settings did not open"); }
    }

    private static string Command => $"\"{Environment.ProcessPath}\"";

    private static Standing Read()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(Run);
            if (run?.GetValue(Name) is not string) return Standing.NotRegistered;
            using var approved = Registry.CurrentUser.OpenSubKey(Approved);
            // An odd first byte: turned off there. (Nothing there: never touched, on.)
            return approved?.GetValue(Name) is byte[] { Length: > 0 } b && b[0] % 2 == 1 ? Standing.RequiresApproval : Standing.Enabled;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { return Standing.NotRegistered; }
    }
}
