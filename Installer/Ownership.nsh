; This installer never changes Winlogon Shell. Keep the existing preview
; uninstaller and binary intact until its ownership recovery has completed.
!macro RequireCompanionLogin
  System::Call 'advapi32::RegGetValueW(i 0x80000001, w "Software\${FORK_ID}\Ownership", w "ShellOwned", i 0x1000ffff, p 0, p 0, p 0)i.r0'
  ${If} $0 != 2
  ${AndIf} $0 != 3
    Goto legacy_shell_blocked
  ${EndIf}
  System::Call 'advapi32::RegGetValueW(i 0x80000001, w "Software\${FORK_ID}\Ownership", w "ShellType", i 0x1000ffff, p 0, p 0, p 0)i.r0'
  ${If} $0 != 2
  ${AndIf} $0 != 3
    Goto legacy_shell_blocked
  ${EndIf}
  System::Call 'advapi32::RegGetValueW(i 0x80000001, w "Software\${FORK_ID}\Ownership", w "ShellPrevious", i 0x1000ffff, p 0, p 0, p 0)i.r0'
  ${If} $0 != 2
  ${AndIf} $0 != 3
    Goto legacy_shell_blocked
  ${EndIf}
  System::Call 'advapi32::RegGetValueW(i 0x80000001, w "Software\Microsoft\Windows NT\CurrentVersion\Winlogon", w "Shell", i 0x10000006, *i.r4, p 0, *i.r6)i.r5'
  ${If} $5 == 2
  ${OrIf} $5 == 3
    Goto legacy_shell_safe
  ${EndIf}
  ${If} $5 != 0
  ${OrIf} $6 > ${NSIS_MAX_STRLEN}
    Goto legacy_shell_blocked
  ${EndIf}
  ClearErrors
  ReadRegStr $0 HKCU "Software\Microsoft\Windows NT\CurrentVersion\Winlogon" "Shell"
  IfErrors legacy_shell_blocked
  ClearErrors
  ExpandEnvStrings $0 $0
  IfErrors legacy_shell_blocked
  ; Search the whole command/list, including quoted paths, arguments and stale
  ; targets. Normalize slash spelling and compare without regard to case.
  StrCpy $1 ""
  StrCpy $2 0
  legacy_shell_slash:
    StrCpy $3 $0 1 $2
    StrCmp $3 "" legacy_shell_scan
    StrCmp $3 "/" 0 +2
      StrCpy $3 "\"
    StrCpy $1 "$1$3"
    IntOp $2 $2 + 1
    Goto legacy_shell_slash
  legacy_shell_scan:
  StrCpy $2 "$INSTDIR\"
  System::Call 'shlwapi::StrStrIW(w r1, w r2)p.r3'
  StrCmp $3 0 0 legacy_shell_blocked
  GetFullPathName /SHORT $9 "$INSTDIR"
  StrCmp $9 "" +4
    StrCpy $9 "$9\"
    System::Call 'shlwapi::StrStrIW(w r1, w r9)p.r3'
    StrCmp $3 0 0 legacy_shell_blocked
  ; Canonicalize absolute directory prefixes, rather than a whole command.
  ; This resolves dot/parent segments and repeated separators while retaining
  ; quoted paths, spaces and compound commands. Arguments cannot hide an
  ; earlier target prefix by introducing later parent segments.
  StrCpy $7 0
  StrCpy $R3 0
  legacy_shell_path_start:
    StrCpy $R0 $1 1 $7
    StrCmp $R0 "" legacy_shell_safe
    ${If} $R0 == '$\"'
      IntOp $R3 $R3 ^ 1
      Goto legacy_shell_path_next
    ${EndIf}
    IntOp $8 $7 + 1
    StrCpy $R0 $1 2 $8
    StrCmp $R0 ":\" 0 legacy_shell_path_next
    StrCpy $8 $7
  legacy_shell_path_part:
    StrCpy $R0 $1 1 $8
    StrCmp $R0 "" legacy_shell_path_next
    StrCmp $R0 '$\"' legacy_shell_path_next
    ; A comma separates commands only outside a quoted path.
    ${If} $R3 == 0
      StrCmp $R0 "," legacy_shell_path_next
    ${EndIf}
    StrCmp $R0 "\" 0 legacy_shell_part_next
    IntOp $R2 $8 - $7
    IntOp $R2 $R2 + 1
    StrCpy $5 $1 $R2 $7
    System::Call 'kernel32::GetFullPathNameW(w r5, i ${NSIS_MAX_STRLEN}, w .r4, p 0)i.r6'
    ${If} $6 == 0
    ${OrIf} $6 >= ${NSIS_MAX_STRLEN}
      Goto legacy_shell_blocked
    ${EndIf}
    StrCpy $4 "$4\"
    System::Call 'shlwapi::StrStrIW(w r4, w r2)p.r3'
    StrCmp $3 0 0 legacy_shell_blocked
    StrCmp $9 "" legacy_shell_part_next
    System::Call 'shlwapi::StrStrIW(w r4, w r9)p.r3'
    StrCmp $3 0 0 legacy_shell_blocked
  legacy_shell_part_next:
    IntOp $8 $8 + 1
    Goto legacy_shell_path_part
  legacy_shell_path_next:
    IntOp $7 $7 + 1
    Goto legacy_shell_path_start
  legacy_shell_blocked:
  SetErrorLevel 5
  IfSilent +2
    MessageBox MB_OK|MB_ICONSTOP "An earlier Plan-B login registration needs recovery. Start %WINDIR%\explorer.exe from Task Manager and close Plan-B. Follow the preview recovery instructions before using the existing uninstaller (RemovePlanBWindows.exe): a changed Shell value may need repair first. Do not delete its installation folder. No login settings or files were changed."
  Quit
  legacy_shell_safe:
