; The installer of Kitte for Windows, for Inno Setup 6.7 or a later 6
; (https://jrsoftware.org/isdl.php). tools\build.ps1 runs it; by hand:
;
;   ISCC /DAppVersion=1.0.0 /DX64="C:\...\win-x64" [/DArm64="C:\...\win-arm64"] Kitte.iss
;
; /DOutput=folder     where Kitte-Setup.exe is written (else: beside the folder of the program)
; /DSignTool=name     signs the installer and the uninstaller with the sign tool of that
;                     name, given to ISCC with /Sname="signtool.exe sign ... $f"
; /DSite=https://...  the address shown in Settings > Apps
;
; It asks for whom to install: for the one person, without an administrator (what
; is suggested), or for everyone on the PC, and then Windows asks for one. The
; pictures are drawn by art\draw.sh. An update runs it with
; /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /WaitFor=<process id of Kitte>: it waits
; for that Kitte to close, replaces it, and opens the new one.
;
; Opened by hand where Kitte already is, it says so on its first page, asks nothing again,
; and replaces the files in the same folder (Inno Setup itself keeps to the same person or
; to everyone, by AppId). What Kitte remembers is elsewhere and is not touched.

#ifndef X64
  #error The folder of the program is missing: /DX64="...\win-x64". tools\build.ps1 gives it.
#endif
#ifndef AppVersion
  #error The version is missing: /DAppVersion=1.0.0. tools\build.ps1 gives it.
#endif
#if !FileExists(AddBackslash(X64) + "Kitte.exe")
  #error There is no Kitte.exe in the folder given as X64.
#endif
#ifdef Arm64
  #if !FileExists(AddBackslash(Arm64) + "Kitte.exe")
    #error There is no Kitte.exe in the folder given as Arm64.
  #endif
#endif
#ifndef Output
  #define Output AddBackslash(X64) + ".."
#endif

[Setup]
AppId={{6E0B6B0C-6C0B-4C55-9E0D-2B9C1B7F4A51}
AppName=Kitte
AppVersion={#AppVersion}
AppVerName=Kitte {#AppVersion}
AppPublisher=the Kitte authors
AppCopyright=(c) 2026 the Kitte authors. GPL-3.0
#ifdef Site
AppPublisherURL={#Site}
#endif
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Kitte Setup
; For this person, or for everyone: then Windows asks for an administrator.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
; {localappdata}\Programs\Kitte, or {commonpf}\Kitte for everyone.
DefaultDirName={autopf}\Kitte
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=yes
DisableReadyPage=no
; (Only what belongs to the person who installs is removed with it.)
UsedUserAreasWarning=no
; Windows 10 2004: the first that can leave Kitte's own windows out of captures.
MinVersion=10.0.19041
#ifdef Arm64
ArchitecturesAllowed=x64compatible or arm64
ArchitecturesInstallIn64BitMode=x64compatible or arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
; Kitte updates itself with a file called exactly Kitte-Setup.exe.
OutputBaseFilename=Kitte-Setup
OutputDir={#Output}
Compression=lzma2/max
SolidCompression=yes
; Light or dark, as Windows is.
WizardStyle=modern dynamic windows11 hidebevels
WizardImageFile=art\side-100.png,art\side-150.png,art\side-250.png
WizardImageFileDynamicDark=art\side-100.png,art\side-150.png,art\side-250.png
WizardSmallImageFile=art\mark-100.png,art\mark-150.png,art\mark-250.png
WizardSmallImageFileDynamicDark=art\mark-100.png,art\mark-150.png,art\mark-250.png
SetupIconFile=..\App\Assets\Kitte.ico
UninstallDisplayIcon={app}\Kitte.exe
UninstallDisplayName=Kitte
; Asked before the wizard, which cannot change it later (Inno Setup does not let it open itself
; again). Kitte opens in the same language, and there every page of the first run can change it.
ShowLanguageDialog=yes
; A running Kitte is closed by Windows, and opened again by the lines under [Run].
CloseApplications=force
RestartApplications=no
#ifdef SignTool
SignTool={#SignTool}
SignedUninstaller=yes
#endif

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"; LicenseFile: "license.en.txt"
Name: "he"; MessagesFile: "compiler:Languages\Hebrew.isl"; LicenseFile: "license.he.txt"

[Messages]
en.WelcomeLabel1=Welcome to Kitte
en.WelcomeLabel2=An assistant that sees the screen, clicks and types for you, and asks before it sends, pays or deletes.%n%nInstalling version {#AppVersion} takes about a minute. When it is done, Kitte opens and helps you with the rest.
en.FinishedHeadingLabel=Kitte is ready
en.FinishedLabel=Kitte is installed. It opens now, and you choose where on the screen it stays.
en.FinishedLabelNoIcons=Kitte is installed. It opens now, and you choose where on the screen it stays.
he.WelcomeLabel1=ברוכים הבאים ל-Kitte
he.WelcomeLabel2=עוזר שרואה את המסך, לוחץ ומקליד בשבילך, ומבקש אישור לפני שהוא שולח, משלם או מוחק.%n%nההתקנה של גרסה {#AppVersion} נמשכת בערך דקה. בסיום Kitte נפתח, ומלווה אותך בהמשך.
; (Inno Setup's own Hebrew speaks to a man; this speaks to everyone.)
he.ButtonNext=הבא
he.ButtonBack=הקודם
he.ButtonInstall=התקנה
he.ButtonFinish=סיום
he.ButtonCancel=ביטול
he.ButtonBrowse=בחירת תיקייה...
he.ButtonWizardBrowse=בחירת תיקייה...
he.SelectLanguageTitle=שפת ההתקנה
he.SelectLanguageLabel=באיזו שפה להמשיך?
he.PrivilegesRequiredOverrideTitle=התקנת Kitte
he.PrivilegesRequiredOverrideInstruction=בשביל מי להתקין?
he.PrivilegesRequiredOverrideText2=אפשר להתקין את %1 רק בשבילך, או בשביל כל מי שמשתמש במחשב. בשביל כולם, Windows יבקש אישור של מנהל המחשב.
he.PrivilegesRequiredOverrideCurrentUserRecommended=רק &בשבילי (מומלץ)
he.PrivilegesRequiredOverrideAllUsers=בשביל &כל המשתמשים במחשב
he.ClickNext=כדי להמשיך לוחצים על ״הבא״.
he.WizardLicense=לפני שמתחילים
he.LicenseLabel=כמה דברים שחשוב לדעת, והרישיון.
he.LicenseLabel3=כדי להמשיך צריך לאשר את התנאים.
he.LicenseAccepted=קראתי ואישרתי
he.LicenseNotAccepted=לא מאשרים
he.WizardSelectDir=איפה להתקין?
he.SelectDirDesc=התיקייה של Kitte במחשב.
he.SelectDirLabel3=‏Kitte יותקן בתיקייה הזאת.
he.SelectDirBrowseLabel=אפשר להשאיר אותה כמו שהיא, או לבחור תיקייה אחרת.
he.DiskSpaceMBLabel=צריך לפחות [mb] מ״ב פנויים בדיסק.
he.WizardSelectTasks=עוד משהו קטן
he.SelectTasksDesc=מאיפה פותחים את Kitte.
he.SelectTasksLabel2=מסמנים מה שרוצים. אפשר לשנות אחר כך.
he.WizardReady=הכול מוכן
he.ReadyLabel1=אפשר להתקין את Kitte במחשב.
he.ReadyLabel2a=לוחצים על ״התקנה״ כדי להתחיל, או על ״הקודם״ כדי לשנות משהו.
he.ReadyLabel2b=לוחצים על ״התקנה״ כדי להתחיל.
he.ReadyMemoDir=התיקייה:
he.ReadyMemoTasks=הבחירות:
he.WizardInstalling=מתקינים
he.InstallingLabel=‏Kitte מותקן עכשיו. זה לוקח בערך דקה.
he.StatusExtractFiles=מעתיק קבצים...
he.ClickFinish=לוחצים על ״סיום״ כדי לסגור את ההתקנה.
he.ExitSetupTitle=יציאה מההתקנה
he.ExitSetupMessage=ההתקנה לא הסתיימה, ו-Kitte לא יותקן.%n%nאפשר לפתוח אותה שוב מתי שרוצים.%n%nלצאת?
he.ConfirmUninstall=להסיר את %1 מהמחשב?
he.UninstalledAll=‏%1 הוסר מהמחשב.
en.WizardLicense=Before you begin
en.LicenseLabel=A few things to know, and the license.
en.LicenseLabel3=To go on, please accept the terms.
en.LicenseAccepted=I have read this, and I accept
en.LicenseNotAccepted=I do not accept
en.PrivilegesRequiredOverrideInstruction=Who is Kitte for?
en.PrivilegesRequiredOverrideText2=%1 can be installed only for you, or for everyone who uses this PC. For everyone, Windows asks for an administrator.
en.PrivilegesRequiredOverrideCurrentUserRecommended=Only for &me (recommended)
en.PrivilegesRequiredOverrideAllUsers=For &everyone on this PC
he.FinishedHeadingLabel=Kitte מוכן
he.FinishedLabel=ההתקנה הסתיימה. עכשיו Kitte נפתח, ושם בוחרים איפה על המסך הוא יהיה.
he.FinishedLabelNoIcons=ההתקנה הסתיימה. עכשיו Kitte נפתח, ושם בוחרים איפה על המסך הוא יהיה.

; (While it looks for open programs that hold a file it replaces: Kitte itself.)
he.WizardPreparing=עוד רגע מתחילים
he.PreparingDesc=ההתקנה מתכוננת.
he.ApplicationsFound=התוכנות האלה פתוחות, וצריך לסגור אותן כדי להחליף את הקבצים.
he.ApplicationsFound2=התוכנות האלה פתוחות, וצריך לסגור אותן כדי להחליף את הקבצים.
he.CloseApplications=&לסגור אותן עכשיו
he.DontCloseApplications=ל&א לסגור
he.ErrorCloseApplications=לא כל התוכנות נסגרו. כדאי לסגור אותן ואז להמשיך.
en.ApplicationsFound=These programs are open, and have to close so that their files can be replaced.
en.ApplicationsFound2=These programs are open, and have to close so that their files can be replaced.
en.CloseApplications=&Close them now
en.DontCloseApplications=&Do not close them

[CustomMessages]
en.There=Kitte is already installed
he.There=‏Kitte כבר מותקן במחשב
en.ThereSame=This PC has version %1. Its files will be replaced with new ones, in the same folder:%n%3%n%nYour settings, and what Kitte remembers, stay as they are. If Kitte is open, it closes for a moment and opens again at the end.
he.ThereSame=במחשב מותקנת גרסה %1. הקבצים שלה יוחלפו בחדשים, באותה תיקייה:%n%3%n%nההגדרות ומה ש-Kitte זוכר נשארים כמו שהם. אם Kitte פתוח, הוא ייסגר לרגע וייפתח שוב בסוף.
en.ThereOther=This PC has version %1. It will be replaced with version %2, in the same folder:%n%3%n%nYour settings, and what Kitte remembers, stay as they are. If Kitte is open, it closes for a moment and opens again at the end.
he.ThereOther=במחשב מותקנת גרסה %1. היא תוחלף בגרסה %2, באותה תיקייה:%n%3%n%nההגדרות ומה ש-Kitte זוכר נשארים כמו שהם. אם Kitte פתוח, הוא ייסגר לרגע וייפתח שוב בסוף.
en.ReadyThere=Everything is ready to replace the Kitte that is on this PC.
he.ReadyThere=הכול מוכן להחלפה של Kitte שבמחשב.
en.Replace=&Replace
he.Replace=ה&חלפה
en.Replaced=Kitte was replaced. It opens now, with everything as you left it.
he.Replaced=ההחלפה הסתיימה. עכשיו Kitte נפתח, והכול כמו שהשארת.
en.OpenKitte=Open Kitte
he.OpenKitte=לפתוח את Kitte
en.Shortcuts=Shortcuts:
he.Shortcuts=קיצורי דרך:
en.DesktopIcon=Put Kitte on the desktop
he.DesktopIcon=סמל של Kitte על שולחן העבודה
en.Starting=When the PC starts:
he.Starting=כשהמחשב נדלק:
en.StartWithWindows=Open Kitte together with Windows
he.StartWithWindows=לפתוח את Kitte יחד עם Windows
en.StillOpen=Kitte is open. Right-click its icon by the clock, choose Quit Kitte, and then press OK.
he.StillOpen=Kitte פתוח. לוחצים עם הכפתור הימני על הסמל שלו ליד השעון, בוחרים ״צא מ-Kitte״, ואז לוחצים על אישור.
en.DeleteData=Also delete what Kitte remembers, its settings, its history and what it signs in with?%n%nNo: they stay on this PC, for the next time you install Kitte.
he.DeleteData=למחוק גם את מה ש-Kitte זוכר, את ההגדרות, את ההיסטוריה ואת פרטי החיבור למוח?%n%nלא: הם נשארים במחשב, לפעם הבאה שתתקינו את Kitte.

[Tasks]
Name: "desktop"; Description: "{cm:DesktopIcon}"; GroupDescription: "{cm:Shortcuts}"
; (Windows keeps this for each person, so for everyone it is chosen in Kitte itself.)
Name: "startup"; Description: "{cm:StartWithWindows}"; GroupDescription: "{cm:Starting}"; Flags: unchecked; Check: not IsAdminInstallMode

[InstallDelete]
; What an older version had and this one has not. Only where Kitte already is: the
; person may choose a folder that holds other things.
Type: files; Name: "{app}\*.dll"; Check: WasThere
Type: files; Name: "{app}\*.json"; Check: WasThere
Type: files; Name: "{app}\*.txt"; Check: WasThere
; What it was called before.
Type: files; Name: "{app}\Kite.exe"; Check: WasThere
Type: files; Name: "{autoprograms}\Kite.lnk"; Check: WasThere
Type: files; Name: "{autodesktop}\Kite.lnk"; Check: WasThere

[Files]
#ifdef Arm64
Source: "{#AddBackslash(X64)}*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: not IsArm64
Source: "{#AddBackslash(Arm64)}*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: IsArm64
#else
Source: "{#AddBackslash(X64)}*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
#endif

[Icons]
Name: "{autoprograms}\Kitte"; Filename: "{app}\Kitte.exe"
; Replacing it does not bring back what the person has removed since.
Name: "{autodesktop}\Kitte"; Filename: "{app}\Kitte.exe"; Tasks: desktop; Check: WantsDesktop

[Registry]
; The same place that the switch in Kitte writes to (App\System\LoginItem.cs).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Kite"; ValueData: """{app}\Kitte.exe"""; Tasks: startup; Check: IsFirst
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; ValueType: none; ValueName: "Kite"; Flags: deletevalue; Tasks: startup; Check: IsFirst

[Run]
Filename: "{app}\Kitte.exe"; Parameters: "--language={language}"; Description: "{cm:OpenKitte}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Kitte.exe"; Flags: nowait runasoriginaluser; Check: IsUpdate

[UninstallDelete]
; The speech files: fetched by Kitte, and fetched again if it is ever installed again.
Type: filesandordirs; Name: "{localappdata}\Kite\Speech"
Type: dirifempty; Name: "{localappdata}\Kite"
Type: dirifempty; Name: "{app}"

[Code]
const
  Synchronize = $00100000;
  { Held by Kitte for as long as it runs (App\Program.cs). }
  OneKitte = 'KiteForWindows';

function OpenProcess(Access: Cardinal; Inherit: BOOL; Id: Cardinal): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function WaitForSingleObject(What: THandle; Milliseconds: Cardinal): Cardinal;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(What: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

{ Started by Kitte itself, to replace it. }
function IsUpdate: Boolean;
begin
  Result := StrToIntDef(ExpandConstant('{param:WaitFor|0}'), 0) > 0;
end;

{ Kitte.exe and its own library: nobody else's folder. (Before, both were called Kite.) }
function IsIn(Folder: String): Boolean;
begin
  Folder := AddBackslash(Folder);
  Result := (FileExists(Folder + 'Kitte.exe') and FileExists(Folder + 'Kitte.Core.dll'))
    or (FileExists(Folder + 'Kite.exe') and FileExists(Folder + 'Kite.Core.dll'));
end;

function IsKitteThere: Boolean;
begin
  Result := IsIn(ExpandConstant('{app}'));
end;

var
  { The version that is on this PC already, and its folder. Empty: there is none. }
  ThereVersion, ThereFolder: String;
  OnDesktop: Boolean;
  { Whether Kitte was in the chosen folder before anything was deleted from it. Asked once:
    each deletion makes the folder look less like Kitte's. }
  InFolder: Boolean;

{ What Windows lists under Settings > Apps, as long as the program itself is there too. }
procedure LookForIt;
var
  Key, Folder: String;
begin
  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6E0B6B0C-6C0B-4C55-9E0D-2B9C1B7F4A51}_is1';
  if RegQueryStringValue(HKA, Key, 'InstallLocation', Folder) and IsIn(Folder) then
  begin
    ThereFolder := RemoveBackslashUnlessRoot(Folder);
    if not RegQueryStringValue(HKA, Key, 'DisplayVersion', ThereVersion) then
      ThereVersion := '?';
  end;
end;

function IsThere: Boolean;
begin
  Result := ThereVersion <> '';
end;

{ Nothing of it is here yet: what the person chooses on the pages is done. }
function IsFirst: Boolean;
begin
  Result := not IsThere and not IsUpdate;
end;

{ Before anything is deleted or copied. }
procedure CurStepChanged(Step: TSetupStep);
begin
  if Step <> ssInstall then
    Exit;
  InFolder := IsKitteThere;
  OnDesktop := InFolder and (FileExists(ExpandConstant('{autodesktop}\Kite.lnk')) or FileExists(ExpandConstant('{autodesktop}\Kitte.lnk')));
end;

function WasThere: Boolean;
begin
  Result := InFolder;
end;

{ Over another one the icon that is there gets its new name, and none is added. }
function WantsDesktop: Boolean;
begin
  Result := OnDesktop or IsFirst;
end;

procedure InitializeWizard;
var
  Words: String;
begin
  if not IsThere then
    Exit;
  if ThereVersion = '{#AppVersion}' then
    Words := CustomMessage('ThereSame')
  else
    Words := CustomMessage('ThereOther');
  WizardForm.WelcomeLabel1.Caption := CustomMessage('There');
  WizardForm.WelcomeLabel2.Caption := FmtMessage(Words, [ThereVersion, '{#AppVersion}', ThereFolder]);
end;

{ The terms were accepted, and the folder and the shortcuts chosen, the first time. }
function ShouldSkipPage(Page: Integer): Boolean;
begin
  Result := IsThere and ((Page = wpLicense) or (Page = wpSelectDir) or (Page = wpSelectTasks));
end;

procedure CurPageChanged(Page: Integer);
begin
  if not IsThere then
    Exit;
  if Page = wpReady then
  begin
    WizardForm.PageDescriptionLabel.Caption := CustomMessage('ReadyThere');
    WizardForm.NextButton.Caption := CustomMessage('Replace');
  end
  else if Page = wpFinished then
    WizardForm.FinishedLabel.Caption := CustomMessage('Replaced');
end;

function InitializeSetup: Boolean;
var
  Kitte: THandle;
begin
  Result := True;
  LookForIt;
  if not IsUpdate then
    Exit;
  Kitte := OpenProcess(Synchronize, False, StrToIntDef(ExpandConstant('{param:WaitFor|0}'), 0));
  if Kitte <> 0 then
  begin
    { It closes with its short sound, and lets its brain go first. }
    WaitForSingleObject(Kitte, 60000);
    CloseHandle(Kitte);
  end;
end;

function InitializeUninstall: Boolean;
begin
  Result := True;
  while Result and CheckForMutexes(OneKitte) do
    if UninstallSilent then
      Result := False
    else
      Result := MsgBox(CustomMessage('StillOpen'), mbInformation, MB_OKCANCEL) = IDOK;
end;

{ Kept by Windows, one for each brain (Core\KeptNames.cs), and a sign-in
  with ChatGPT in pieces (Core\ChatGPTPlan.cs). }
procedure DeleteKey(Brain: String);
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\cmdkey.exe'), '/delete:Kite/' + Brain, '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Run: String;
  Piece: Integer;
begin
  if Step <> usPostUninstall then
    Exit;
  { "Start with Windows", if it was turned on in Kitte. }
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
    DeleteKey('chatgpt-plan');
    for Piece := 0 to 7 do
    begin
      DeleteKey('chatgpt-plan.a' + IntToStr(Piece));
      DeleteKey('chatgpt-plan.b' + IntToStr(Piece));
    end;
  end;
end;
