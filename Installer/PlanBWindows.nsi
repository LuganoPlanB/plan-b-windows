;--------------------------------
; PlanBWindows.nsi

!ifndef ARCBITS | ARCNAME | NETTARGET | OUTNAME
!error "Compile PlanBWindows_x64.nsi instead."
!endif

!include "ApplicationIdentity.nsh"

!ifndef PACKAGE_INPUT | PACKAGE_OUTPUT | BUILD_VERSION
!error "Use build.ps1 -Target Package -Profile x64."
!endif

; The name of the installer
Name "${FORK_DISPLAY_NAME}"

; Use Unicode rather than ANSI
Unicode True

; The file to write
OutFile "${PACKAGE_OUTPUT}"
VIProductVersion "${BUILD_VERSION}"
VIAddVersionKey "ProductName" "${FORK_DISPLAY_NAME}"
VIAddVersionKey "FileDescription" "${FORK_DISPLAY_NAME} installer"
VIAddVersionKey "LegalCopyright" "Copyright (c) 2022 Cairo Development Team$\r$\nCopyright (C) 2026-2027 by Denis Roio, Plan-B foundation"
VIAddVersionKey "FileVersion" "${BUILD_VERSION}"
VIAddVersionKey "ProductVersion" "${BUILD_VERSION}"

; The default installation directory
InstallDir "$LOCALAPPDATA\Programs\${FORK_ID}"

; Registry key to check for directory (so if you install again, it will 
; overwrite the old one automatically)
InstallDirRegKey HKCU "Software\${FORK_ID}" "Install_Dir"

; Use the interactive user's context without requesting elevation.
RequestExecutionLevel user

!define MUI_ABORTWARNING
!include "MUI.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "Ownership.nsh"
!include "${PACKAGE_FILES}"

;--------------------------------
; Pages

  !define MUI_ICON inst_icon.ico
  !define MUI_UNICON inst_icon.ico
  ;!define MUI_COMPONENTSPAGE_SMALLDESC
  !define MUI_WELCOMEPAGE_TITLE_3LINES
  !define MUI_FINISHPAGE_TITLE_3LINES
  !define MUI_FINISHPAGE_RUN
  !define MUI_FINISHPAGE_RUN_TEXT "$(PAGE_Finish_RunText)"
  !define MUI_FINISHPAGE_RUN_FUNCTION "LaunchDesktop"
  !insertmacro MUI_PAGE_WELCOME
  !insertmacro MUI_PAGE_LICENSE "License.txt"
  !insertmacro MUI_PAGE_COMPONENTS
  !insertmacro MUI_PAGE_INSTFILES
  !insertmacro MUI_PAGE_FINISH
  
  !define MUI_WELCOMEPAGE_TITLE_3LINES
  !define MUI_FINISHPAGE_TITLE_3LINES
  !insertmacro MUI_UNPAGE_WELCOME
  !define MUI_UNCONFIRMPAGE_TEXT_TOP "$(PAGE_UnDir_TopText)"
  !insertmacro MUI_UNPAGE_CONFIRM
  !insertmacro MUI_UNPAGE_INSTFILES
  !insertmacro MUI_UNPAGE_FINISH

;--------------------------------
; Languages

!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "French"
!insertmacro MUI_LANGUAGE "Slovenian"
!insertmacro MUI_LANGUAGE "Norwegian"

;--------------------------------
; Initialization

Function .onInit
  SetShellVarContext current
  SetRegView 64
  Call CheckInteractiveOwner
  ; /D cannot redirect ownership or deletion to an arbitrary directory.
  StrCpy $INSTDIR "$LOCALAPPDATA\Programs\${FORK_ID}"
  
  Call InitializeSectionDefaults
FunctionEnd

Function un.onInit
  SetShellVarContext current
  SetRegView 64
  Call un.CheckInteractiveOwner
  StrCmp $INSTDIR "$LOCALAPPDATA\Programs\${FORK_ID}" +3
    SetErrorLevel 5
    Quit
  ReadRegStr $0 HKCU "Software\${FORK_ID}" "Install_Dir"
  StrCmp $0 $INSTDIR +3
    SetErrorLevel 5
    Quit
