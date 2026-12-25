using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Kitte.App;

/// <summary>The API key, in Windows' own safe (Credential Manager): encrypted for this
/// user on this PC, and never carried to another one. (The Mac's Keychain.) The
/// key is never logged, and no error holds it.</summary>
public sealed partial class CredentialVault : IKeyStore
{
    public static readonly CredentialVault Shared = new();

    /// <summary>A run with a data folder of its own (a check) has keys of its own too,
    /// by the same rule as <c>JSONFileStore.ApplicationSupport</c>.</summary>
    private static string Target(string name)
    {
#if KITTE_TEST_HOOKS
        const bool movable = true;
#else
        var movable = !JSONFileStore.IsApp;
#endif
        return (movable && Environment.GetEnvironmentVariable("KITTE_DATA") is { Length: > 0 } ? "Kitte test/" : KeptNames.Keys) + name;
    }

    public string? Read(string name)
    {
        if (!CredRead(Target(name), Generic, 0, out var found)) return null;
        try
        {
            var c = Marshal.PtrToStructure<Credential>(found);
            if (c.Blob == 0 || c.BlobSize is 0 or > MostBytes) return null;
            var bytes = new byte[c.BlobSize];
            Marshal.Copy(c.Blob, bytes, 0, bytes.Length);
            var key = Encoding.UTF8.GetString(bytes);
            CryptographicOperations.ZeroMemory(bytes);
            return key;
        }
        finally { CredFree(found); }
    }

    /// <summary>Nothing, or an empty text, removes it.</summary>
    public bool Write(string? key, string name)
    {
        // Not there to be removed: that is what was wanted.
        if (string.IsNullOrEmpty(key)) return CredDelete(Target(name), Generic, 0) || Marshal.GetLastPInvokeError() == NotFound;
        var bytes = Encoding.UTF8.GetBytes(key);
        nint target = 0, user = 0, blob = 0;
        try
        {
            if (bytes.Length > MostBytes) return false;
            target = Marshal.StringToCoTaskMemUni(Target(name));
            user = Marshal.StringToCoTaskMemUni("Kite");
            blob = Marshal.AllocCoTaskMem(bytes.Length);
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var c = new Credential { Type = Generic, TargetName = target, BlobSize = (uint)bytes.Length, Blob = blob, Persist = LocalMachine, UserName = user };
            return CredWrite(in c, 0);
        }
        finally
        {
            // No copy of the key stays in memory that was given back.
            CryptographicOperations.ZeroMemory(bytes);
            if (blob != 0) Marshal.Copy(bytes, 0, blob, bytes.Length);
            Marshal.FreeCoTaskMem(blob);
            Marshal.FreeCoTaskMem(target);
            Marshal.FreeCoTaskMem(user);
        }
    }

    private const uint Generic = 1, LocalMachine = 2, MostBytes = 5 * 512;
    private const int NotFound = 1168;

    /// <summary>CREDENTIALW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags, Type;
        public nint TargetName, Comment;
        /// <summary>Two halves of a time, so that nothing is moved for it.</summary>
        public uint WrittenLow, WrittenHigh;
        public uint BlobSize;
        public nint Blob;
        public uint Persist, AttributeCount;
        public nint Attributes, TargetAlias, UserName;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CredRead(string target, uint type, uint flags, out nint credential);
    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CredWrite(in Credential credential, uint flags);
    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CredDelete(string target, uint type, uint flags);
    [LibraryImport("advapi32.dll")] private static partial void CredFree(nint credential);
}
