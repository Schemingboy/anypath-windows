Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"

!define APP_NAME "AnyPath"
!ifndef APP_VERSION
!error "Run installer/package.ps1"
!endif
!define APP_PUBLISHER "Schemingboy"
!define APP_EXE "AnyPath.exe"
!ifndef APP_DIR
!error "Missing APP_DIR"
!endif
!define APP_ICON "..\Assets\anypath.ico"
!define RUNTIME_INSTALLER "payload\windowsdesktop-runtime-8.0.28-win-x64.exe"

Name "${APP_NAME}"
OutFile "${OUTPUT_FILE}"
InstallDir "$PROGRAMFILES64\AnyPath"
InstallDirRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath" "InstallLocation"
RequestExecutionLevel admin
BrandingText "AnyPath for Windows · ${APP_PUBLISHER}"
VIProductVersion "${APP_VERSION}.0"
VIAddVersionKey "ProductName" "${APP_NAME}"
VIAddVersionKey "LegalCopyright" "Copyright (c) 2026 Schemingboy. Based on AnyPath by m1kasaz."
VIAddVersionKey "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey "FileDescription" "AnyPath Windows installer"
VIAddVersionKey "FileVersion" "${APP_VERSION}"
VIAddVersionKey "ProductVersion" "${APP_VERSION}"
Icon "${APP_ICON}"
UninstallIcon "${APP_ICON}"

!define MUI_ABORTWARNING
!define MUI_ICON "${APP_ICON}"
!define MUI_UNICON "${APP_ICON}"
; Finish page deliberately does not auto-run: the installer is elevated, and the
; app should start with the normal user's token and %APPDATA%/%LOCALAPPDATA%.

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

Section "AnyPath" SEC01
  SetShellVarContext all
  SetRegView 64
  SetOutPath "$INSTDIR"
  File "${APP_DIR}\AnyPath.exe"
  File "${APP_DIR}\AnyPath.dll"
  File "${APP_DIR}\AnyPath.deps.json"
  File "${APP_DIR}\AnyPath.runtimeconfig.json"
  File "${APP_DIR}\LICENSE"
  File "${APP_DIR}\THIRD_PARTY_NOTICES.md"

  ; .NET 8 Desktop Runtime is required for the reliable UI Automation client.
  ; The runtime installer is idempotent; running it when already installed is quick.
  InitPluginsDir
  File /oname=$PLUGINSDIR\windowsdesktop-runtime.exe "${RUNTIME_INSTALLER}"
  DetailPrint "检查 .NET 8 Desktop Runtime..."
  ExecWait '"$PLUGINSDIR\windowsdesktop-runtime.exe" /install /quiet /norestart' $0
  ${If} $0 != 0
  ${AndIf} $0 != 1638
  ${AndIf} $0 != 3010
    MessageBox MB_ICONEXCLAMATION|MB_OK "运行时安装返回代码 $0。AnyPath 可能需要手动安装 .NET 8 Desktop Runtime。"
  ${EndIf}

  CreateDirectory "$SMPROGRAMS\AnyPath"
  CreateShortCut "$SMPROGRAMS\AnyPath\AnyPath.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0
  CreateShortCut "$DESKTOP\AnyPath.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0

  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath" "DisplayName" "AnyPath"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath" "DisplayIcon" '"$INSTDIR\${APP_EXE}"'
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath" "NoModify" 1
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath" "NoRepair" 1
SectionEnd

Section "Uninstall"
  SetShellVarContext all
  SetRegView 64
  Delete "$DESKTOP\AnyPath.lnk"
  Delete "$SMPROGRAMS\AnyPath\AnyPath.lnk"
  RMDir "$SMPROGRAMS\AnyPath"
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "AnyPath"
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath"
  Delete "$INSTDIR\AnyPath.exe"
  Delete "$INSTDIR\AnyPath.dll"
  Delete "$INSTDIR\AnyPath.deps.json"
  Delete "$INSTDIR\AnyPath.runtimeconfig.json"
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\THIRD_PARTY_NOTICES.md"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
