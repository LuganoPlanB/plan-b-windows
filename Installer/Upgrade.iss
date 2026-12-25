{ SPDX-License-Identifier: GPL-3.0-or-later
  No prior uninstaller is executed and no prior uninstall-log content is trusted.
  The published payload inventory is the only prior-file ownership authority. }
const
  UpgradeKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\PlanB.Windows_is1';
  InstallerOwnershipKey = 'Software\PlanB.Windows\InstallerOwnership';
  StartupKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
var
  BackupRoot, BackupArchive, RegistrationDigest: String;
  RegistrationSaved, BackupReady: Boolean;
  PriorShortcut: Variant;
  OwnershipSnapshotNumber: Integer;

function UpgradeHexText(Value: String): String;
var I: Integer;
begin
  Result := '';
  for I := 1 to Length(Value) do Result := Result + Lowercase(Format('%.4x', [Ord(Value[I])]));
end;

function ExportUpgradeKey(Key, FileName, Field: String; Optional: Boolean): Boolean;
var Code: Integer; Destination: String;
begin
  Result := False;
  if not RegKeyExists(HKCU64, Key) then begin
    if not Optional then exit;
    SetIniString('Upgrade', Field + 'Exists', '0', BackupRoot + '\journal.ini');
    Result := True;
    exit;
  end;
  Destination := BackupRoot + '\' + FileName;
  if FileExists(Destination) then exit;
  if not Exec(ExpandConstant('{sys}\reg.exe'), 'export "HKCU\' + Key + '" "' +
    Destination + '" /y', '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then exit;
  SetIniString('Upgrade', Field + 'Exists', '1', BackupRoot + '\journal.ini');
  SetIniString('Upgrade', Field + 'File', FileName, BackupRoot + '\journal.ini');
  SetIniString('Upgrade', Field + 'SHA256', GetSHA256OfFile(Destination), BackupRoot + '\journal.ini');
  Result := True;
end;

function CaptureUpgradeOwnership: Boolean;
var Name, Expected, Actual: String;
begin
  Result := True;
  if not UpgradeActive then exit;
  Expected := GetIniString('Upgrade', 'CreatedShortcutSHA256', '', BackupRoot + '\journal.ini');
  if Expected <> '' then begin
    if not RegQueryStringValue(HKCU64, InstallerOwnershipKey, 'PlanBShortcutSHA256', Actual) or
      (CompareText(Actual, Expected) <> 0) then begin Result := False; exit; end;
  end;
  OwnershipSnapshotNumber := OwnershipSnapshotNumber + 1;
  Name := 'ownership-expected-' + IntToStr(OwnershipSnapshotNumber) + '.reg';
  Result := ExportUpgradeKey(InstallerOwnershipKey, Name, 'ExpectedOwnership', True);
end;

function CaptureUpgradeRegistration: Boolean;
begin
  { Record only at the engine's post-install boundary, never by observing an
    arbitrary later state in the failure/recovery handler. }
  Result := ExportUpgradeKey(UpgradeKey, 'registration-expected.reg', 'ExpectedRegistration', False);
end;

function UpgradeFileAttributes(Name: String): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function OpenProtectedFile(Name: String; Access, Share, Security, Creation,
  Flags, Template: LongWord): LongWord;
  external 'CreateFileW@kernel32.dll stdcall';
function CloseProtectedFile(Handle: LongWord): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function PlainPath(Name: String): Boolean;
var
  Attributes: LongWord;
  Parent: String;
begin
  Result := False;
  while Name <> '' do begin
    Attributes := UpgradeFileAttributes(Name);
    if (Attributes <> $FFFFFFFF) and ((Attributes and $400) <> 0) then exit;
    Parent := ExtractFileDir(Name);
    if Parent = Name then break;
    Name := Parent;
  end;
  Result := True;
end;

function MatchesFile(Name, Digest: String): Boolean;
begin
  Result := False;
  if not PlainPath(Name) or not FileExists(Name) then exit;
  try
    Result := CompareText(GetSHA256OfFile(Name), Digest) = 0;
  except
    Result := False;
  end;
end;

procedure ProtectFileFromPriorLog(Name: String);
var
  Handle: LongWord;
  Count: Integer;
begin
  if not PlainPath(Name) then RaiseException('A retained path is a reparse point. No uninstall was started.');
  { Share reads only: inherited Inno deletion entries cannot delete this file.
    Keep the handle until all uninstall-log entries have been processed. }
  Handle := OpenProtectedFile(Name, $80000000, 1, 0, 3, $80, 0);
  if Handle = $FFFFFFFF then RaiseException('A retained file could not be protected. Close applications using it and retry.');
  Count := GetArrayLength(ProtectedFiles);
  SetArrayLength(ProtectedFiles, Count + 1);
  ProtectedFiles[Count] := Handle;
end;

procedure ReleaseProtectedFiles;
var I: Integer;
begin
  for I := 0 to GetArrayLength(ProtectedFiles) - 1 do CloseProtectedFile(ProtectedFiles[I]);
  SetArrayLength(ProtectedFiles, 0);
end;

procedure ProtectRetiredPaths;
var I: Integer; Name: String;
begin
  for I := 0 to GetArrayLength(ReleasedFiles) - 1 do
    if ReleasedFiles[I].Stale then begin
      Name := ExpandConstant('{app}\') + ReleasedFiles[I].RelativeName;
      if FileExists(Name) then ProtectFileFromPriorLog(Name);
    end;
end;

function StartupRecoveryMessage: String;
begin
  Result := 'Startup ownership information needs recovery. Keep the installation and its registrations. ' +
    'No startup command was removed. See RECOVERY.md before retrying.';
end;

function StartupOwnershipReady: Boolean;
var Status: Longint; Kind, Size: LongWord; Saved, Expected: String;
begin
  Result := False;
  Status := ReadRegistrationStatus($80000001, InstallerOwnershipKey,
    'PlanBStartupCommand', $10010002, Kind, 0, Size);
  if (Status = 2) or (Status = 3) then begin Result := True; exit; end;
  Expected := '"' + ExpandConstant('{app}\PlanBDesktop.exe') + '"';
  if (Status <> 0) or (Kind <> 1) or (Size > LongWord((Length(Expected) + 2) * 2)) then exit;
  if not RegQueryStringValue(HKCU64, InstallerOwnershipKey, 'PlanBStartupCommand', Saved) or
    (Saved <> Expected) then exit;
  Status := ReadRegistrationStatus($80000001, StartupKey, 'PlanB.Windows',
    $10010002, Kind, 0, Size);
  { A different string type is a user edit, not this receipt's command. }
  Result := (Status = 0) or (Status = 2) or (Status = 3) or (Status = 1630);
end;

procedure RemoveMigratedStartup;
var Expected, Actual: String; Status: Longint; Kind, Size: LongWord;
begin
  if not StartupOwnershipReady then RaiseException(StartupRecoveryMessage);
  if not RegQueryStringValue(HKCU64, InstallerOwnershipKey, 'PlanBStartupCommand', Expected) then exit;
  Status := ReadRegistrationStatus($80000001, StartupKey, 'PlanB.Windows',
    $10010002, Kind, 0, Size);
  if (Status = 0) and (Kind = 1) and (Size <= 65536) and
    RegQueryStringValue(HKCU64, StartupKey, 'PlanB.Windows', Actual) and (Actual = Expected) then
    if not RegDeleteValue(HKCU64, StartupKey, 'PlanB.Windows') then
      RaiseException('The owned startup registration could not be removed.');
end;

procedure RemoveInstallerOwnership;
begin
  RegDeleteValue(HKCU64, InstallerOwnershipKey, 'PlanBStartupCommand');
  RegDeleteValue(HKCU64, InstallerOwnershipKey, 'PlanBShortcutSHA256');
  RegDeleteValue(HKCU64, InstallerOwnershipKey, 'PlanBInstallerOwnershipSchema');
  RegDeleteValue(HKCU64, InstallerOwnershipKey, 'PlanBUpgradeBackupPath');
  RegDeleteKeyIfEmpty(HKCU64, InstallerOwnershipKey);
  RegDeleteKeyIfEmpty(HKCU64, 'Software\PlanB.Windows');
end;

function UpgradeRecoveryMessage: String;
begin
  Result := 'The existing installation cannot be safely upgraded automatically. ' +
    'Keep its files, profiles and registrations. See RECOVERY.md, Released installer upgrade recovery. ' +
    'If .planb-upgrade exists, retain it: it contains the original bytes and upgrade journal. ' +
    'No previous uninstaller will be run.';
end;

function SaveOriginal(RelativeName, Digest: String): Boolean;
var Source, Destination: String;
begin
  Source := ExpandConstant('{app}\') + RelativeName;
  Destination := BackupRoot + '\payload\' + RelativeName;
  Result := MatchesFile(Source, Digest) and ForceDirectories(ExtractFileDir(Destination)) and
    CopyFile(Source, Destination, True) and MatchesFile(Destination, Digest);
end;

function ExportRegistration: Boolean;
var Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\reg.exe'),
    'export "HKCU\' + UpgradeKey + '" "' + BackupRoot + '\registration.reg" /y',
    '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  if Result then begin
    RegistrationDigest := GetSHA256OfFile(BackupRoot + '\registration.reg');
    RegistrationSaved := True;
    SetIniString('Upgrade', 'RegistrationSHA256', RegistrationDigest, BackupRoot + '\journal.ini');
  end;
end;

function PrepareReleasedUpgrade: String;
var
  I, J: Integer;
  Name, Version, Actual, Expected, Link, Hash: String;
  Schema, ValueType, DataSize: LongWord;
  Status: Longint;
  Found: Boolean;
  OriginalStartupExists: Boolean;
  OriginalStartupDigest: String;
  Names: TArrayOfString;
begin
  Result := UpgradeRecoveryMessage;
  OriginalStartupExists := False;
  if UpgradeActive and BackupReady then begin Result := ''; exit; end;
  BackupRoot := ExpandConstant('{app}\.planb-upgrade');
  if not PlainPath(ExpandConstant('{app}')) then exit;
  if RegQueryDWordValue(HKCU64, InstallerOwnershipKey, 'PlanBInstallerOwnershipSchema', Schema) then begin
    if (Schema = 1) and (not DirExists(BackupRoot) or
      (GetIniString('Upgrade', 'Phase', '', BackupRoot + '\journal.ini') = 'Committed')) then Result := '';
    exit;
  end;
  if DirExists(BackupRoot) or FileExists(BackupRoot) then exit;
  { Recovery exports are deliberately bounded to these leaf keys. Unknown
    transaction receipts or nested registrations require manual reconciliation. }
  if not RegGetSubkeyNames(HKCU64, UpgradeKey, Names) or (GetArrayLength(Names) <> 0) then exit;
  if RegKeyExists(HKCU64, InstallerOwnershipKey) then begin
    if not RegGetSubkeyNames(HKCU64, InstallerOwnershipKey, Names) or (GetArrayLength(Names) <> 0) then exit;
    if RegValueExists(HKCU64, InstallerOwnershipKey, 'PlanBInstallerOwnershipSchema') or
      RegValueExists(HKCU64, InstallerOwnershipKey, 'PlanBShortcutSHA256') or
      RegValueExists(HKCU64, InstallerOwnershipKey, 'PlanBStartupCommand') or
      RegValueExists(HKCU64, InstallerOwnershipKey, 'PlanBUpgradeBackupPath') then exit;
  end;
  if not RegGetValueNames(HKCU64, UpgradeKey, Names) then exit;
  for I := 0 to GetArrayLength(Names) - 1 do
    if (Pos(#13, Names[I]) <> 0) or (Pos(#10, Names[I]) <> 0) then exit;
  BackupArchive := ExpandConstant('{localappdata}\PlanB.Windows-UpgradeBackups\') +
    GetDateTimeString('yyyymmddhhnnsszzz', '-', ':');
  if not PlainPath(BackupArchive) or DirExists(BackupArchive) or FileExists(BackupArchive) then exit;
  if not RegQueryStringValue(HKCU64, UpgradeKey, 'DisplayVersion', Version) or (Version <> '0.1.0') then exit;
  for I := 0 to GetArrayLength(ReleasedFiles) - 1 do begin
    Name := ExpandConstant('{app}\') + ReleasedFiles[I].RelativeName;
    if not MatchesFile(Name, ReleasedFiles[I].Digest) then exit;
    if (UpgradeFileAttributes(Name) and 1) <> 0 then exit;
  end;
  { A new-only destination cannot acquire a pre-existing personal file. }
  for I := 0 to GetArrayLength(CurrentFiles) - 1 do begin
    Name := ExpandConstant('{app}\') + CurrentFiles[I].RelativeName;
    if not PlainPath(Name) then exit;
    if FileExists(Name) or DirExists(Name) then begin
      Found := False;
      for J := 0 to GetArrayLength(ReleasedFiles) - 1 do
        if CompareText(CurrentFiles[I].RelativeName, ReleasedFiles[J].RelativeName) = 0 then Found := True;
      if not Found then exit;
    end;
  end;
  if not PlainPath(ExpandConstant('{app}\unins000.exe')) or
    not PlainPath(ExpandConstant('{app}\unins000.dat')) or
    not FileExists(ExpandConstant('{app}\unins000.exe')) then exit;
  Expected := '"' + ExpandConstant('{app}\') + ReleasedGui + '"';
  Status := ReadRegistrationStatus($80000001, StartupKey, 'PlanB.Windows',
    $1001FFFF, ValueType, 0, DataSize);
  if (Status <> 2) and (Status <> 3) then begin
    if (Status <> 0) or (ValueType <> 1) or (DataSize > 16384) or
      not RegQueryStringValue(HKCU64, StartupKey, 'PlanB.Windows', Actual) then exit;
    OriginalStartupExists := True;
    OriginalStartupDigest := GetSHA256OfString(UpgradeHexText(Actual));
    if Actual = Expected then begin
      UpgradeRunRelated := True;
      UpgradeRunValue := Actual;
    end else if LoginCommandReferencesTarget(Actual, ExpandConstant('{app}'), GetShortName(ExpandConstant('{app}'))) then exit;
  end;
  Link := ExpandConstant('{userprograms}\Plan-B Windows.lnk');
  if FileExists(Link) then begin
    if not PlainPath(Link) then exit;
    try
      PriorShortcut := CreateOleObject('WScript.Shell');
      PriorShortcut := PriorShortcut.CreateShortcut(Link);
      if CompareText(PriorShortcut.TargetPath, ExpandConstant('{app}\') + ReleasedGui) = 0 then begin
        if (PriorShortcut.Arguments <> '') or (PriorShortcut.Description <> '') or
          (CompareText(PriorShortcut.WorkingDirectory, ExpandConstant('{app}')) <> 0) or
          ((PriorShortcut.IconLocation <> '') and (PriorShortcut.IconLocation <> ',0')) or
          (PriorShortcut.Hotkey <> '') or (PriorShortcut.WindowStyle <> 1) then exit;
        UpgradeLinkRelated := True;
        UpgradeLinkDigest := GetSHA256OfFile(Link);
      end else if LoginCommandReferencesTarget(PriorShortcut.TargetPath,
        ExpandConstant('{app}'), GetShortName(ExpandConstant('{app}'))) then exit;
    except
      exit;
    end;
  end;
  { Finish all identity and collision checks before creating a recovery journal. }
  if not ForceDirectories(BackupRoot) then exit;
  UpgradeActive := True;
  SetIniString('Upgrade', 'Phase', 'CopyingOriginals', BackupRoot + '\journal.ini');
  SetIniString('Upgrade', 'ReleasedManifestSHA256', ReleasedManifestDigest, BackupRoot + '\journal.ini');
  SetIniString('Upgrade', 'SetupSHA256', GetSHA256OfFile(ExpandConstant('{srcexe}')), BackupRoot + '\journal.ini');
  SetIniString('Upgrade', 'ArchiveDestination', BackupArchive, BackupRoot + '\journal.ini');
  SetIniInt('Upgrade', 'CurrentCount', GetArrayLength(CurrentFiles), BackupRoot + '\journal.ini');
  for I := 0 to GetArrayLength(CurrentFiles) - 1 do begin
    SetIniString('CurrentPaths', IntToStr(I), CurrentFiles[I].RelativeName, BackupRoot + '\journal.ini');
    SetIniString('CurrentHashes', IntToStr(I), CurrentFiles[I].Digest, BackupRoot + '\journal.ini');
  end;
  if not ExportRegistration then exit;
  SetIniInt('Upgrade', 'OriginalRegistrationNameCount', GetArrayLength(Names), BackupRoot + '\journal.ini');
  for I := 0 to GetArrayLength(Names) - 1 do
    SetIniString('OriginalRegistrationNamesHex', IntToStr(I), UpgradeHexText(Names[I]), BackupRoot + '\journal.ini');
  if RegKeyExists(HKCU64, 'Software\PlanB.Windows') then
    SetIniString('Upgrade', 'OriginalOwnershipParentExists', '1', BackupRoot + '\journal.ini')
  else SetIniString('Upgrade', 'OriginalOwnershipParentExists', '0', BackupRoot + '\journal.ini');
  if not ExportUpgradeKey(InstallerOwnershipKey, 'ownership-original.reg', 'OriginalOwnership', True) then exit;
  for I := 0 to GetArrayLength(ReleasedFiles) - 1 do
    if not SaveOriginal(ReleasedFiles[I].RelativeName, ReleasedFiles[I].Digest) then exit;
  for I := 0 to 1 do begin
    if I = 0 then Name := 'unins000.exe' else Name := 'unins000.dat';
    Hash := GetSHA256OfFile(ExpandConstant('{app}\') + Name);
    if not SaveOriginal(Name, Hash) then exit;
    SetIniString('Uninstaller', Name, Hash, BackupRoot + '\journal.ini');
  end;
  if UpgradeLinkRelated then begin
    if not CopyFile(Link, BackupRoot + '\shortcut.lnk', True) or
      not MatchesFile(BackupRoot + '\shortcut.lnk', UpgradeLinkDigest) then exit;
    SetIniString('Upgrade', 'ShortcutSHA256', UpgradeLinkDigest, BackupRoot + '\journal.ini');
  end;
  if FileExists(Link) then SetIniString('Upgrade', 'OriginalShortcutExists', '1', BackupRoot + '\journal.ini')
  else SetIniString('Upgrade', 'OriginalShortcutExists', '0', BackupRoot + '\journal.ini');
  if OriginalStartupExists then begin
    SetIniString('Upgrade', 'OriginalStartupExists', '1', BackupRoot + '\journal.ini');
    SetIniString('Upgrade', 'OriginalStartupValueDigest', OriginalStartupDigest, BackupRoot + '\journal.ini');
  end else SetIniString('Upgrade', 'OriginalStartupExists', '0', BackupRoot + '\journal.ini');
  if UpgradeRunRelated then begin
    SetIniString('Upgrade', 'OriginalStartupOwned', '1', BackupRoot + '\journal.ini');
    SetIniString('Upgrade', 'StartupCommand', UpgradeRunValue, BackupRoot + '\journal.ini');
  end else SetIniString('Upgrade', 'OriginalStartupOwned', '0', BackupRoot + '\journal.ini');
  BackupReady := True;
  SetIniString('Upgrade', 'Phase', 'OriginalsVerified', BackupRoot + '\journal.ini');
  if UpgradeLinkRelated then begin
    if not MatchesFile(Link, UpgradeLinkDigest) or not DeleteFile(Link) then exit;
  end;
  Result := '';
end;

procedure CompleteReleasedUpgrade;
var I: Integer; Name, Actual, Command: String;
begin
  if UpgradeActive then begin
    if not BackupReady then RaiseException(UpgradeRecoveryMessage);
    if not CaptureUpgradeRegistration or not CaptureUpgradeOwnership then
      RaiseException('The expected transaction registration could not be retained. ' + UpgradeRecoveryMessage);
    for I := 0 to GetArrayLength(CurrentFiles) - 1 do
      if not MatchesFile(ExpandConstant('{app}\') + CurrentFiles[I].RelativeName, CurrentFiles[I].Digest) then
        RaiseException('The installed payload did not match the candidate inventory. ' + UpgradeRecoveryMessage);
    SetIniString('Upgrade', 'ExpectedPayloadComplete', '1', BackupRoot + '\journal.ini');
    for I := 0 to GetArrayLength(ReleasedFiles) - 1 do
      if ReleasedFiles[I].Stale then begin
        Name := ExpandConstant('{app}\') + ReleasedFiles[I].RelativeName;
        if not MatchesFile(Name, ReleasedFiles[I].Digest) or not DeleteFile(Name) then
          RaiseException('A retired owned file changed or is in use. ' + UpgradeRecoveryMessage);
      end;
    if UpgradeRunRelated then begin
      if not RegQueryStringValue(HKCU64, StartupKey, 'PlanB.Windows', Actual) or (Actual <> UpgradeRunValue) then
        RaiseException('The startup command changed during setup. ' + UpgradeRecoveryMessage);
      Command := '"' + ExpandConstant('{app}\PlanBDesktop.exe') + '"';
      if not RegWriteStringValue(HKCU64, InstallerOwnershipKey, 'PlanBStartupCommand', Command) or
        not CaptureUpgradeOwnership then
        RaiseException('The owned startup receipt could not be retained. ' + UpgradeRecoveryMessage);
      if not RegWriteStringValue(HKCU64, StartupKey, 'PlanB.Windows', Command) then
        RaiseException('The owned startup registration could not be migrated. ' + UpgradeRecoveryMessage);
    end;
  end;
  if not RegWriteDWordValue(HKCU64, InstallerOwnershipKey, 'PlanBInstallerOwnershipSchema', 1) then
    RaiseException('Installer ownership could not be recorded.');
  if not CaptureUpgradeOwnership then RaiseException('Installer ownership snapshot could not be retained.');
  if UpgradeActive then begin
    if not RegWriteStringValue(HKCU64, InstallerOwnershipKey, 'PlanBUpgradeBackupPath', BackupArchive) or
      not CaptureUpgradeOwnership then
      RaiseException('The archive receipt could not be retained. ' + UpgradeRecoveryMessage);
    if not ForceDirectories(ExtractFileDir(BackupArchive)) or
      not RenameFile(BackupRoot, BackupArchive) then
      RaiseException('The verified originals could not be archived outside the installation. ' + UpgradeRecoveryMessage);
    BackupRoot := BackupArchive;
    SetIniString('Upgrade', 'Phase', 'Committed', BackupRoot + '\journal.ini');
  end;
  UpgradeCommitted := True;
  { Original bytes remain outside the installed application and are never added
    to either old or new uninstall deletion inventories. }
end;

procedure RestoreReleasedUpgrade;
var I: Integer; Name: String;
begin
  { An interrupted Inno install can change its own uninstall log. Do not execute
    that log, guess state, or overwrite subsequent user edits in a cleanup event.
    Originals and the fixed recovery journal survive for explicit recovery. }
  if BackupRoot <> '' then begin
    if BackupReady then begin
      for I := 0 to 1 do begin
        if I = 0 then Name := 'unins000.exe' else Name := 'unins000.dat';
        try
          if PlainPath(ExpandConstant('{app}\') + Name) and FileExists(ExpandConstant('{app}\') + Name) then
            SetIniString('RecoveryUninstallerHashes', Name,
              GetSHA256OfFile(ExpandConstant('{app}\') + Name), BackupRoot + '\journal.ini');
        except
          Log('Uninstall snapshot unavailable; explicit recovery must refuse unknown bytes.');
        end;
      end;
    end;
    SetIniString('Upgrade', 'Phase', 'RecoveryRequired', BackupRoot + '\journal.ini');
    Log(UpgradeRecoveryMessage);
  end;
end;
