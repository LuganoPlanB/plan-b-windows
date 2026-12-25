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
UninstallDisplayIcon={app}\PlanBDesktop.exe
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
Name: "{userprograms}\Plan-B Windows"; Filename: "{app}\PlanBDesktop.exe"; Flags: uninsneveruninstall; Check: CanCreateShortcut; AfterInstall: RecordCreatedShortcut

[Run]
Filename: "{app}\PlanBDesktop.exe"; Description: "Start Plan-B Windows"; Flags: postinstall nowait skipifsilent unchecked; Check: InstallationCommitted

[Code]
type
  TUpgradeFile = record
    RelativeName: String;
    Digest: String;
    Stale: Boolean;
  end;
var
  ReleasedFiles, CurrentFiles: array of TUpgradeFile;
  ReleasedGui, ReleasedManifestDigest: String;
  UpgradeInventoryLoaded, UpgradeActive, UpgradeCommitted, UpgradeFailed: Boolean;
  UpgradeRunRelated, UpgradeLinkRelated: Boolean;
  UpgradeRunValue, UpgradeLinkDigest: String;
  ProtectedFiles: array of LongWord;

#ifndef UpgradeCatalog
  #error Use Build-Release.ps1 to supply the authenticated upgrade inventory.
#endif
#include UpgradeCatalog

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

#include "Upgrade.iss"

function ShortcutRecoveryMessage: String;
begin
  Result := 'Start-menu ownership information needs recovery. Keep the installation folder ' +
    'and its .fork-shortcut.lnk reference. No shortcut was removed. See RECOVERY.md before retrying.';
end;

function ReadShortcutOwnership(var Hash: String; var Owned: Boolean): Boolean;
var
  Status: Longint;
  ValueType, DataSize: LongWord;
  I: Integer;
begin
  Result := False;
  Owned := False;
  if not PlainPath(ExpandConstant('{app}\.fork-shortcut.lnk')) or
    not PlainPath(ExpandConstant('{userprograms}\Plan-B Windows.lnk')) then exit;
  Status := ReadRegistrationStatus($80000001,
    'Software\PlanB.Windows\InstallerOwnership',
    'PlanBShortcutSHA256', $10010002, ValueType, 0, DataSize);
  if (Status = 2) or (Status = 3) then begin
    Result := not FileExists(ExpandConstant('{app}\.fork-shortcut.lnk'));
    exit;
  end;
  { RegGetValue's size-only query may reserve an additional terminator.
    Validate the decoded length and every hex character below as well. }
  if (Status <> 0) or (ValueType <> 1) or (DataSize < 128) or (DataSize > 132) then exit;
  if not RegQueryStringValue(HKCU64,
    'Software\PlanB.Windows\InstallerOwnership',
    'PlanBShortcutSHA256', Hash) then exit;
  if Length(Hash) <> 64 then exit;
  for I := 1 to Length(Hash) do
    if Pos(Hash[I], '0123456789abcdefABCDEF') = 0 then exit;
  if not FileExists(ExpandConstant('{app}\.fork-shortcut.lnk')) then exit;
  try
    if CompareText(GetSHA256OfFile(ExpandConstant('{app}\.fork-shortcut.lnk')), Hash) <> 0 then exit;
  except
    exit;
  end;
  Owned := True;
  Result := True;
end;

function ShortcutOwnershipReady: Boolean;
var
  Hash: String;
  Owned: Boolean;
begin
  Result := ReadShortcutOwnership(Hash, Owned);
end;

procedure RecordCreatedShortcut;
var
  Link, Reference, Hash: String;
begin
  Link := ExpandConstant('{userprograms}\Plan-B Windows.lnk');
  Reference := ExpandConstant('{app}\.fork-shortcut.lnk');
  { Copy the created link, rather than independently serializing a reference. }
  Hash := GetSHA256OfFile(Link);
  if not CopyFile(Link, Reference, True) then
    RaiseException('Could not retain the created Start-menu shortcut reference.');
  if not RegWriteStringValue(HKCU64,
    'Software\PlanB.Windows\InstallerOwnership',
    'PlanBShortcutSHA256', Hash) then begin
    if CompareText(GetSHA256OfFile(Reference), Hash) = 0 then DeleteFile(Reference);
    if CompareText(GetSHA256OfFile(Link), Hash) = 0 then DeleteFile(Link);
    RaiseException('Could not retain Start-menu shortcut ownership.');
  end;
  if UpgradeActive then begin
    SetIniString('Upgrade', 'CreatedShortcutSHA256', Hash, BackupRoot + '\journal.ini');
    if not CaptureUpgradeOwnership then
      RaiseException('Could not retain the transaction shortcut receipt.');
  end;
