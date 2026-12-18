;--------------------------------
; CairoShell.nsi

!ifndef ARCBITS | ARCNAME | NETTARGET | OUTNAME
!error Defines not set, compile CairoShell_<32|64>.nsi instead!"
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
VIAddVersionKey "LegalCopyright" "Copyright (c) 2022 Cairo Development Team"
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
  !define MUI_HEADERIMAGE
  !define MUI_HEADERIMAGE_RIGHT
  !define MUI_HEADERIMAGE_BITMAP header_img.bmp
  !define MUI_UNWELCOMEFINISHPAGE_BITMAP left_img.bmp
  !define MUI_UNICON inst_icon.ico
  ;!define MUI_COMPONENTSPAGE_SMALLDESC
  !define MUI_WELCOMEFINISHPAGE_BITMAP left_img.bmp
  !define MUI_WELCOMEPAGE_TITLE_3LINES
  !define MUI_FINISHPAGE_TITLE_3LINES
  !define MUI_FINISHPAGE_RUN
  !define MUI_FINISHPAGE_RUN_TEXT "$(PAGE_Finish_RunText)"
  !define MUI_FINISHPAGE_RUN_FUNCTION "LaunchCairo"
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
    
Section "$(SECT_cairo)" cairo

  SectionIn RO

  Call AbortIfRunning
  !insertmacro CheckPackageCollisions
  SetOutPath $INSTDIR
  
  ; Put file there
  DetailPrint "Installing Cairo files"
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
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "DisplayIcon" '"$INSTDIR\RemoveCairo.exe"'
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "DisplayVersion" "${BUILD_VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "UninstallString" '"$INSTDIR\RemoveCairo.exe"'
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "Publisher" "Cairo Development Team"
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "NoModify" 1
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${FORK_ID}" "NoRepair" 1
  WriteUninstaller "$INSTDIR\RemoveCairo.exe"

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

  LangString PAGE_Welcome_Text ${LANG_ENGLISH} "This installer will guide you through the installation of Cairo.\r\n\r\nBefore installing, please ensure that any running instance of Cairo is ended.\r\n\r\nClick Next to continue."
  LangString PAGE_Finish_RunText ${LANG_ENGLISH} "Start Cairo Desktop Environment"
  LangString PAGE_UnDir_TopText ${LANG_ENGLISH} "Please close Cairo before uninstalling. Only files installed by this package are removed. User data and unrelated files are retained."
  LangString DLOG_RunningText ${LANG_ENGLISH} "Cairo is currently running. Please exit Cairo from the Cairo menu and run this installer again."
  LangString DLOG_RunningText2 ${LANG_ENGLISH} "Cairo is currently running. Please exit Cairo from the Cairo menu."
  LangString SECT_cairo ${LANG_ENGLISH} "Cairo Desktop (required)"
  LangString SECT_startupCU ${LANG_ENGLISH} "Run at startup (current user)"
  LangString SECT_shellCU ${LANG_ENGLISH} "Advanced: Disable Explorer (current user)"
  LangString DESC_cairo ${LANG_ENGLISH} "Installs Cairo and its required components."
  LangString DESC_startupCU ${LANG_ENGLISH} "Makes Cairo start up when you log in."
  LangString DESC_shellCU ${LANG_ENGLISH} "Run Cairo instead of Windows Explorer. Note: this also disables UWP/Windows Store apps and other features in Windows using that technology."

  LangString PAGE_Welcome_Text ${LANG_FRENCH} "Cet installateur va vous guider au long de l'installation de Cairo.\r\n\r\nAvant d'installer, veuillez vous assurer que vous avez quitté toute instance de Cairo encore en cours de fonctionnement.\r\n\r\nCliquez sur Suivant pour continuer."
  LangString PAGE_Finish_RunText ${LANG_FRENCH} "Démarrer l'environnement de bureau Cairo"
  LangString PAGE_UnDir_TopText ${LANG_FRENCH} "Veuillez fermer Cairo avant de le désinstaller. Seuls les fichiers installés par ce paquet sont supprimés. Les données utilisateur et les autres fichiers sont conservés."
  LangString DLOG_RunningText ${LANG_FRENCH} "Cairo est en cours de fonctionnement. Veuillez quitter Cairo depuis le menu Cairo et lancer de nouveau cet installateur."
  LangString DLOG_RunningText2 ${LANG_FRENCH} "Cairo est en cours de fonctionnement. Veuillez quitter Cairo depuis le menu Cairo."
  LangString SECT_cairo ${LANG_FRENCH} "Bureau Cairo (requis)"
  LangString SECT_startupCU ${LANG_FRENCH} "Lancer au démarrage (utilisateur actuel)"
  LangString SECT_shellCU ${LANG_FRENCH} "Utilisateurs avancés uniquement : remplacer l'Explorateur Windows (utilisateur actuel)"
  LangString DESC_cairo ${LANG_FRENCH} "Installer Cairo et ses composants requis."
  LangString DESC_startupCU ${LANG_FRENCH} "Démarrer Cairo lorsque vous vous connectez."
  LangString DESC_shellCU ${LANG_FRENCH} "Lancer Cairo au lieu de l'Explorateur Windows. Notez que cela désactive également de nombreuses fonctionnalités nouvelles dans Windows."
  
  LangString PAGE_Welcome_Text ${LANG_SLOVENIAN} "Ta namestitveni program vas bo vodil skozi namestitev programa Cairo.\r\n\r\nPred namestitvijo se prepričajte, da je morebitna zagnana instanca programa Cairo ustavljena.\r\n\r\nKliknite Naprej za nadaljevanje."
  LangString PAGE_Finish_RunText ${LANG_SLOVENIAN} "Zaženi Cairo namizno okolje"
  LangString PAGE_UnDir_TopText ${LANG_SLOVENIAN} "Pred odstranitvijo zaprite Cairo. Odstranjene bodo samo datoteke tega paketa. Uporabniški podatki in druge datoteke bodo ohranjeni."
  LangString DLOG_RunningText ${LANG_SLOVENIAN} "Program Cairo je trenutno zagnan. Zaprite ga v meniju Cairo in znova zaženite ta namestitveni program."
  LangString DLOG_RunningText2 ${LANG_SLOVENIAN} "Program Cairo je trenutno zagnan. Zaprite ga v meniju Cairo."
  LangString SECT_cairo ${LANG_SLOVENIAN} "Cairo namizje (obvezno)"
  LangString SECT_startupCU ${LANG_SLOVENIAN} "Zaženi ob zagonu (trenutni uporabnik)"
  LangString SECT_shellCU ${LANG_SLOVENIAN} "Napredno: Onemogoči Explorer (trenutni uporabnik)"
  LangString DESC_cairo ${LANG_SLOVENIAN} "Namesti Cairo in potrebne komponente."
  LangString DESC_startupCU ${LANG_SLOVENIAN} "Nastavi, da se Cairo samodejno zažene ob prijavi."
  LangString DESC_shellCU ${LANG_SLOVENIAN} "Zažene Cairo namesto Windows Explorerja. Opomba: to onemogoči aplikacije UWP/Windows Store in druge funkcije sistema Windows, ki uporabljajo to tehnologijo."


