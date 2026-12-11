Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"

!define APP_NAME "AnyPath"
!define APP_VERSION "1.1.0"
!define APP_PUBLISHER "Schemingboy"
!define APP_EXE "AnyPath.exe"
!define APP_DIR "..\dist\AnyPath-Framework"
!define APP_ICON "..\Assets\anypath.ico"
!define RUNTIME_INSTALLER "payload\windowsdesktop-runtime-8.0.28-win-x64.exe"

Name "${APP_NAME}"
OutFile "AnyPath-Setup-${APP_VERSION}.exe"
InstallDir "$PROGRAMFILES64\AnyPath"
InstallDirRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath" "InstallLocation"
RequestExecutionLevel admin
BrandingText "AnyPath for Windows · ${APP_PUBLISHER}"
VIProductVersion "1.1.0.0"
VIAddVersionKey "ProductName" "${APP_NAME}"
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
  File /r "${APP_DIR}\*.*"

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
  RMDir /r "$INSTDIR"

  MessageBox MB_YESNO|MB_ICONQUESTION "是否同时删除 AnyPath 的配置、历史与捕获文件？选择“否”可保留个人数据。" IDNO skip_userdata
  RMDir /r "$APPDATA\AnyPath"
  RMDir /r "$LOCALAPPDATA\AnyPath"
  skip_userdata:
SectionEnd
