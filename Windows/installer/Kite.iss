; The installer of Kite for Windows, for Inno Setup 6.7 or a later 6
; (https://jrsoftware.org/isdl.php). tools\build.ps1 runs it; by hand:
;
;   ISCC /DAppVersion=1.0.0 /DX64="C:\...\win-x64" [/DArm64="C:\...\win-arm64"] Kite.iss
;
; /DOutput=folder     where Kite-Setup.exe is written (else: beside the folder of the program)
; /DSignTool=name     signs the installer and the uninstaller with the sign tool of that
;                     name, given to ISCC with /Sname="signtool.exe sign ... $f"
; /DSite=https://...  the address shown in Settings > Apps
;
; It asks for whom to install: for the one person, without an administrator (what
; is suggested), or for everyone on the PC, and then Windows asks for one. The
; pictures are drawn by art\draw.sh. An update runs it with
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
; For this person, or for everyone: then Windows asks for an administrator.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
; {localappdata}\Programs\Kite, or {commonpf}\Kite for everyone.
DefaultDirName={autopf}\Kite
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=yes
DisableReadyPage=no
; (Only what belongs to the person who installs is removed with it.)
UsedUserAreasWarning=no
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
; Light or dark, as Windows is.
WizardStyle=modern dynamic windows11 hidebevels
WizardImageFile=art\side-100.png,art\side-150.png,art\side-250.png
WizardImageFileDynamicDark=art\side-100.png,art\side-150.png,art\side-250.png
WizardSmallImageFile=art\mark-100.png,art\mark-150.png,art\mark-250.png
WizardSmallImageFileDynamicDark=art\mark-100.png,art\mark-150.png,art\mark-250.png
SetupIconFile=..\App\Assets\Kite.ico
UninstallDisplayIcon={app}\Kite.exe
UninstallDisplayName=Kite
ShowLanguageDialog=yes
; A running Kite is closed by Windows, and opened again by the lines under [Run].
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
en.WelcomeLabel1=Welcome to Kite
en.WelcomeLabel2=An assistant that sees the screen, clicks and types for you, and asks before it sends, pays or deletes.%n%nInstalling version {#AppVersion} takes about a minute. When it is done, Kite opens and helps you with the rest.
en.FinishedHeadingLabel=Kite is ready
en.FinishedLabel=Kite is installed. It opens now, and you choose where on the screen it stays.
en.FinishedLabelNoIcons=Kite is installed. It opens now, and you choose where on the screen it stays.
he.WelcomeLabel1=ברוכים הבאים ל-Kite
he.WelcomeLabel2=עוזר שרואה את המסך, לוחץ ומקליד בשבילך, ומבקש אישור לפני שהוא שולח, משלם או מוחק.%n%nההתקנה של גרסה {#AppVersion} נמשכת בערך דקה. בסיום Kite נפתח, ומלווה אותך בהמשך.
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
he.PrivilegesRequiredOverrideTitle=התקנת Kite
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
he.SelectDirDesc=התיקייה של Kite במחשב.
he.SelectDirLabel3=‏Kite יותקן בתיקייה הזאת.
he.SelectDirBrowseLabel=אפשר להשאיר אותה כמו שהיא, או לבחור תיקייה אחרת.
he.DiskSpaceMBLabel=צריך לפחות [mb] מ״ב פנויים בדיסק.
he.WizardSelectTasks=עוד משהו קטן
he.SelectTasksDesc=מאיפה פותחים את Kite.
he.SelectTasksLabel2=מסמנים מה שרוצים. אפשר לשנות אחר כך.
he.WizardReady=הכול מוכן
he.ReadyLabel1=אפשר להתקין את Kite במחשב.
he.ReadyLabel2a=לוחצים על ״התקנה״ כדי להתחיל, או על ״הקודם״ כדי לשנות משהו.
he.ReadyLabel2b=לוחצים על ״התקנה״ כדי להתחיל.
he.ReadyMemoDir=התיקייה:
he.ReadyMemoTasks=הבחירות:
he.WizardInstalling=מתקינים
he.InstallingLabel=‏Kite מותקן עכשיו. זה לוקח בערך דקה.
he.StatusExtractFiles=מעתיק קבצים...
he.ClickFinish=לוחצים על ״סיום״ כדי לסגור את ההתקנה.
he.ExitSetupTitle=יציאה מההתקנה
he.ExitSetupMessage=ההתקנה לא הסתיימה, ו-Kite לא יותקן.%n%nאפשר לפתוח אותה שוב מתי שרוצים.%n%nלצאת?
he.ConfirmUninstall=להסיר את %1 מהמחשב?
he.UninstalledAll=‏%1 הוסר מהמחשב.
en.WizardLicense=Before you begin
en.LicenseLabel=A few things to know, and the license.
en.LicenseLabel3=To go on, please accept the terms.
en.LicenseAccepted=I have read this, and I accept
en.LicenseNotAccepted=I do not accept
en.PrivilegesRequiredOverrideInstruction=Who is Kite for?
en.PrivilegesRequiredOverrideText2=%1 can be installed only for you, or for everyone who uses this PC. For everyone, Windows asks for an administrator.
en.PrivilegesRequiredOverrideCurrentUserRecommended=Only for &me (recommended)
en.PrivilegesRequiredOverrideAllUsers=For &everyone on this PC
he.FinishedHeadingLabel=Kite מוכן
he.FinishedLabel=ההתקנה הסתיימה. עכשיו Kite נפתח, ושם בוחרים איפה על המסך הוא יהיה.
he.FinishedLabelNoIcons=ההתקנה הסתיימה. עכשיו Kite נפתח, ושם בוחרים איפה על המסך הוא יהיה.

[CustomMessages]
; The other language, by its own name, on the button that changes to it.
en.OtherLanguage=he
he.OtherLanguage=en
en.OtherLanguageName=עברית
he.OtherLanguageName=English
en.OpenKite=Open Kite
he.OpenKite=לפתוח את Kite
en.Shortcuts=Shortcuts:
he.Shortcuts=קיצורי דרך:
en.DesktopIcon=Put Kite on the desktop
he.DesktopIcon=סמל של Kite על שולחן העבודה
en.Starting=When the PC starts:
he.Starting=כשהמחשב נדלק:
en.StartWithWindows=Open Kite together with Windows
he.StartWithWindows=לפתוח את Kite יחד עם Windows
en.StillOpen=Kite is open. Right-click its icon by the clock, choose Quit Kite, and then press OK.
he.StillOpen=Kite פתוח. לוחצים עם הכפתור הימני על הסמל שלו ליד השעון, בוחרים ״צא מ-Kite״, ואז לוחצים על אישור.
en.DeleteData=Also delete what Kite remembers, its settings, its history and what it signs in with?%n%nNo: they stay on this PC, for the next time you install Kite.
he.DeleteData=למחוק גם את מה ש-Kite זוכר, את ההגדרות, את ההיסטוריה ואת פרטי החיבור למוח?%n%nלא: הם נשארים במחשב, לפעם הבאה שתתקינו את Kite.

[Tasks]
Name: "desktop"; Description: "{cm:DesktopIcon}"; GroupDescription: "{cm:Shortcuts}"
; (Windows keeps this for each person, so for everyone it is chosen in Kite itself.)
Name: "startup"; Description: "{cm:StartWithWindows}"; GroupDescription: "{cm:Starting}"; Flags: unchecked; Check: not IsAdminInstallMode

[InstallDelete]
; What an older version had and this one has not. Only where Kite already is: the
; person may choose a folder that holds other things.
Type: files; Name: "{app}\*.dll"; Check: IsKiteThere
Type: files; Name: "{app}\*.json"; Check: IsKiteThere
Type: files; Name: "{app}\*.txt"; Check: IsKiteThere

[Files]
#ifdef Arm64
Source: "{#AddBackslash(X64)}*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: not IsArm64
Source: "{#AddBackslash(Arm64)}*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: IsArm64
#else
Source: "{#AddBackslash(X64)}*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
#endif

[Icons]
Name: "{autoprograms}\Kite"; Filename: "{app}\Kite.exe"
; An update does not bring back what the person has removed since.
Name: "{autodesktop}\Kite"; Filename: "{app}\Kite.exe"; Tasks: desktop; Check: not IsUpdate

[Registry]
; The same place that the switch in Kite writes to (App\System\LoginItem.cs).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Kite"; ValueData: """{app}\Kite.exe"""; Tasks: startup; Check: not IsUpdate
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; ValueType: none; ValueName: "Kite"; Flags: deletevalue; Tasks: startup; Check: not IsUpdate

[Run]
Filename: "{app}\Kite.exe"; Parameters: "--language={language}"; Description: "{cm:OpenKite}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Kite.exe"; Flags: nowait runasoriginaluser; Check: IsUpdate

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

{ Kite.exe and its own library: nobody else's folder. }
function IsKiteThere: Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\Kite.exe')) and FileExists(ExpandConstant('{app}\Kite.Core.dll'));
end;

var
  LanguageButton: TNewButton;
  ChangingLanguage: Boolean;

{ The wizard cannot change its language while it is open: it opens again in the other
  one, for the same people, and this one closes. }
procedure ChangeLanguage(Sender: TObject);
var
  Who: String;
  Code: Integer;
begin
  if IsAdminInstallMode then
    Who := ' /ALLUSERS'
  else
    Who := ' /CURRENTUSER';
  if Exec(ExpandConstant('{srcexe}'), '/LANG=' + CustomMessage('OtherLanguage') + Who, '', SW_SHOWNORMAL, ewNoWait, Code) then
  begin
    Log('Another language: opened again.');
    ChangingLanguage := True;
    WizardForm.Close;
  end
  else
    MsgBox(SysErrorMessage(Code), mbError, MB_OK);
end;

procedure InitializeWizard;
begin
  LanguageButton := TNewButton.Create(WizardForm);
  LanguageButton.Parent := WizardForm.CancelButton.Parent;
  LanguageButton.Caption := CustomMessage('OtherLanguageName');
  LanguageButton.Width := WizardForm.CancelButton.Width;
  LanguageButton.Height := WizardForm.CancelButton.Height;
  LanguageButton.Top := WizardForm.CancelButton.Top;
  LanguageButton.Left := LanguageButton.Parent.ClientWidth - WizardForm.CancelButton.Left - WizardForm.CancelButton.Width;
  LanguageButton.Anchors := [akLeft, akBottom];
  LanguageButton.OnClick := @ChangeLanguage;
end;

{ Until the files are copied. }
procedure CurPageChanged(Page: Integer);
begin
  LanguageButton.Visible := (Page <> wpPreparing) and (Page <> wpInstalling) and (Page <> wpFinished);
end;

procedure CancelButtonClick(Page: Integer; var Cancel, Confirm: Boolean);
begin
  if ChangingLanguage then
    Confirm := False;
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

{ Kept by Windows, one for each brain (App\System\CredentialVault.cs), and a sign-in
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
    DeleteKey('chatgpt-plan');
    for Piece := 0 to 7 do
    begin
      DeleteKey('chatgpt-plan.a' + IntToStr(Piece));
      DeleteKey('chatgpt-plan.b' + IntToStr(Piece));
    end;
  end;
end;
