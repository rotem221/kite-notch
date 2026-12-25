; The installer of Kite for Windows, for Inno Setup 6.3 or later
; (https://jrsoftware.org/isdl.php). tools\build.ps1 runs it; by hand:
;
;   ISCC /DAppVersion=1.0.0 /DX64="C:\...\win-x64" [/DArm64="C:\...\win-arm64"] Kite.iss
;
; /DOutput=folder     where Kite-Setup.exe is written (else: beside the folder of the program)
; /DSignTool=name     signs the installer and the uninstaller with the sign tool of that
;                     name, given to ISCC with /Sname="signtool.exe sign ... $f"
; /DSite=https://...  the address shown in Settings > Apps
;
; It installs for the one person, without an administrator. Start with Windows
; is a switch in Kite itself, and is not touched here. An update runs it with
; /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /WaitFor=<process id of Kite>: it waits
; for that Kite to close, replaces it, and opens the new one.

#ifndef X64
  #error The folder of the program is missing: /DX64="...\win-x64". tools\build.ps1 gives it.
#endif
#ifndef AppVersion
  #error The version is missing: /DAppVersion=1.0.0. tools\build.ps1 gives it.
#endif
#if !FileExists(AddBackslash(X64) + "Kite.exe")
  #error There is no Kite.exe in the folder given as X64.
#endif
#ifdef Arm64
  #if !FileExists(AddBackslash(Arm64) + "Kite.exe")
    #error There is no Kite.exe in the folder given as Arm64.
  #endif
#endif
#ifndef Output
  #define Output AddBackslash(X64) + ".."
#endif

[Setup]
AppId={{6E0B6B0C-6C0B-4C55-9E0D-2B9C1B7F4A51}
AppName=Kite
AppVersion={#AppVersion}
AppVerName=Kite {#AppVersion}
AppPublisher=the Kite authors
AppCopyright=(c) 2026 the Kite authors. GPL-3.0
#ifdef Site
AppPublisherURL={#Site}
#endif
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Kite Setup
; Only for this person: no administrator, and so nothing to ask for.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Kite
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=no
; Windows 10 2004: the first that can leave Kite's own windows out of captures.
MinVersion=10.0.19041
#ifdef Arm64
ArchitecturesAllowed=x64compatible or arm64
ArchitecturesInstallIn64BitMode=x64compatible or arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
; Kite updates itself with a file called exactly Kite-Setup.exe.
OutputBaseFilename=Kite-Setup
OutputDir={#Output}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\App\Assets\Kite.ico
UninstallDisplayIcon={app}\Kite.exe
UninstallDisplayName=Kite
ShowLanguageDialog=auto
; A running Kite is closed by Windows, and opened again by the lines under [Run].
CloseApplications=force
RestartApplications=no
#ifdef SignTool
SignTool={#SignTool}
SignedUninstaller=yes
#endif

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "he"; MessagesFile: "compiler:Languages\Hebrew.isl"

[CustomMessages]
en.OpenKite=Open Kite
he.OpenKite=לפתוח את Kite
en.StillOpen=Kite is open. Right-click its icon by the clock, choose Quit Kite, and then press OK.
he.StillOpen=Kite פתוח. לוחצים עם הכפתור הימני על הסמל שלו ליד השעון, בוחרים ״צא מ-Kite״, ואז לוחצים על אישור.
en.DeleteData=Also delete what Kite remembers, its settings, its history and your API key?%n%nNo: they stay on this PC, for the next time you install Kite.
he.DeleteData=למחוק גם את מה ש-Kite זוכר, את ההגדרות, את ההיסטוריה ואת מפתח ה-API?%n%nלא: הם נשארים במחשב, לפעם הבאה שתתקינו את Kite.

[InstallDelete]
; What an older version had and this one has not.
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.json"
Type: files; Name: "{app}\*.txt"

[Files]
#ifdef Arm64
Source: "{#AddBackslash(X64)}*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: not IsArm64
Source: "{#AddBackslash(Arm64)}*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: IsArm64
#else
Source: "{#AddBackslash(X64)}*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
#endif

[Icons]
Name: "{userprograms}\Kite"; Filename: "{app}\Kite.exe"

[Run]
Filename: "{app}\Kite.exe"; Description: "{cm:OpenKite}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Kite.exe"; Flags: nowait; Check: IsUpdate

[UninstallDelete]
; The speech files: fetched by Kite, and fetched again if it is ever installed again.
Type: filesandordirs; Name: "{localappdata}\Kite\Speech"
Type: dirifempty; Name: "{localappdata}\Kite"
Type: dirifempty; Name: "{app}"

[Code]
const
  Synchronize = $00100000;
  { Held by Kite for as long as it runs (App\Program.cs). }
  OneKite = 'KiteForWindows';

function OpenProcess(Access: Cardinal; Inherit: BOOL; Id: Cardinal): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function WaitForSingleObject(What: THandle; Milliseconds: Cardinal): Cardinal;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(What: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

{ Started by Kite itself, to replace it. }
function IsUpdate: Boolean;
begin
  Result := StrToIntDef(ExpandConstant('{param:WaitFor|0}'), 0) > 0;
end;

function InitializeSetup: Boolean;
var
  Kite: THandle;
begin
  Result := True;
  if not IsUpdate then
    Exit;
  Kite := OpenProcess(Synchronize, False, StrToIntDef(ExpandConstant('{param:WaitFor|0}'), 0));
  if Kite <> 0 then
  begin
    { It closes with its short sound, and lets its brain go first. }
    WaitForSingleObject(Kite, 60000);
    CloseHandle(Kite);
  end;
end;

function InitializeUninstall: Boolean;
begin
  Result := True;
  while Result and CheckForMutexes(OneKite) do
    if UninstallSilent then
      Result := False
    else
      Result := MsgBox(CustomMessage('StillOpen'), mbInformation, MB_OKCANCEL) = IDOK;
end;

{ Kept by Windows, one for each brain (App\System\CredentialVault.cs). }
procedure DeleteKey(Brain: String);
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\cmdkey.exe'), '/delete:Kite/' + Brain, '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Run: String;
begin
  if Step <> usPostUninstall then
    Exit;
  { "Start with Windows", if it was turned on in Kite. }
  Run := 'Software\Microsoft\Windows\CurrentVersion\';
  RegDeleteValue(HKEY_CURRENT_USER, Run + 'Run', 'Kite');
  RegDeleteValue(HKEY_CURRENT_USER, Run + 'Explorer\StartupApproved\Run', 'Kite');
  { Kept, unless the person says otherwise: the second button is the one Enter presses. }
  if UninstallSilent then
    Exit;
  if MsgBox(CustomMessage('DeleteData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
  begin
    DelTree(ExpandConstant('{userappdata}\Kite'), True, True, True);
    DeleteKey('claudeCode');
    DeleteKey('codex');
  end;
end;
