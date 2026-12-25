namespace Kitte.Core;

/// <summary>Names under which Kitte keeps things on people's PCs. They are from when it was called
/// Kite and stay as they are: with another one the key, the memory or the open Kitte is not found.
/// installer\Kitte.iss has the same ones.</summary>
public static class KeptNames
{
    /// <summary>The folder in AppData: settings, memory and history, and the speech files.</summary>
    public const string Folder = "Kite";
    /// <summary>Before the name of each key in Windows Credential Manager.</summary>
    public const string Keys = "Kite/";
    /// <summary>Opening with Windows.</summary>
    public const string StartsWithWindows = "Kite";
    /// <summary>Held for as long as Kitte runs.</summary>
    public const string OneKitte = "KiteForWindows";
}