FunctionEnd

;--------------------------------
; Installer
    
Section "$(SECT_desktop)" desktop

  SectionIn RO

  Call AbortIfRunning
  !insertmacro CheckPackageCollisions
  SetOutPath $INSTDIR
  
  ; Put file there
  DetailPrint "Installing ${FORK_DISPLAY_NAME} files"
  File /r "${PACKAGE_INPUT}\*"
  !insertmacro RecordPackageFiles
  ReadRegDWORD $0 HKCU "Software\${FORK_ID}\Ownership" "ShortcutDecided"
  ${If} $0 != 1
    WriteRegDWORD HKCU "Software\${FORK_ID}\Ownership" "ShortcutDecided" 1
    ${IfNot} ${FileExists} "$SMPROGRAMS\${FORK_DISPLAY_NAME}.lnk"
      CreateShortcut "$INSTDIR\.fork-shortcut.lnk" "$INSTDIR\CairoDesktop.exe"
      CopyFiles /SILENT "$INSTDIR\.fork-shortcut.lnk" "$SMPROGRAMS\${FORK_DISPLAY_NAME}.lnk"
    ${EndIf}
  ${EndIf}

  ; Write the installation path into the registry
  WriteRegStr HKCU "SOFTWARE\${FORK_ID}" "Install_Dir" "$INSTDIR"
  
  ; Write the uninstall keys for Windows
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "DisplayName" "${FORK_DISPLAY_NAME}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "DisplayIcon" '"$INSTDIR\RemovePlanBWindows.exe"'
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "DisplayVersion" "${BUILD_VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "UninstallString" '"$INSTDIR\RemovePlanBWindows.exe"'
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "Publisher" "Plan-B foundation"
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "NoModify" 1
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "NoRepair" 1
  WriteUninstaller "$INSTDIR\RemovePlanBWindows.exe"

SectionEnd

; Run at startup
Section /o "$(SECT_startupCU)" startupCU
  ReadRegStr $0 HKCU "Software\${FORK_ID}\Ownership" "ShellOwned"
  ReadRegStr $1 HKCU "Software\Microsoft\Windows NT\CurrentVersion\Winlogon" "Shell"
  ${If} $0 != ""
    StrCmpS $0 $1 startup_already_shell
  ${EndIf}
  !insertmacro AcquireValue "Startup" "Software\Microsoft\Windows\CurrentVersion\Run" "${FORK_ID}"
  startup_already_shell:
  
SectionEnd

; Replace Explorer
Section /o "$(SECT_shellCU)" shellCU
  
  !insertmacro RestoreValue "Startup" "Software\Microsoft\Windows\CurrentVersion\Run" "${FORK_ID}"
  !insertmacro AcquireValue "Shell" "Software\Microsoft\Windows NT\CurrentVersion\Winlogon" "Shell"
  
