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
function ReadRegistrationStatus(Root: LongWord; SubKey, ValueName: String;
  Flags: LongWord; var ValueType: LongWord; Data: LongWord;
  var DataSize: LongWord): Longint;
  external 'RegGetValueW@advapi32.dll stdcall';

function ExpandLoginEnvironment(Source, Dest: String; Size: LongWord): LongWord;
  external 'ExpandEnvironmentStringsW@kernel32.dll stdcall';

function NormalizeLoginDirectory(Source: String; BufferSize: LongWord;
  Dest: String; FilePart: LongWord): LongWord;
  external 'GetFullPathNameW@kernel32.dll stdcall';

function LoginCommandReferencesTarget(Command, Target, ShortTarget: String): Boolean;
var
  I, J: Integer;
  Needed: LongWord;
  Canonical, Prefix: String;
  Quoted: Boolean;
begin
  Result := True;
  if Pos(Uppercase(Target + '\'), Uppercase(Command)) > 0 then exit;
  if (ShortTarget <> '') and
    (Pos(Uppercase(ShortTarget + '\'), Uppercase(Command)) > 0) then exit;
  { Normalize each absolute directory prefix, not an entire command/list.
    Spaces and quotes remain supported; later arguments cannot cancel an
    earlier target prefix with parent segments. No target needs to exist. }
  Quoted := False;
  for I := 1 to Length(Command) do begin
    if Command[I] = '"' then Quoted := not Quoted;
    if Copy(Command, I + 1, 2) = ':\' then begin
      J := I;
      while J <= Length(Command) do begin
        if (Command[J] = '"') or ((not Quoted) and (Command[J] = ',')) then break;
        if Command[J] = '\' then begin
          Prefix := Copy(Command, I, J - I + 1);
          Canonical := StringOfChar(#0, 32768);
          Needed := NormalizeLoginDirectory(Prefix, Length(Canonical), Canonical, 0);
          if (Needed = 0) or (Needed >= LongWord(Length(Canonical))) then exit;
          SetLength(Canonical, Needed);
          Canonical := Canonical + '\';
          if Pos(Uppercase(Target + '\'), Uppercase(Canonical)) > 0 then exit;
          if (ShortTarget <> '') and
            (Pos(Uppercase(ShortTarget + '\'), Uppercase(Canonical)) > 0) then exit;
        end;
        J := J + 1;
      end;
    end;
  end;
  Result := False;
end;

function LoginRecoveryRequired: Boolean;
var
  Status: Longint;
  ValueType, DataSize, Needed: LongWord;
  Shell, Expanded, Target, ShortTarget: String;
  I: Integer;
  LegacyNames: TArrayOfString;
begin
  Result := True;
  SetArrayLength(LegacyNames, 3);
  LegacyNames[0] := 'ShellOwned';
  LegacyNames[1] := 'ShellType';
  LegacyNames[2] := 'ShellPrevious';
  for I := 0 to GetArrayLength(LegacyNames) - 1 do begin
    Status := ReadRegistrationStatus($80000001, 'Software\PlanB.Windows\Ownership',
      LegacyNames[I], $1001FFFF, ValueType, 0, DataSize);
    if (Status <> 2) and (Status <> 3) then exit;
  end;
  Status := ReadRegistrationStatus($80000001,
    'Software\Microsoft\Windows NT\CurrentVersion\Winlogon', 'Shell',
    $10010006, ValueType, 0, DataSize);
  if (Status = 2) or (Status = 3) then begin
    Result := False;
    exit;
  end;
  if (Status <> 0) or (DataSize > 65536) then exit;
  if not RegQueryStringValue(HKCU64,
    'Software\Microsoft\Windows NT\CurrentVersion\Winlogon', 'Shell', Shell) then exit;
  Expanded := StringOfChar(#0, 32768);
  Needed := ExpandLoginEnvironment(Shell, Expanded, Length(Expanded));
  if (Needed = 0) or (Needed > LongWord(Length(Expanded))) then exit;
  SetLength(Expanded, Needed - 1);
  StringChangeEx(Expanded, '/', '\', True);
  Target := ExpandConstant('{localappdata}\Programs\PlanB.Windows');
  ShortTarget := GetShortName(Target);
  Result := LoginCommandReferencesTarget(Expanded, Target, ShortTarget);
end;

function LoginRecoveryMessage: String;
begin
  Result := 'An earlier Plan-B login registration needs recovery. Start %WINDIR%\explorer.exe ' +
    'from Task Manager and close Plan-B. Follow the preview recovery instructions before ' +
    'using the existing uninstaller (RemovePlanBWindows.exe): a changed Shell value may need ' +
    'repair first. Do not delete its installation folder. No login settings or files were changed.';
end;

function InitializeUninstall: Boolean;
begin
  Result := not LoginRecoveryRequired;
  if not Result then begin
    Log(LoginRecoveryMessage);
    if not UninstallSilent then MsgBox(LoginRecoveryMessage, mbError, MB_OK);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usUninstall) and LoginRecoveryRequired then begin
    Log(LoginRecoveryMessage);
    if not UninstallSilent then MsgBox(LoginRecoveryMessage, mbError, MB_OK);
    Abort;
  end;
end;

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
  if LoginRecoveryRequired then
    Result := LoginRecoveryMessage
  else if CompareText(ExpandConstant('{app}'), Target) <> 0 then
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