!macroend

; Settings acquires this separate receipt only when creating an absent Run
; value in the recognized current preview cohort. Identical pre-existing values
; never become owned merely because they target this application.
!macro CheckDesktopStartupReceipt
  System::Call 'advapi32::RegGetValueW(i 0x80000001, w "Software\${FORK_ID}\Ownership", w "DesktopStartupOwned", i 0x10000002, *i.r4, p 0, *i.r6)i.r5'
  ${If} $5 == 2
  ${OrIf} $5 == 3
    Goto desktop_receipt_checked
  ${EndIf}
  ${If} $5 != 0
  ${OrIf} $6 > ${NSIS_MAX_STRLEN}
    Goto desktop_receipt_invalid
  ${EndIf}
  ClearErrors
  ReadRegDWORD $0 HKCU "Software\${FORK_ID}\Ownership" "DesktopStartupReceiptSchema"
  IfErrors desktop_receipt_invalid
  StrCmp $0 1 0 desktop_receipt_invalid
  ReadRegStr $0 HKCU "Software\${FORK_ID}\Ownership" "DesktopStartupOwned"
  IfErrors desktop_receipt_invalid
  StrCpy $1 '$\"$INSTDIR\PlanBDesktop.exe$\"'
  StrCmpS $0 $1 desktop_receipt_checked desktop_receipt_invalid
  desktop_receipt_invalid:
  SetErrorLevel 5
  Abort "Startup ownership needs recovery. Keep the installation and its registrations. No files were removed. See RECOVERY.md."
  desktop_receipt_checked:
!macroend

!macro RemoveDesktopStartupReceipt
  ClearErrors
  ReadRegStr $0 HKCU "Software\${FORK_ID}\Ownership" "DesktopStartupOwned"
  IfErrors desktop_receipt_removed
  System::Call 'advapi32::RegGetValueW(i 0x80000001, w "Software\Microsoft\Windows\CurrentVersion\Run", w "${FORK_ID}", i 0x10000002, *i.r4, p 0, *i.r6)i.r5'
  ${If} $5 == 2
  ${OrIf} $5 == 3
  ${OrIf} $5 == 1630
    Goto desktop_receipt_removed
  ${EndIf}
  ${If} $5 != 0
  ${OrIf} $6 > ${NSIS_MAX_STRLEN}
    Goto desktop_receipt_remove_failed
  ${EndIf}
  ReadRegStr $1 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "${FORK_ID}"
  IfErrors desktop_receipt_remove_failed
  StrCmpS $0 $1 0 desktop_receipt_removed
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "${FORK_ID}"
  IfErrors desktop_receipt_remove_failed
  Goto desktop_receipt_removed
  desktop_receipt_remove_failed:
  SetErrorLevel 5
  Abort "The owned startup value could not be inspected or removed. Keep the installation and retry after recovery."
  desktop_receipt_removed:
!macroend