LangString PAGE_Welcome_Text ${LANG_NORWEGIAN} "Denne installasjonsveiviseren hjelper deg med å installere Cairo.\r\n\r\nFør installasjon, sørg for at alle kjørende Cairo-prosesser er avsluttet.\r\n\r\nKlikk Neste for å fortsette."
LangString PAGE_Finish_RunText ${LANG_NORWEGIAN} "Start Cairo Desktop-miljø"
LangString PAGE_UnDir_TopText ${LANG_NORWEGIAN} "Lukk Cairo før avinstallering. Bare filer installert av denne pakken blir fjernet. Brukerdata og andre filer beholdes."
LangString DLOG_RunningText ${LANG_NORWEGIAN} "Cairo kjører for øyeblikket. Lukk Cairo fra Cairo-menyen og kjør installasjonsprogrammet igjen."
LangString DLOG_RunningText2 ${LANG_NORWEGIAN} "Cairo kjører for øyeblikket. Lukk Cairo fra Cairo-menyen."
LangString SECT_cairo ${LANG_NORWEGIAN} "Cairo Desktop (påkrevd)"
LangString SECT_startupCU ${LANG_NORWEGIAN} "Start ved oppstart (gjeldende bruker)"
LangString SECT_shellCU ${LANG_NORWEGIAN} "Avansert: Deaktiver Explorer (gjeldende bruker)"
LangString DESC_cairo ${LANG_NORWEGIAN} "Installerer Cairo og nødvendige komponenter."
LangString DESC_startupCU ${LANG_NORWEGIAN} "Starter Cairo automatisk når du logger inn."
LangString DESC_shellCU ${LANG_NORWEGIAN} "Kjører Cairo i stedet for Windows Utforsker. Merk: dette deaktiverer også UWP/Windows Store-apper og andre funksjoner som bruker denne teknologien."

  ;Assign language strings to sections
  !insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
    !insertmacro MUI_DESCRIPTION_TEXT ${cairo} $(DESC_cairo)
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
  Delete "$INSTDIR\.cairo-owned.ini"
  Delete "$INSTDIR\RemoveCairo.exe"
  RMDir "$INSTDIR"

SectionEnd

;--------------------------------
; Functions

Function LaunchCairo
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
  DetailPrint "Checking if Cairo is currently running"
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
