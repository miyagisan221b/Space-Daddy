; Makes SpaceDaddy-Setup.exe. Run build-installer.ps1 instead of this: it builds the app first and fills in these two.
#ifndef AppVersion
  #error Run build-installer.ps1 instead
#endif
#ifndef AppFiles
  #error Run build-installer.ps1 instead
#endif

#define AppName "Space Daddy"
#define AppExe "SpaceDaddy.exe"

[Setup]
; Never change AppId. It's how Windows knows a new version is an update and not a second app.
AppId={{4E5600C7-1082-4238-8A65-BB6F0A1C3632}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=D20 Studios
AppPublisherURL=https://d20studios.com.au/
VersionInfoVersion={#AppVersion}
; For this user only, in the same folder as install.ps1. No admin rights.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
MinVersion=10.0.19041
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no
SetupIconFile=..\src\SpaceDaddy.App\SpaceDaddy.ico
UninstallDisplayIcon={app}\{#AppExe}
WizardStyle=modern dynamic
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\dist\installer
OutputBaseFilename=SpaceDaddy-Setup-{#AppVersion}

[Files]
Source: "{#AppFiles}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"

[Registry]
; The app makes these itself, the first time it sends a notification. They're here so uninstalling removes them. See NightWatch.Tell.
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\D20.SpaceDaddy"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\spacedaddy"; Flags: dontcreatekey uninsdeletekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "Open {#AppName}"; Flags: nowait postinstall skipifsilent

; An update stops the recorder, so this starts it again.
Filename: "{app}\{#AppExe}"; Parameters: "--record"; Flags: nowait; Check: HasRecorder

[UninstallRun]
; First, because a program that's running can't be removed.
Filename: "{app}\{#AppExe}"; Parameters: "--stop-recording"; Check: HasRecorder; RunOnceId: "Recorder"
; The name has to match NightWatch.TaskName.
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /F /TN ""Space Daddy nightly check"""; Flags: runhidden; RunOnceId: "NightlyCheck"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  { Has to match Recorder.RunName. }
  RunName = 'Space Daddy recorder';

{ Older versions don't know the recorder's arguments and would open their window, so nothing is run without this. }
function HasRecorder(): Boolean;
begin
  Result := RegValueExists(HKCU, RunKey, RunName);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  if HasRecorder() and FileExists(ExpandConstant('{app}\{#AppExe}')) then
    Exec(ExpandConstant('{app}\{#AppExe}'), '--stop-recording', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Home: String;
begin
  if Step <> usPostUninstall then Exit;
  RegDeleteValue(HKCU, RunKey, RunName);
  Home := ExpandConstant('{localappdata}\Space Daddy');
  { A silent uninstall keeps them. }
  if DirExists(Home) and (SuppressibleMsgBox('Delete your settings and scan history too?' + #13#10#13#10 + 'Keep them if you might install Space Daddy again.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES) then
    DelTree(Home, True, True, True);
end;