; Per-user Run ownership. Never reacquire a value changed after installation.
!macro AcquireValue LABEL KEY VALUE
  ; Settings already owns this opt-in. Do not record a second receipt or
  ; reacquire a command that the user changed or deleted after opt-in.
  System::Call 'advapi32::RegGetValueW(i 0x80000001, w "Software\${FORK_ID}\Ownership", w "DesktopStartupOwned", i 0x1000ffff, p 0, p 0, p 0)i.r1'
  ${If} $1 != 2
  ${AndIf} $1 != 3
    Goto acquire_${LABEL}_end
  ${EndIf}
  ReadRegStr $0 HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Owned"
  ${If} $0 == ""
    System::Call 'advapi32::RegGetValueW(i 0x80000001, w "${KEY}", w "${VALUE}", i 0x10000006, *i.r2, p 0, *i.r6)i.r1'
    ClearErrors
    ${If} $1 == 2
      WriteRegDWORD HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Type" 0
    ${ElseIf} $1 == 0
      ${If} $6 > ${NSIS_MAX_STRLEN}
        ; Conservatively reject values larger than the Unicode string buffer.
        Goto acquire_${LABEL}_end
      ${EndIf}
      ReadRegStr $3 HKCU "${KEY}" "${VALUE}"
      IfErrors acquire_${LABEL}_end
      WriteRegStr HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Previous" "$3"
      WriteRegDWORD HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Type" $2
    ${Else}
      ; Unsupported registry types and unreadable values are left untouched.
      Goto acquire_${LABEL}_end
    ${EndIf}
    IfErrors acquire_${LABEL}_failed
    StrCpy $0 '$\"$INSTDIR\PlanBDesktop.exe$\"'
    WriteRegStr HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Owned" "$0"
    WriteRegStr HKCU "${KEY}" "${VALUE}" "$0"
    IfErrors acquire_${LABEL}_failed
  ${EndIf}
  Goto acquire_${LABEL}_end
  acquire_${LABEL}_failed:
  SetErrorLevel 5
  Abort "Unable to persist registration ownership. Existing recovery state was retained."
  acquire_${LABEL}_end:
!macroend

!macro RestoreValue LABEL KEY VALUE
  ; Validate saved metadata before deciding whether the live value is still
  ; ours. Query status distinguishes absence/user changes from read failures.
  System::Call 'advapi32::RegGetValueW(i 0x80000001, w "Software\${FORK_ID}\Ownership", w "${LABEL}Owned", i 0x10000002, *i.r4, p 0, *i.r6)i.r5'
  ${If} $5 == 2
  ${OrIf} $5 == 3
    System::Call 'advapi32::RegGetValueW(i 0x80000001, w "Software\${FORK_ID}\Ownership", w "${LABEL}Type", i 0x1000ffff, p 0, p 0, p 0)i.r5'
    ${If} $5 != 2
    ${AndIf} $5 != 3
      Goto restore_${LABEL}_failed
    ${EndIf}
    System::Call 'advapi32::RegGetValueW(i 0x80000001, w "Software\${FORK_ID}\Ownership", w "${LABEL}Previous", i 0x1000ffff, p 0, p 0, p 0)i.r5'
    ${If} $5 != 2
    ${AndIf} $5 != 3
      Goto restore_${LABEL}_failed
    ${EndIf}
    Goto restore_${LABEL}_end
  ${EndIf}
  ${If} $5 != 0
  ${OrIf} $6 > ${NSIS_MAX_STRLEN}
    Goto restore_${LABEL}_failed
  ${EndIf}
  ClearErrors
  ReadRegStr $0 HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Owned"
  IfErrors restore_${LABEL}_failed
  StrCpy $1 '$\"$INSTDIR\PlanBDesktop.exe$\"'
  StrCmpS $0 $1 0 restore_${LABEL}_failed
  ClearErrors
  ReadRegDWORD $2 HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Type"
  IfErrors restore_${LABEL}_failed
  ${If} $2 != 0
  ${AndIf} $2 != 1
  ${AndIf} $2 != 2
    Goto restore_${LABEL}_failed
  ${EndIf}
  ${If} $2 != 0
    System::Call 'advapi32::RegGetValueW(i 0x80000001, w "Software\${FORK_ID}\Ownership", w "${LABEL}Previous", i 0x10000002, *i.r4, p 0, *i.r6)i.r5'
    ${If} $5 != 0
    ${OrIf} $6 > ${NSIS_MAX_STRLEN}
      Goto restore_${LABEL}_failed
    ${EndIf}
    ClearErrors
    ReadRegStr $3 HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Previous"
    IfErrors restore_${LABEL}_failed
  ${EndIf}
  System::Call 'advapi32::RegGetValueW(i 0x80000001, w "${KEY}", w "${VALUE}", i 0x10000006, *i.r4, p 0, *i.r6)i.r5'
  ${If} $5 == 2
  ${OrIf} $5 == 3
  ${OrIf} $5 == 1630
    Goto restore_${LABEL}_end
  ${EndIf}
  ${If} $5 != 0
    Goto restore_${LABEL}_failed
  ${EndIf}
  ${If} $4 != 1
  ${OrIf} $6 > ${NSIS_MAX_STRLEN}
    Goto restore_${LABEL}_end
  ${EndIf}
  ClearErrors
  ReadRegStr $1 HKCU "${KEY}" "${VALUE}"
  IfErrors restore_${LABEL}_failed
  StrCmpS $0 $1 0 restore_${LABEL}_end
  ClearErrors
  ${If} $2 == 0
    DeleteRegValue HKCU "${KEY}" "${VALUE}"
  ${ElseIf} $2 == 1
    WriteRegStr HKCU "${KEY}" "${VALUE}" "$3"
  ${ElseIf} $2 == 2
    WriteRegExpandStr HKCU "${KEY}" "${VALUE}" "$3"
  ${EndIf}
  IfErrors restore_${LABEL}_failed
  Goto restore_${LABEL}_end
  restore_${LABEL}_failed:
  SetErrorLevel 5
  Abort "Unable to restore prior registration. Recovery state was retained."
  restore_${LABEL}_end:
