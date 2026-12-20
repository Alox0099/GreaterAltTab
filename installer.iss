; Run by build.ps1, which first publishes the application to dist\app and passes the version number.
#define App "GreaterAltTab"

[Setup]
AppId={{B2D64E1F-7A35-4C0E-8F19-5D3A9C60E7B4}
AppName={#App}
AppVersion={#Version}
AppPublisher=Alox0099
DefaultDirName={autopf}\{#App}
; Always Program Files: the application can start as administrator, so its folder must not be writable without those rights.
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=dist
OutputBaseFilename={#App}-Setup-{#Version}
SetupIconFile=app.ico
UninstallDisplayIcon={app}\{#App}.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "dist\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\{#App}"; Filename: "{app}\{#App}.exe"

[Run]
Filename: "{app}\{#App}.exe"; Description: "Start {#App} (as administrator)"; Flags: postinstall nowait skipifsilent runascurrentuser

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#App}.exe"; Flags: runhidden; RunOnceId: "Stop"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /F /TN {#App}"; Flags: runhidden; RunOnceId: "Task"
Filename: "{sys}\reg.exe"; Parameters: "delete HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v {#App} /f"; Flags: runhidden; RunOnceId: "Startup"
Filename: "{sys}\reg.exe"; Parameters: "delete HKCU\Software\{#App} /f"; Flags: runhidden; RunOnceId: "Settings"

[Code]
// An application without a visible window does not close by itself: without this, an update would fail on the exe in use.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#App}.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(500);
  Result := '';
end;
