; SPDX-License-Identifier: GPL-3.0-or-later
[Setup]
AppId=PlanB.Windows
AppName=Plan-B Windows
AppPublisher=Plan-B foundation
AppVersion={#ReleaseVersion}
AppVerName=Plan-B Windows {#ReleaseVersion}
VersionInfoVersion={#ReleaseVersion}.0
VersionInfoProductVersion={#ReleaseVersion}.0
VersionInfoTextVersion={#ReleaseVersion}
VersionInfoProductTextVersion={#ReleaseVersion}
OutputBaseFilename=Plan-B-Windows-{#ReleaseVersion}-x64
DefaultDirName={localappdata}\Programs\PlanB.Windows
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\CairoDesktop.exe
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
AppMutex=PlanB.Windows
UninstallAppMutex=PlanB.Windows
WizardStyle=modern
SetupIconFile=inst_icon.ico
LicenseFile=License.txt
Compression=lzma2/fast
SolidCompression=yes

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Plan-B Windows"; Filename: "{app}\CairoDesktop.exe"; Check: CanCreateShortcut

[Run]
Filename: "{app}\CairoDesktop.exe"; Description: "Start Plan-B Windows"; Flags: postinstall nowait skipifsilent unchecked

[Code]
function CanCreateShortcut: Boolean;
begin
  Result := not FileExists(ExpandConstant('{userprograms}\Plan-B Windows.lnk'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Target, Previous: String;
  Entry: TFindRec;
begin
  Target := ExpandConstant('{localappdata}\Programs\PlanB.Windows');
  if CompareText(ExpandConstant('{app}'), Target) <> 0 then
    Result := 'Install in the default per-user directory.'
  else if RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\PlanB.Windows') then
    Result := 'Remove the development build in Installed Apps before continuing.'
  else if DirExists(Target) then begin
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\PlanB.Windows_is1',
        'InstallLocation', Previous) and (CompareText(RemoveBackslash(Previous), Target) = 0)
        and FileExists(Target + '\unins000.dat') then exit;
    if FindFirst(Target + '\*', Entry) then begin
      try
        repeat
          if (Entry.Name <> '.') and (Entry.Name <> '..') then begin
            Result := 'The installation folder contains another installation or personal files.';
            exit;
          end;
        until not FindNext(Entry);
      finally
        FindClose(Entry);
      end;
    end;
  end;
end;
