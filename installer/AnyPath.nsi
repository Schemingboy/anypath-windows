Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "FileFunc.nsh"

!define APP_NAME "AnyPath"
!ifndef APP_VERSION
!error "Run installer/package.ps1"
!endif
!define APP_PUBLISHER "Schemingboy"
!define APP_EXE "AnyPath.exe"
!define APP_URL "https://github.com/Schemingboy/anypath-windows"
!ifndef APP_DIR
!error "Missing APP_DIR"
!endif
!define APP_ICON "..\Assets\anypath.ico"
; Overridable only for compile checks; release builds use the verified payload.
!ifndef RUNTIME_INSTALLER
  !define RUNTIME_INSTALLER "payload\windowsdesktop-runtime-8.0.28-win-x64.exe"
!endif
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\AnyPath"

; Exit codes for unattended callers (winget, Intune, scripts). NSIS itself uses
; 0 = success, 1 = cancelled by user, 2 = aborted by script. The values below are
; declared in the winget manifest (ExpectedReturnCodes), so keep them stable.
!define EXIT_APP_RUNNING 10       ; AnyPath.exe/AnyPath.dll is locked by a running instance
!define EXIT_RUNTIME_FAILED 11    ; bundled .NET 8 Desktop Runtime could not be installed
!define EXIT_UNSUPPORTED_OS 12    ; not 64-bit Windows
!define EXIT_INSTALL_IN_PROGRESS 1618  ; passed through from the runtime installer
!define EXIT_REBOOT_REQUIRED 3010      ; runtime installed, reboot needed to finish

Name "${APP_NAME}"
OutFile "${OUTPUT_FILE}"
InstallDir "$PROGRAMFILES64\AnyPath"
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

; A running AnyPath keeps AnyPath.exe/AnyPath.dll open. NSIS would then skip the
; locked files without telling anyone in silent mode (its built-in file error box
; defaults to "Ignore" under /S), leaving an old binary behind a new ARP version.
; Detect the lock up front instead. The app is never killed here: the collection
; shelf lives in memory, so a forced kill would silently drop the user's work.
!macro DEFINE_ENSURE_APP_CLOSED UN
Function ${UN}EnsureAppClosed
  retry:
  StrCpy $R1 ""
  ${If} ${FileExists} "$INSTDIR\${APP_EXE}"
    ClearErrors
    FileOpen $R0 "$INSTDIR\${APP_EXE}" a
    ${If} ${Errors}
      StrCpy $R1 "locked"
    ${Else}
      FileClose $R0
    ${EndIf}
  ${EndIf}
  ${If} ${FileExists} "$INSTDIR\AnyPath.dll"
    ClearErrors
    FileOpen $R0 "$INSTDIR\AnyPath.dll" a
    ${If} ${Errors}
      StrCpy $R1 "locked"
    ${Else}
      FileClose $R0
    ${EndIf}
  ${EndIf}
  ${If} $R1 == "locked"
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "AnyPath 正在运行。请先保存收集栏，在托盘图标菜单中退出 AnyPath，再点「重试」。" /SD IDCANCEL IDRETRY retry
    SetErrorLevel ${EXIT_APP_RUNNING}
    Abort "AnyPath 正在运行，已停止，未改动任何文件。"
  ${EndIf}
FunctionEnd
!macroend
!insertmacro DEFINE_ENSURE_APP_CLOSED ""
!insertmacro DEFINE_ENSURE_APP_CLOSED "un."

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP|MB_OK "AnyPath 需要 64 位 Windows 10/11。" /SD IDOK
    SetErrorLevel ${EXIT_UNSUPPORTED_OS}
    Abort
  ${EndIf}
  ; Upgrades must land in the existing directory. InstallDirRegKey would read the
  ; 32-bit registry view (this is a 32-bit NSIS stub) and miss the 64-bit key that
  ; the section writes, so read it explicitly. An explicit /D= still wins because
  ; it no longer equals the default.
  ${If} $INSTDIR == "$PROGRAMFILES64\AnyPath"
    SetRegView 64
    ReadRegStr $R0 HKLM "${UNINST_KEY}" "InstallLocation"
    SetRegView lastused
    ${If} $R0 != ""
      StrCpy $INSTDIR $R0
    ${EndIf}
  ${EndIf}
FunctionEnd

