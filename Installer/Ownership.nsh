; Per-user registry ownership. Never reacquire a value changed after installation.
!macro AcquireValue LABEL KEY VALUE
  ReadRegStr $0 HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Owned"
  ${If} $0 == ""
    System::Call 'advapi32::RegGetValueW(i 0x80000001, w "${KEY}", w "${VALUE}", i 0x10000006, *i.r2, p 0, p 0)i.r1'
    ${If} $1 == 2
      WriteRegDWORD HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Type" 0
    ${ElseIf} $1 == 0
      ReadRegStr $3 HKCU "${KEY}" "${VALUE}"
      WriteRegStr HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Previous" "$3"
      WriteRegDWORD HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Type" $2
    ${Else}
      ; Unsupported registry types and unreadable values are left untouched.
      Goto acquire_${LABEL}_end
    ${EndIf}
    StrCpy $0 '$\"$INSTDIR\CairoDesktop.exe$\"'
    WriteRegStr HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Owned" "$0"
    WriteRegStr HKCU "${KEY}" "${VALUE}" "$0"
  ${EndIf}
  acquire_${LABEL}_end:
!macroend

!macro RestoreValue LABEL KEY VALUE
  ReadRegStr $0 HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Owned"
  ReadRegStr $1 HKCU "${KEY}" "${VALUE}"
  System::Call 'advapi32::RegGetValueW(i 0x80000001, w "${KEY}", w "${VALUE}", i 0x10000006, *i.r4, p 0, p 0)i.r5'
  ${If} $0 != ""
  ${AndIf} $0 == $1
  ${AndIf} $4 == 1
  ${AndIf} $5 == 0
    ReadRegDWORD $2 HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Type"
    ReadRegStr $3 HKCU "Software\${FORK_ID}\Ownership" "${LABEL}Previous"
    ${If} $2 == 0
      DeleteRegValue HKCU "${KEY}" "${VALUE}"
    ${ElseIf} $2 == 1
      WriteRegStr HKCU "${KEY}" "${VALUE}" "$3"
    ${ElseIf} $2 == 2
      WriteRegExpandStr HKCU "${KEY}" "${VALUE}" "$3"
    ${EndIf}
  ${EndIf}
!macroend

; Compare real token SIDs, allowing elevated same-account installs but refusing
; a different elevation account or a missing interactive shell before mutation.
!macro InteractiveOwner PREFIX
Function ${PREFIX}CheckInteractiveOwner
  StrCpy $2 0
  StrCpy $3 0
  StrCpy $5 0
  System::Call 'user32::GetShellWindow()p.r0'
  StrCmp $0 0 owner_${PREFIX}fail
  System::Call 'user32::GetWindowThreadProcessId(p r0, *i.r1)'
  System::Call 'kernel32::OpenProcess(i 0x1000, i 0, i r1)p.r2'
  StrCmp $2 0 owner_${PREFIX}fail
  System::Call 'advapi32::OpenProcessToken(p r2, i 8, *p.r3)i.r0'
  StrCmp $0 0 owner_${PREFIX}fail
  System::Call 'kernel32::GetCurrentProcess()p.r4'
  System::Call 'advapi32::OpenProcessToken(p r4, i 8, *p.r5)i.r0'
  StrCmp $0 0 owner_${PREFIX}fail
  System::Alloc 256
  Pop $6
  System::Alloc 256
  Pop $7
  System::Call 'advapi32::GetTokenInformation(p r3, i 1, p r6, i 256, *i.r9)i.r0'
  StrCmp $0 0 owner_${PREFIX}free
  System::Call 'advapi32::GetTokenInformation(p r5, i 1, p r7, i 256, *i.r9)i.r0'
  StrCmp $0 0 owner_${PREFIX}free
  System::Call '*$6(p.r8)'
  System::Call '*$7(p.r9)'
  System::Call 'advapi32::EqualSid(p r8, p r9)i.r0'
  owner_${PREFIX}free:
  System::Free $6
  System::Free $7
  System::Call 'kernel32::CloseHandle(p r5)'
  System::Call 'kernel32::CloseHandle(p r3)'
  System::Call 'kernel32::CloseHandle(p r2)'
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
