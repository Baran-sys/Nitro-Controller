; Nitro-Controller Inno Setup Installer Script
; Installs Nitro-Controller into Program Files with Admin/SYSTEM ACL protection
; so pre-logon SYSTEM boot lighting operates with zero Local Privilege Escalation risk.

#define MyAppName "Nitro-Controller"
#define MyAppVersion "3.8.0"
#define MyAppPublisher "Baran-sys"
#define MyAppURL "https://github.com/Baran-sys/Nitro-Controller"
#define MyAppExeName "NitroController.exe"
#define MyAppMutex "PreySenseApp_Unique_System_Mutex_999"
#define MyAppGuid "8D6B5F7A-9C3E-4A21-A01E-77F5C1E90A4B"
; Another exe can be packed with: ISCC /DSourceExe=C:\path\NitroController.exe
#ifndef SourceExe
  #define SourceExe "..\dist\NitroController.exe"
#endif

[Setup]
AppId={{{#MyAppGuid}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
; Without the version, which an update from inside the app would leave outdated in the name.
UninstallDisplayName={#MyAppName}
VersionInfoVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
PrivilegesRequired=admin
OutputDir=..\dist\installer
OutputBaseFilename=NitroController-{#MyAppVersion}-Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}
; Held by the running app: its exe can be neither replaced nor removed until it is closed.
AppMutex={#MyAppMutex}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "{#MyAppExeName}"; Flags: ignoreversion

; The exe had another name up to 3.6.4.
[InstallDelete]
Type: files; Name: "{app}\PreySense.exe"
Type: files; Name: "{app}\NitroController.exe.old"

; Files the boot lighting task unpacks, see BootRuntimeCache.cs.
[UninstallDelete]
Type: filesandordirs; Name: "{app}\Nitro-Controller.runtime"
Type: files; Name: "{app}\NitroController.exe.old"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

; The app needs administrator rights, which Setup already has. Without runascurrentuser the start fails (code 740).
[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallRun]
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /F /TN ""Nitro-Controller"""; Flags: runhidden; RunOnceId: "RemoveMainTask"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /F /TN ""Nitro-Controller Boot Lighting"""; Flags: runhidden; RunOnceId: "RemoveBootLightingTask"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /F /TN ""Nitro-Controller Fan Guard"""; Flags: runhidden; RunOnceId: "RemoveFanGuardTask"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /F /TN ""PreySense"""; Flags: runhidden; RunOnceId: "RemoveOldMainTask"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /F /TN ""PreySenseBootLighting"""; Flags: runhidden; RunOnceId: "RemoveOldBootLightingTask"

; A silent update, as winget runs it, cannot ask for the app to be closed. The app gives the fans back when it closes itself.
[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#MyAppGuid}}_is1';

var
  ClosedExe: String;

function IsFree(const Path: String): Boolean;
var
  Stream: TFileStream;
begin
  Result := False;
  try
    Stream := TFileStream.Create(Path, fmOpenReadWrite or fmShareExclusive);
    Stream.Free;
    Result := True;
  except
  end;
end;

function InitializeSetup: Boolean;
var
  Folder, Exe: String;
  Code, Tries: Integer;
begin
  Result := True;
  if not WizardSilent or not CheckForMutexes('{#MyAppMutex}') then Exit;
  if not RegQueryStringValue(HKA, UninstallKey, 'InstallLocation', Folder) then Exit;
  Exe := AddBackslash(Folder) + '{#MyAppExeName}';
  if not FileExists(Exe) or not Exec(Exe, '--exit', '', SW_HIDE, ewNoWait, Code) then Exit;
  for Tries := 1 to 60 do
  begin
    if not CheckForMutexes('{#MyAppMutex}') and IsFree(Exe) then
    begin
      Log('The running app closed itself.');
      ClosedExe := Exe;
      Exit;
    end;
    Sleep(500);
  end;
end;

{ Also after a failed setup: whoever had the app running gets it back. }
procedure DeinitializeSetup;
var
  Code: Integer;
begin
  if ClosedExe = '' then Exit;
  if not Exec(ExpandConstant('{sys}\schtasks.exe'), '/Run /TN "{#MyAppName}"', '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    Exec(ClosedExe, '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;