Section "AnyPath" SEC01
  SetShellVarContext all
  SetRegView 64
  Call EnsureAppClosed

  ; .NET 8 Desktop Runtime is required for the reliable UI Automation client.
  ; Install it before touching program files, so a failed silent install leaves
  ; the machine unchanged. Skip it when any 8.x Desktop Runtime is present: the
  ; app rolls forward to the newest 8.x patch, and winget may already have
  ; installed one as a declared dependency.
  StrCpy $R2 ""
  ClearErrors
  FindFirst $R0 $R1 "$PROGRAMFILES64\dotnet\shared\Microsoft.WindowsDesktop.App\8.*"
  ${IfNot} ${Errors}
    StrCpy $R2 $R1
  ${EndIf}
  FindClose $R0
  ${If} $R2 != ""
    DetailPrint "已检测到 .NET Desktop Runtime $R2，跳过运行时安装。"
  ${Else}
    InitPluginsDir
    File /oname=$PLUGINSDIR\windowsdesktop-runtime.exe "${RUNTIME_INSTALLER}"
    DetailPrint "安装 .NET 8 Desktop Runtime..."
    ExecWait '"$PLUGINSDIR\windowsdesktop-runtime.exe" /install /quiet /norestart' $0
    DetailPrint "运行时安装返回代码 $0"
    ${If} $0 == ${EXIT_REBOOT_REQUIRED}
      SetRebootFlag true
    ${ElseIf} $0 == ${EXIT_INSTALL_IN_PROGRESS}
      MessageBox MB_ICONEXCLAMATION|MB_OK "另一个安装程序正在运行。请等它结束后重新运行 AnyPath 安装程序。" /SD IDOK
      SetErrorLevel ${EXIT_INSTALL_IN_PROGRESS}
      Abort "另一个安装程序正在运行，已停止，未改动 AnyPath 文件。"
    ${ElseIf} $0 != 0
    ${AndIf} $0 != 1638
      ; Interactive users may still want the files (they can install the runtime
      ; by hand); unattended installs fail cleanly with a mapped exit code.
      MessageBox MB_ICONEXCLAMATION|MB_YESNO "运行时安装返回代码 $0。不装 .NET 8 Desktop Runtime 时 AnyPath 无法启动。$\n$\n仍要继续安装 AnyPath 吗？之后可从微软官网手动安装运行时。" /SD IDNO IDYES runtime_done
      SetErrorLevel ${EXIT_RUNTIME_FAILED}
      Abort ".NET 8 Desktop Runtime 安装失败（代码 $0），已停止，未改动 AnyPath 文件。"
    ${EndIf}
  ${EndIf}
  runtime_done:

  SetOutPath "$INSTDIR"
  File "${APP_DIR}\AnyPath.exe"
  File "${APP_DIR}\AnyPath.dll"
  File "${APP_DIR}\AnyPath.deps.json"
  File "${APP_DIR}\AnyPath.runtimeconfig.json"
  File "${APP_DIR}\LICENSE"
  File "${APP_DIR}\THIRD_PARTY_NOTICES.md"

  CreateDirectory "$SMPROGRAMS\AnyPath"
  CreateShortCut "$SMPROGRAMS\AnyPath\AnyPath.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0
  CreateShortCut "$DESKTOP\AnyPath.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0

  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKLM "${UNINST_KEY}" "DisplayName" "AnyPath"
  WriteRegStr HKLM "${UNINST_KEY}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKLM "${UNINST_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKLM "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINST_KEY}" "DisplayIcon" '"$INSTDIR\${APP_EXE}"'
  WriteRegStr HKLM "${UNINST_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKLM "${UNINST_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegStr HKLM "${UNINST_KEY}" "URLInfoAbout" "${APP_URL}"
  WriteRegStr HKLM "${UNINST_KEY}" "HelpLink" "${APP_URL}/issues"
  ${GetSize} "$INSTDIR" "/S=0K" $R0 $R1 $R2
  WriteRegDWORD HKLM "${UNINST_KEY}" "EstimatedSize" "$R0"
  WriteRegDWORD HKLM "${UNINST_KEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINST_KEY}" "NoRepair" 1

  ${If} ${RebootFlag}
    SetErrorLevel ${EXIT_REBOOT_REQUIRED}
  ${EndIf}
SectionEnd

; The uninstaller removes exactly the files the installer wrote and keeps the
; user's settings, history and captures in %APPDATA% / %LOCALAPPDATA%.
; Note for callers: NSIS uninstallers relaunch a copy of themselves from %TEMP%,
; so the process started via UninstallString returns 0 once that copy has
; started; use `Uninstall.exe /S _?=<dir>` when a script needs the real result.
Section "Uninstall"
  SetShellVarContext all
  SetRegView 64
  Call un.EnsureAppClosed
  Delete "$DESKTOP\AnyPath.lnk"
  Delete "$SMPROGRAMS\AnyPath\AnyPath.lnk"
  RMDir "$SMPROGRAMS\AnyPath"
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "AnyPath"
  DeleteRegKey HKLM "${UNINST_KEY}"
  Delete "$INSTDIR\AnyPath.exe"
  Delete "$INSTDIR\AnyPath.dll"
  Delete "$INSTDIR\AnyPath.deps.json"
  Delete "$INSTDIR\AnyPath.runtimeconfig.json"
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\THIRD_PARTY_NOTICES.md"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
