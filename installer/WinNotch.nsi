; Per-user installer: no administrator rights needed. Build with: makensis -DVERSION=1.0.0 installer/WinNotch.nsi
Unicode true
SetCompressor /SOLID lzma
!include MUI2.nsh
!ifndef VERSION
  !define VERSION "1.0.0"
!endif
; -DSMALL packs dist/app-small, which needs the .NET 10 Desktop Runtime on the PC.
!ifdef SMALL
  !define APP "app-small"
  !define SUFFIX "-small"
!else
  !define APP "app"
  !define SUFFIX ""
!endif
!define UNINST "Software\Microsoft\Windows\CurrentVersion\Uninstall\WinNotch"
!define RUN "Software\Microsoft\Windows\CurrentVersion\Run"

Name "WinNotch"
OutFile "..\dist\WinNotch-Setup-${VERSION}${SUFFIX}.exe"
RequestExecutionLevel user
; Fixed folder on purpose: the uninstaller removes it whole, so it must never be a folder someone else uses.
InstallDir "$LOCALAPPDATA\Programs\WinNotch"
BrandingText "WinNotch ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey ProductName "WinNotch"
VIAddVersionKey FileDescription "WinNotch installer"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey LegalCopyright ""

!define MUI_ICON "..\src\WinNotch\Assets\WinNotch.ico"
!define MUI_UNICON "..\src\WinNotch\Assets\WinNotch.ico"
!define MUI_WELCOMEPAGE_TEXT "This installs WinNotch for your account only. No administrator rights are needed.$\r$\n$\r$\nClick Install to continue."
!define MUI_FINISHPAGE_RUN "$INSTDIR\WinNotch.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Open WinNotch"
!define MUI_FINISHPAGE_SHOWREADME
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Start WinNotch with Windows"
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION StartWithWindows
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!macro CloseApp
  nsExec::Exec 'taskkill /IM WinNotch.exe'
  Sleep 1200
  nsExec::Exec 'taskkill /F /IM WinNotch.exe'
  Sleep 300
!macroend

Function StartWithWindows
  WriteRegStr HKCU "${RUN}" "WinNotch" '"$INSTDIR\WinNotch.exe"'
FunctionEnd

Section
  !insertmacro CloseApp
  RMDir /r "$INSTDIR"
  SetOutPath "$INSTDIR"
  File /r "..\dist\${APP}\*.*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\WinNotch.lnk" "$INSTDIR\WinNotch.exe"
  WriteRegStr HKCU "${UNINST}" "DisplayName" "WinNotch"
  WriteRegStr HKCU "${UNINST}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINST}" "DisplayIcon" "$INSTDIR\WinNotch.exe"
  WriteRegStr HKCU "${UNINST}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINST}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINST}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINST}" "NoRepair" 1
SectionEnd

Section Uninstall
  !insertmacro CloseApp
  RMDir /r "$INSTDIR"
  Delete "$SMPROGRAMS\WinNotch.lnk"
  Delete "$LOCALAPPDATA\WinNotch\settings.json"
  Delete "$LOCALAPPDATA\WinNotch\shelf.json"
  Delete "$LOCALAPPDATA\WinNotch\log.txt"
  RMDir "$LOCALAPPDATA\WinNotch"
  DeleteRegValue HKCU "${RUN}" "WinNotch"
  DeleteRegKey HKCU "${UNINST}"
SectionEnd