SectionEnd

  ;Language strings

  LangString PAGE_Welcome_Text ${LANG_ENGLISH} "Close ${FORK_DISPLAY_NAME} before you start.$\r$\n$\r$\nClick Next to install ${FORK_DISPLAY_NAME} for your Windows account."
  LangString PAGE_Finish_RunText ${LANG_ENGLISH} "Start ${FORK_DISPLAY_NAME}"
  LangString PAGE_UnDir_TopText ${LANG_ENGLISH} "Close ${FORK_DISPLAY_NAME} before uninstalling. Setup removes the files it installed and keeps your settings, Programs menu and personal files."
  LangString DLOG_RunningText ${LANG_ENGLISH} "${FORK_DISPLAY_NAME} is running. Choose Exit from its menu, then run setup again."
  LangString DLOG_RunningText2 ${LANG_ENGLISH} "${FORK_DISPLAY_NAME} is running. Choose Exit from its menu to continue."
  LangString SECT_desktop ${LANG_ENGLISH} "${FORK_DISPLAY_NAME} (required)"
  LangString SECT_startupCU ${LANG_ENGLISH} "Run at startup (current user)"
  LangString SECT_shellCU ${LANG_ENGLISH} "Advanced: Disable Explorer (current user)"
  LangString DESC_desktop ${LANG_ENGLISH} "Installs ${FORK_DISPLAY_NAME} and its required components."
  LangString DESC_startupCU ${LANG_ENGLISH} "Start ${FORK_DISPLAY_NAME} when you sign in."
  LangString DESC_shellCU ${LANG_ENGLISH} "Use ${FORK_DISPLAY_NAME} as your shell instead of Windows Explorer. Some Microsoft Store apps and Windows features may stop working."

  LangString PAGE_Welcome_Text ${LANG_FRENCH} "Cet installateur va vous guider au long de l'installation de ${FORK_DISPLAY_NAME}.$\r$\n$\r$\nAvant d'installer, veuillez vous assurer que vous avez quitté toute instance de ${FORK_DISPLAY_NAME} encore en cours de fonctionnement.$\r$\n$\r$\nCliquez sur Suivant pour continuer."
  LangString PAGE_Finish_RunText ${LANG_FRENCH} "Démarrer l'environnement de bureau ${FORK_DISPLAY_NAME}"
  LangString PAGE_UnDir_TopText ${LANG_FRENCH} "Veuillez fermer ${FORK_DISPLAY_NAME} avant de le désinstaller. Seuls les fichiers installés par ce paquet sont supprimés. Les données utilisateur et les autres fichiers sont conservés."
  LangString DLOG_RunningText ${LANG_FRENCH} "${FORK_DISPLAY_NAME} est en cours de fonctionnement. Veuillez quitter ${FORK_DISPLAY_NAME} depuis le menu ${FORK_DISPLAY_NAME} et lancer de nouveau cet installateur."
  LangString DLOG_RunningText2 ${LANG_FRENCH} "${FORK_DISPLAY_NAME} est en cours de fonctionnement. Veuillez quitter ${FORK_DISPLAY_NAME} depuis le menu ${FORK_DISPLAY_NAME}."
  LangString SECT_desktop ${LANG_FRENCH} "Bureau ${FORK_DISPLAY_NAME} (requis)"
  LangString SECT_startupCU ${LANG_FRENCH} "Lancer au démarrage (utilisateur actuel)"
  LangString SECT_shellCU ${LANG_FRENCH} "Utilisateurs avancés uniquement : remplacer l'Explorateur Windows (utilisateur actuel)"
  LangString DESC_desktop ${LANG_FRENCH} "Installer ${FORK_DISPLAY_NAME} et ses composants requis."
  LangString DESC_startupCU ${LANG_FRENCH} "Démarrer ${FORK_DISPLAY_NAME} lorsque vous vous connectez."
  LangString DESC_shellCU ${LANG_FRENCH} "Lancer ${FORK_DISPLAY_NAME} au lieu de l'Explorateur Windows. Notez que cela désactive également de nombreuses fonctionnalités nouvelles dans Windows."
  
  LangString PAGE_Welcome_Text ${LANG_SLOVENIAN} "Ta namestitveni program vas bo vodil skozi namestitev programa ${FORK_DISPLAY_NAME}.$\r$\n$\r$\nPred namestitvijo se prepričajte, da je morebitna zagnana instanca programa ${FORK_DISPLAY_NAME} ustavljena.$\r$\n$\r$\nKliknite Naprej za nadaljevanje."
  LangString PAGE_Finish_RunText ${LANG_SLOVENIAN} "Zaženi ${FORK_DISPLAY_NAME} namizno okolje"
  LangString PAGE_UnDir_TopText ${LANG_SLOVENIAN} "Pred odstranitvijo zaprite ${FORK_DISPLAY_NAME}. Odstranjene bodo samo datoteke tega paketa. Uporabniški podatki in druge datoteke bodo ohranjeni."
  LangString DLOG_RunningText ${LANG_SLOVENIAN} "Program ${FORK_DISPLAY_NAME} je trenutno zagnan. Zaprite ga v meniju ${FORK_DISPLAY_NAME} in znova zaženite ta namestitveni program."
  LangString DLOG_RunningText2 ${LANG_SLOVENIAN} "Program ${FORK_DISPLAY_NAME} je trenutno zagnan. Zaprite ga v meniju ${FORK_DISPLAY_NAME}."
  LangString SECT_desktop ${LANG_SLOVENIAN} "${FORK_DISPLAY_NAME} namizje (obvezno)"
  LangString SECT_startupCU ${LANG_SLOVENIAN} "Zaženi ob zagonu (trenutni uporabnik)"
  LangString SECT_shellCU ${LANG_SLOVENIAN} "Napredno: Onemogoči Explorer (trenutni uporabnik)"
  LangString DESC_desktop ${LANG_SLOVENIAN} "Namesti ${FORK_DISPLAY_NAME} in potrebne komponente."
  LangString DESC_startupCU ${LANG_SLOVENIAN} "Nastavi, da se ${FORK_DISPLAY_NAME} samodejno zažene ob prijavi."
  LangString DESC_shellCU ${LANG_SLOVENIAN} "Zažene ${FORK_DISPLAY_NAME} namesto Windows Explorerja. Opomba: to onemogoči aplikacije UWP/Windows Store in druge funkcije sistema Windows, ki uporabljajo to tehnologijo."


