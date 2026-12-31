; Built by build-installer.cmd. Installs for the current user, without administrator rights,
; because the app's automatic updates need to be able to replace SimpleTools.exe.
#define Exe "..\SimpleTools.exe"
#define Version GetStringFileInfo(Exe, "ProductVersion")

[Setup]
; Never change AppId: it is how Windows recognises an existing installation (also used in Updater.cs).
AppId={{7B0B6E0C-5C0E-4B57-9C39-2E6B1D0E4A71}
AppName=Simple Tools
AppVersion={#Version}
UninstallDisplayName=Simple Tools
UninstallDisplayIcon={app}\SimpleTools.exe
VersionInfoVersion={#Version}
DefaultDirName={autopf}\Simple Tools
PrivilegesRequired=lowest
MinVersion=10.0
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=yes
WizardStyle=modern
SetupIconFile=..\app.ico
OutputDir=..\dist
OutputBaseFilename=SimpleTools-Setup-{#Version}
Compression=lzma2
SolidCompression=yes
; The code below closes the app itself.
CloseApplications=no
SetupMutex=SimpleToolsSetup

[Tasks]
Name: desktopicon; Description: "Create a &desktop shortcut"; Flags: unchecked

[Files]
Source: "{#Exe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Simple Tools"; Filename: "{app}\SimpleTools.exe"
Name: "{autodesktop}\Simple Tools"; Filename: "{app}\SimpleTools.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\SimpleTools.exe"; Description: "Start Simple Tools"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\SimpleTools.exe.old"
Type: files; Name: "{app}\SimpleTools.exe.new"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  CloseFailed = 'Simple Tools is still running. Right-click its tray icon, choose Exit, and try again.';

function CloseApp(Exe: String): Boolean;
var
  ResultCode: Integer;
begin
  Result := Exec(Exe, '--exit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  { The new exe asks, so this also closes a copy that was started from another folder. }
  ExtractTemporaryFile('SimpleTools.exe');
  if not CloseApp(ExpandConstant('{tmp}\SimpleTools.exe')) then
    Result := CloseFailed;
end;

function InitializeUninstall(): Boolean;
var
  Exe: String;
begin
  Exe := ExpandConstant('{app}\SimpleTools.exe');
  Result := not FileExists(Exe) or CloseApp(Exe);
  if not Result then
    SuppressibleMsgBox(CloseFailed, mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command, Settings: String;
begin
  if CurUninstallStep <> usPostUninstall then
    Exit;
  { The app adds its own startup entry; leave it alone if it belongs to another copy. }
  if RegQueryStringValue(HKCU, RunKey, 'SimpleTools', Command) and
     (Pos(Lowercase(ExpandConstant('{app}\SimpleTools.exe')), Lowercase(Command)) > 0) then
    RegDeleteValue(HKCU, RunKey, 'SimpleTools');

  Settings := ExpandConstant('{userappdata}\SimpleTools');
  if DirExists(Settings) and (SuppressibleMsgBox('Also delete your Simple Tools settings?',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES) then
    DelTree(Settings, True, True, True);
end;