!macroend

; Resolve the session's interactive account through WTS even while Explorer is
; absent, then compare SIDs with the installer token. No shell process is needed.
!macro InteractiveOwner PREFIX
Function ${PREFIX}CheckInteractiveOwner
  System::Call 'wtsapi32::WTSQuerySessionInformationW(p 0, i -1, i 5, *p.r0, *i.r1)i.r2'
  StrCmp $2 0 owner_${PREFIX}fail
  System::Call 'kernel32::lstrcpynW(w .r3, p r0, i ${NSIS_MAX_STRLEN})'
  System::Call 'wtsapi32::WTSFreeMemory(p r0)'
  StrCmp $3 "" owner_${PREFIX}fail
  System::Call 'wtsapi32::WTSQuerySessionInformationW(p 0, i -1, i 7, *p.r0, *i.r1)i.r2'
  StrCmp $2 0 owner_${PREFIX}fail
  System::Call 'kernel32::lstrcpynW(w .r4, p r0, i ${NSIS_MAX_STRLEN})'
  System::Call 'wtsapi32::WTSFreeMemory(p r0)'
  StrCpy $3 "$4\$3"
  System::Alloc 256
  Pop $6
  System::Call 'advapi32::LookupAccountNameW(p 0, w r3, p r6, *i 256, w .r4, *i ${NSIS_MAX_STRLEN}, *i.r1)i.r0'
  StrCmp $0 0 owner_${PREFIX}lookup_failed
  System::Call 'kernel32::GetCurrentProcess()p.r4'
  System::Call 'advapi32::OpenProcessToken(p r4, i 8, *p.r5)i.r0'
  StrCmp $0 0 owner_${PREFIX}lookup_failed
  System::Alloc 256
  Pop $7
  System::Call 'advapi32::GetTokenInformation(p r5, i 1, p r7, i 256, *i.r9)i.r0'
  StrCmp $0 0 owner_${PREFIX}free
  System::Call '*$7(p.r9)'
  System::Call 'advapi32::EqualSid(p r6, p r9)i.r0'
  owner_${PREFIX}free:
  System::Free $7
  System::Call 'kernel32::CloseHandle(p r5)'
  owner_${PREFIX}lookup_failed:
  System::Free $6
  StrCmp $0 0 owner_${PREFIX}fail
  Return
  owner_${PREFIX}fail:
  IfSilent +2
    MessageBox MB_ICONSTOP "Run this per-user installer as the user of the interactive desktop."
  SetErrorLevel 5
  Quit
FunctionEnd
!macroend
!insertmacro InteractiveOwner ""
!insertmacro InteractiveOwner "un."

; Compare shortcut bytes with the installed reference. Preserve pre-existing or
; subsequently edited Start menu links, including a different target.
Function un.RemoveOwnedShortcut
  ClearErrors
  FileOpen $0 "$INSTDIR\.fork-shortcut.lnk" r
  IfErrors shortcut_done
  FileOpen $1 "$SMPROGRAMS\${FORK_DISPLAY_NAME}.lnk" r
  IfErrors shortcut_close_reference
  shortcut_compare:
    ClearErrors
    FileReadByte $0 $2
    IfErrors shortcut_reference_end
    FileReadByte $1 $3
    IfErrors shortcut_close
    IntCmp $2 $3 shortcut_compare shortcut_close shortcut_close
  shortcut_reference_end:
    ClearErrors
    FileReadByte $1 $3
    IfErrors shortcut_equal shortcut_close
  shortcut_equal:
    FileClose $0
    FileClose $1
    Delete "$SMPROGRAMS\${FORK_DISPLAY_NAME}.lnk"
    Return
  shortcut_close:
    FileClose $1
  shortcut_close_reference:
    FileClose $0
  shortcut_done:
FunctionEnd