LangString PAGE_Welcome_Text ${LANG_NORWEGIAN} "Denne installasjonsveiviseren hjelper deg med å installere ${FORK_DISPLAY_NAME}.$\r$\n$\r$\nFør installasjon, sørg for at alle kjørende ${FORK_DISPLAY_NAME}-prosesser er avsluttet.$\r$\n$\r$\nKlikk Neste for å fortsette."
LangString PAGE_Finish_RunText ${LANG_NORWEGIAN} "Start ${FORK_DISPLAY_NAME}-miljø"
LangString PAGE_UnDir_TopText ${LANG_NORWEGIAN} "Lukk ${FORK_DISPLAY_NAME} før avinstallering. Bare filer installert av denne pakken blir fjernet. Brukerdata og andre filer beholdes."
LangString DLOG_RunningText ${LANG_NORWEGIAN} "${FORK_DISPLAY_NAME} kjører for øyeblikket. Lukk ${FORK_DISPLAY_NAME} fra ${FORK_DISPLAY_NAME}-menyen og kjør installasjonsprogrammet igjen."
LangString DLOG_RunningText2 ${LANG_NORWEGIAN} "${FORK_DISPLAY_NAME} kjører for øyeblikket. Lukk ${FORK_DISPLAY_NAME} fra ${FORK_DISPLAY_NAME}-menyen."
LangString SECT_desktop ${LANG_NORWEGIAN} "${FORK_DISPLAY_NAME} (påkrevd)"
LangString SECT_startupCU ${LANG_NORWEGIAN} "Start ved oppstart (gjeldende bruker)"
LangString SECT_shellCU ${LANG_NORWEGIAN} "Avansert: Deaktiver Explorer (gjeldende bruker)"
LangString DESC_desktop ${LANG_NORWEGIAN} "Installerer ${FORK_DISPLAY_NAME} og nødvendige komponenter."
LangString DESC_startupCU ${LANG_NORWEGIAN} "Starter ${FORK_DISPLAY_NAME} automatisk når du logger inn."
LangString DESC_shellCU ${LANG_NORWEGIAN} "Kjører ${FORK_DISPLAY_NAME} i stedet for Windows Utforsker. Merk: dette deaktiverer også UWP/Windows Store-apper og andre funksjoner som bruker denne teknologien."

  ;Assign language strings to sections
  !insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
    !insertmacro MUI_DESCRIPTION_TEXT ${desktop} $(DESC_desktop)
    !insertmacro MUI_DESCRIPTION_TEXT ${startupCU} $(DESC_startupCU)
    !insertmacro MUI_DESCRIPTION_TEXT ${shellCU} $(DESC_shellCU)
  !insertmacro MUI_FUNCTION_DESCRIPTION_END

;--------------------------------
; Uninstaller

