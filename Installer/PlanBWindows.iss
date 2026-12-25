; SPDX-License-Identifier: GPL-3.0-or-later
; Copyright (C) 2026-2027 Denis Roio, Plan B foundation
[Setup]
AppId=plan-b-windows
AppName=Plan B Windows
AppPublisher=Plan-B foundation
AppVersion={#ReleaseVersion}
AppVerName=Plan B Windows {#ReleaseVersion}
VersionInfoVersion={#ReleaseVersion}.0
VersionInfoProductName=Plan B Windows
VersionInfoProductVersion={#ReleaseVersion}.0
VersionInfoTextVersion={#ReleaseVersion}
VersionInfoProductTextVersion={#ReleaseVersion}
OutputBaseFilename=plan-b-windows-{#ReleaseVersion}-x64
DefaultDirName={localappdata}\Programs\plan-b-windows
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
UninstallDisplayName=Plan B Windows
UninstallDisplayIcon={app}\PlanBDesktop.exe
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
AppMutex=plan-b-windows
WizardStyle=modern
SetupIconFile=inst_icon.ico
LicenseFile=License.txt
Compression=lzma2/ultra64
SolidCompression=yes

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Plan B Windows"; Filename: "{app}\PlanBDesktop.exe"

[Run]
Filename: "{app}\PlanBDesktop.exe"; Description: "Start Plan B Windows"; Flags: postinstall nowait skipifsilent unchecked

[Code]
function ReadStringValue(Root: LongWord; Key, Name: String; Flags: LongWord;
  ValueType, Data: LongWord; var Size: LongWord): Longint;
  external 'RegGetValueW@advapi32.dll stdcall';

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Command, Expected: String;
  Size: LongWord;
begin
  if Step <> usUninstall then exit;
  Expected := '"' + ExpandConstant('{app}\PlanBDesktop.exe') + '"';
  if RegQueryStringValue(HKCU64, 'Software\plan-b-windows', 'StartupCommand', Command) and
    (Command = Expected) and
    (ReadStringValue($80000001, 'Software\Microsoft\Windows\CurrentVersion\Run',
      'plan-b-windows', $10010002, 0, 0, Size) = 0) and
    RegQueryStringValue(HKCU64, 'Software\Microsoft\Windows\CurrentVersion\Run', 'plan-b-windows', Command) and
    (Command = Expected) then
    RegDeleteValue(HKCU64, 'Software\Microsoft\Windows\CurrentVersion\Run', 'plan-b-windows');
  RegDeleteValue(HKCU64, 'Software\plan-b-windows', 'StartupCommand');
  RegDeleteKeyIfEmpty(HKCU64, 'Software\plan-b-windows');
end;
