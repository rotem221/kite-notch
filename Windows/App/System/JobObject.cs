using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Kitte.App;

/// <summary>The programs Kitte starts end with Kitte, also when Kitte crashes or is ended in
/// Task Manager: Windows closes the group they are in with its last owner. (On
/// macOS they notice by themselves that nobody writes to them any more.)</summary>
public static partial class JobObject
{
    private static readonly nint job = Make();

    /// <summary>Puts a program, and all that it starts, into the group. Kitte itself is not
    /// in it, so the installer of an update lives on when Kitte closes.</summary>
    public static void Keep(Process child)
    {
        try { if (job == 0 || !AssignProcessToJobObject(job, child.Handle)) VoiceLog.Write("a helper program was not tied to Kitte"); }
        // It has already ended.
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    private static nint Make()
    {
        var made = CreateJobObject(0, 0);
        if (made == 0) return 0;
        var limits = new Limits { Flags = KillOnClose };
        return SetInformationJobObject(made, ExtendedLimits, in limits, Marshal.SizeOf<Limits>()) ? made : 0;
    }

    private const uint KillOnClose = 0x2000;
    private const int ExtendedLimits = 9;

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint LeastMemory, MostMemory;
        public uint Processes;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW")] private static partial nint CreateJobObject(nint security, nint name);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetInformationJobObject(nint job, int kind, in Limits limits, int size);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AssignProcessToJobObject(nint job, nint process);
}