end;

procedure RemoveOwnedShortcut;
var
  Hash, Link, Reference: String;
  Owned: Boolean;
begin
  if not ReadShortcutOwnership(Hash, Owned) then
    RaiseException(ShortcutRecoveryMessage);
  Link := ExpandConstant('{userprograms}\Plan-B Windows.lnk');
  Reference := ExpandConstant('{app}\.fork-shortcut.lnk');
  if Owned then begin
    if FileExists(Link) and (CompareText(GetSHA256OfFile(Link), Hash) = 0) then begin
      if not DeleteFile(Link) then RaiseException('The owned Start-menu shortcut is in use. Close it and retry.');
    end else if FileExists(Link) then ProtectFileFromPriorLog(Link);
    if not DeleteFile(Reference) then
      RaiseException('The Start-menu shortcut reference is in use. Close it and retry.');
  end else if FileExists(Link) then ProtectFileFromPriorLog(Link);
end;

function InitializeUninstall: Boolean;
begin
  InitializeUpgradeInventory;
  Result := not LoginRecoveryRequired;
  if not Result then begin
    Log(LoginRecoveryMessage);
    if not UninstallSilent then MsgBox(LoginRecoveryMessage, mbError, MB_OK);
  end else if not ShortcutOwnershipReady then begin
    Result := False;
    Log(ShortcutRecoveryMessage);
    if not UninstallSilent then MsgBox(ShortcutRecoveryMessage, mbError, MB_OK);
  end else if not StartupOwnershipReady then begin
    Result := False;
    Log(StartupRecoveryMessage);
    if not UninstallSilent then MsgBox(StartupRecoveryMessage, mbError, MB_OK);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usUninstall) and LoginRecoveryRequired then begin
    Log(LoginRecoveryMessage);
    if not UninstallSilent then MsgBox(LoginRecoveryMessage, mbError, MB_OK);
    Abort;
  end;
  if CurUninstallStep = usUninstall then begin
    ProtectRetiredPaths;
    RemoveOwnedShortcut;
    RemoveMigratedStartup;
    RemoveInstallerOwnership;
  end;
  if (CurUninstallStep = usPostUninstall) or (CurUninstallStep = usDone) then
    ReleaseProtectedFiles;
end;

procedure DeinitializeUninstall;
begin
  ReleaseProtectedFiles;
end;

function CanCreateShortcut: Boolean;
begin
  Result := not FileExists(ExpandConstant('{userprograms}\Plan-B Windows.lnk')) and
    not FileExists(ExpandConstant('{app}\.fork-shortcut.lnk'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Target, Previous: String;
  Entry: TFindRec;
begin
  InitializeUpgradeInventory;
  Target := ExpandConstant('{localappdata}\Programs\PlanB.Windows');
  if LoginRecoveryRequired then
    Result := LoginRecoveryMessage
  else if not ShortcutOwnershipReady then
    Result := ShortcutRecoveryMessage
  else if not StartupOwnershipReady then
    Result := StartupRecoveryMessage
  else if CompareText(ExpandConstant('{app}'), Target) <> 0 then
    Result := 'Install in the default per-user directory.'
  else if RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\PlanB.Windows') then
    Result := 'Remove the development build in Installed Apps before continuing.'
  else if DirExists(Target) then begin
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\PlanB.Windows_is1',
        'InstallLocation', Previous) and (CompareText(RemoveBackslash(Previous), Target) = 0)
        and FileExists(Target + '\unins000.dat') then begin
      Result := PrepareReleasedUpgrade;
      exit;
    end;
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

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin
    try
      CompleteReleasedUpgrade;
    except
      UpgradeFailed := True;
      RaiseException(GetExceptionMessage);
    end;
  end;
end;

function InstallationCommitted: Boolean;
begin
  Result := UpgradeCommitted and not UpgradeFailed;
end;

function GetCustomSetupExitCode: Integer;
begin
  { Inno reports ssPostInstall exceptions after its own successful file phase.
    A retained incomplete transaction must never be reported as success. }
  if UpgradeFailed or (UpgradeActive and not UpgradeCommitted) then Result := 9
  else Result := 0;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = wpFinished) and UpgradeFailed then begin
    WizardForm.FinishedHeadingLabel.Caption := 'Installation needs recovery';
    WizardForm.FinishedLabel.Caption := UpgradeRecoveryMessage;
  end;
end;

procedure DeinitializeSetup;
begin
  if UpgradeActive and not UpgradeCommitted then RestoreReleasedUpgrade;
end;
