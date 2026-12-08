Unicode true
RequestExecutionLevel user
SetCompressor /SOLID lzma
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "${__FILEDIR__}\..\src-tauri\installer\hooks.nsh"
!include "${REMOVAL_LIST}"
!define TITLE "EnvGuardCC 桌面守护版"
!define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\EnvGuardCC-DesktopWatch"
Name "${TITLE}"
OutFile "${SETUP_FILE}"
InstallDir "$LOCALAPPDATA\Programs\EnvGuardCC-DesktopWatch"
InstallDirRegKey HKCU "${UNKEY}" "InstallLocation"
ShowInstDetails show
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"
VIProductVersion "0.3.4.4"
VIAddVersionKey /LANG=2052 "ProductName" "${TITLE}"
VIAddVersionKey /LANG=2052 "FileDescription" "EnvGuardCC 0.3.4 桌面守护集成版（社区构建）"
VIAddVersionKey /LANG=2052 "FileVersion" "0.3.4-watch.4"
VIAddVersionKey /LANG=2052 "LegalCopyright" "EnvGuardCC contributors · MIT"
Var staging
Var backup
Var marker
Section
  SetShellVarContext current
  SetRegView 64
  StrCpy $staging "$INSTDIR\app.installing"
  StrCpy $backup "$INSTDIR\app.previous"
  StrCpy $marker "$INSTDIR\EnvGuardCC-DesktopWatch.owner"
  IfFileExists "$marker" existing
  IfFileExists "$INSTDIR\*.*" unsuitable prepare
  existing:
    ; Recover a previous installation if interrupted between the two directory renames.
    IfFileExists "$INSTDIR\app\EnvGuardCC.exe" dirReady
    IfFileExists "$backup\EnvGuardCC.exe" 0 dirReady
    Rename "$backup" "$INSTDIR\app"
    dirReady:
    !insertmacro ENVGUARD_REQUIRE_EXIT
    IfFileExists "$INSTDIR\app\backend\desktop\on-demand.mjs" 0 prepare
    ExecWait '"$INSTDIR\app\backend\desktop\network-watch\EnvGuardNetworkMonitor.exe" --prepare-upgrade' $0
    StrCmp $0 0 prepare failed
  prepare:
    IfFileExists "$staging\*.*" unsuitable
    IfFileExists "$backup\*.*" unsuitable
    SetOutPath "$staging"
    ClearErrors
    File /r "${PAYLOAD}\*"
    IfErrors failed
    SetOutPath "$INSTDIR"
    IfFileExists "$INSTDIR\app\EnvGuardCC.exe" 0 activate
    ; A running worker holds the old executable. The user can stop it in the settings panel.
    ClearErrors
    Rename "$INSTDIR\app" "$backup"
    IfErrors failed
  activate:
    ClearErrors
    Rename "$staging" "$INSTDIR\app"
    IfErrors rollback
    FileOpen $0 "$marker" w
    FileWrite $0 "EnvGuardCC-DesktopWatch"
    FileClose $0
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    CreateShortcut "$SMPROGRAMS\EnvGuardCC 桌面守护版.lnk" "$INSTDIR\app\backend\desktop\network-watch\EnvGuardNetworkMonitor.exe" "--open-session" "$INSTDIR\app\EnvGuardCC.exe"
    CreateShortcut "$SMPROGRAMS\安全打开 Claude.lnk" "$INSTDIR\app\backend\desktop\network-watch\EnvGuardNetworkMonitor.exe" "--safe-open" "$INSTDIR\app\EnvGuardCC.exe"
    WriteRegStr HKCU "${UNKEY}" "DisplayName" "${TITLE}"
    WriteRegStr HKCU "${UNKEY}" "DisplayVersion" "0.3.4-watch.4"
    WriteRegStr HKCU "${UNKEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNKEY}" "DisplayIcon" "$INSTDIR\app\EnvGuardCC.exe"
    WriteRegStr HKCU "${UNKEY}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
    IfFileExists "$backup\EnvGuardCC.exe" 0 done
    !insertmacro RemovePayload "$backup"
    ; Preserve unknown files from earlier/local builds outside the next upgrade's reserved path.
    IfFileExists "$backup\*.*" 0 done
    GetTempFileName $1 "$INSTDIR"
    Delete "$1"
    Rename "$backup" "$1.previous"
    Goto done
  rollback:
    IfFileExists "$backup\EnvGuardCC.exe" 0 failed
    Rename "$backup" "$INSTDIR\app"
  failed:
    IfFileExists "$INSTDIR\app\backend\desktop\on-demand.mjs" 0 +2
    Exec '"$INSTDIR\app\backend\desktop\network-watch\EnvGuardNetworkMonitor.exe" --resume-idle'
    SetOutPath "$INSTDIR"
    !insertmacro RemovePayload "$staging"
    MessageBox MB_OK|MB_ICONEXCLAMATION "安装未完成。请先停止守护、从托盘退出 EnvGuardCC，检查磁盘空间后重试。" /SD IDOK
    SetErrorLevel 2
    Abort
  unsuitable:
    MessageBox MB_OK|MB_ICONEXCLAMATION "请选择新的空目录，或先检查当前目录中的旧安装文件。" /SD IDOK
    SetErrorLevel 3
    Abort
  done:
    Exec '"$INSTDIR\app\backend\desktop\network-watch\EnvGuardNetworkMonitor.exe" --resume-idle'
SectionEnd
Section "Uninstall"
  SetShellVarContext current
  SetRegView 64
  IfFileExists "$INSTDIR\EnvGuardCC-DesktopWatch.owner" 0 skip
  ; Only files in this build's payload are removed. User baselines and logs live outside this tree.
  IfFileExists "$INSTDIR\app\EnvGuardCC.exe" 0 clean
  ClearErrors
  FileOpen $0 "$INSTDIR\app\EnvGuardCC.exe" a
  IfErrors appRunning
  FileClose $0
  ExecWait '"$INSTDIR\app\backend\desktop\network-watch\EnvGuardNetworkMonitor.exe" --prepare-uninstall' $0
  StrCmp $0 0 clean appRunning
  clean:
    !insertmacro RemovePayload "$INSTDIR\app"
    IfFileExists "$INSTDIR\app\EnvGuardCC.exe" appRunning
    Delete "$SMPROGRAMS\EnvGuardCC 桌面守护版.lnk"
    Delete "$SMPROGRAMS\安全打开 Claude.lnk"
    ReadRegStr $0 HKCU "${UNKEY}" "InstallLocation"
    StrCmp $0 "$INSTDIR" 0 +2
    DeleteRegKey HKCU "${UNKEY}"
    Delete "$INSTDIR\EnvGuardCC-DesktopWatch.owner"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
    Goto skip
  appRunning:
    MessageBox MB_OK|MB_ICONEXCLAMATION "请先从托盘退出此安装的 EnvGuardCC，然后重试。" /SD IDOK
    SetErrorLevel 2
    Abort
  skip:
SectionEnd