Section "Uninstall"

  System::Call 'kernel32::OpenMutex(i 0x100000, i 0, t "${FORK_ID}")p.R1'
  IntPtrCmp $R1 0 notRunning
    System::Call 'kernel32::CloseHandle(p $R1)'
    SetErrorLevel 1618
    IfSilent +2
      MessageBox MB_OK|MB_ICONEXCLAMATION "$(DLOG_RunningText)"
    Quit
  
  notRunning:

  ; Remove registry keys
  !insertmacro CheckPackagePaths
  !insertmacro RestoreValue "Shell" "Software\Microsoft\Windows NT\CurrentVersion\Winlogon" "Shell"
  !insertmacro RestoreValue "Startup" "Software\Microsoft\Windows\CurrentVersion\Run" "${FORK_ID}"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}"
  DeleteRegValue HKCU "SOFTWARE\${FORK_ID}" "Install_Dir"
  DeleteRegValue HKCU "SOFTWARE\${FORK_ID}\Ownership" "ShellOwned"
  DeleteRegValue HKCU "SOFTWARE\${FORK_ID}\Ownership" "ShellPrevious"
  DeleteRegValue HKCU "SOFTWARE\${FORK_ID}\Ownership" "ShellType"
  DeleteRegValue HKCU "SOFTWARE\${FORK_ID}\Ownership" "StartupOwned"
  DeleteRegValue HKCU "SOFTWARE\${FORK_ID}\Ownership" "StartupPrevious"
  DeleteRegValue HKCU "SOFTWARE\${FORK_ID}\Ownership" "StartupType"
  DeleteRegValue HKCU "SOFTWARE\${FORK_ID}\Ownership" "ShortcutDecided"
  DeleteRegKey /ifempty HKCU "SOFTWARE\${FORK_ID}\Ownership"
  DeleteRegKey /ifempty HKCU "SOFTWARE\${FORK_ID}"

  ; Remove only the compiled package file list. Unknown files and user data
  ; remain; directories are removed only when empty.
  !insertmacro DeletePackageFiles
  Call un.RemoveOwnedShortcut
  Delete "$INSTDIR\.fork-shortcut.lnk"
  Delete "$INSTDIR\.planb-owned.ini"
  Delete "$INSTDIR\RemovePlanBWindows.exe"
  RMDir "$INSTDIR"

SectionEnd

;--------------------------------
; Functions

Function LaunchDesktop
  IfFileExists "$WINDIR\explorer.exe" 0 std_exec
    Exec '"$WINDIR\explorer.exe" "$INSTDIR\CairoDesktop.exe"' ; use the shell to launch as current user (otherwise notification area breaks)
    goto end_launch
  std_exec:
    Exec '$INSTDIR\CairoDesktop.exe /restart=true'
  end_launch:
FunctionEnd

Function InitializeSectionDefaults
  ; Both optional registration changes require explicit opt-in, also silently.
  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/STARTUP" $1
  ${IfNot} ${Errors}
  ${AndIf} $1 == ""
    SectionSetFlags ${startupCU} 1
  ${EndIf}
  ClearErrors
  ${GetOptions} $0 "/SHELL" $1
  ${IfNot} ${Errors}
  ${AndIf} $1 == ""
    SectionSetFlags ${shellCU} 1
    SectionSetFlags ${startupCU} 0
  ${EndIf}
FunctionEnd

Function .onInstSuccess
  ; Silent installs never start an interactive shell inside the installer token.
FunctionEnd

Function AbortIfRunning
  DetailPrint "Checking if ${FORK_DISPLAY_NAME} is currently running"
  StrCpy $R0 "0" ; current retry count

  IfSilent 0 +3
    StrCpy $R2 "10" ; 10 retries when running silent
    Goto check
  StrCpy $R2 "2" ; 2 retries when running normally

  check:
    System::Call 'kernel32::OpenMutex(i 0x100000, i 0, t "${FORK_ID}")p.R1'
    IntPtrCmp $R1 0 notRunning running running

  retry:
    MessageBox MB_OK|MB_ICONEXCLAMATION "$(DLOG_RunningText2)" /SD IDOK
    IntOp $R0 $R0 + 1
    Sleep 1000
    Goto check

  running:
    System::Call 'kernel32::CloseHandle(p $R1)'
    IfSilent abort
    IntCmp $R0 $R2 abort retry abort

  abort:
    SetErrorLevel 1618
    IfSilent +2
      MessageBox MB_OK|MB_ICONEXCLAMATION "$(DLOG_RunningText)"
    Quit

  notRunning:
FunctionEnd
