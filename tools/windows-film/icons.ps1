# Takes the icons and the wallpaper of the Windows it runs on, for render.mjs:
#   .\icons.ps1 <folder>
# They are Microsoft's. They are used only inside the finished films, and stay out of this repository.
param([Parameter(Mandatory)] [string] $To)
New-Item $To -ItemType Directory -Force | Out-Null; $To = (Resolve-Path $To).Path
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class ShellIcon {
  [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IFactory { [PreserveSig] int GetImage(Size s, int f, out IntPtr h); }
  [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string n, IntPtr b, [In] ref Guid g, [MarshalAs(UnmanagedType.Interface)] out IFactory o);
  [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
  public static bool Save(string name, string file) {
    var g = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"); IFactory f; SHCreateItemFromParsingName(name, IntPtr.Zero, ref g, out f);
    IntPtr h; if (f.GetImage(new Size(256, 256), 4, out h) != 0) return false;
    using (var a = Image.FromHbitmap(h)) {
      var d = a.LockBits(new Rectangle(0, 0, a.Width, a.Height), ImageLockMode.ReadOnly, a.PixelFormat);
      using (var b = new Bitmap(a.Width, a.Height, d.Stride, PixelFormat.Format32bppPArgb, d.Scan0)) using (var c = new Bitmap(b)) c.Save(file, ImageFormat.Png);
      a.UnlockBits(d);
    }
    DeleteObject(h); return true;
  }
}
'@
$apps = @{}; (New-Object -ComObject Shell.Application).NameSpace('shell:AppsFolder').Items() | ForEach-Object { $apps[$_.Name] = $_.Path }
$wanted = @{ explorer = 'File Explorer'; edge = 'Microsoft Edge'; store = 'Microsoft Store'; outlook = 'Outlook'; todo = 'Microsoft To Do'; notepad = 'Notepad'; paint = 'Paint' }
foreach ($n in $wanted.Keys) { try { "$n $([ShellIcon]::Save("shell:AppsFolder\$($apps[$wanted[$n]])", "$To\$n.png"))" } catch { "$n failed: $_" } }
"bin $([ShellIcon]::Save('shell:RecycleBinFolder', "$To\bin.png"))"
foreach ($e in 'mp4', 'pdf') { $f = "$env:TEMP\sample.$e"; Set-Content $f 'x'; "$e $([ShellIcon]::Save($f, "$To\$e.png"))"; Remove-Item $f }
Copy-Item "$env:SystemRoot\Web\Wallpaper\Windows\img0.jpg" "$To\wallpaper.jpg"
