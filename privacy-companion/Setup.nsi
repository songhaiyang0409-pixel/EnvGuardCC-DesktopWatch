Unicode true
!include "MUI2.nsh"
Name "浏览器站点隐私"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\BrowserSitePrivacy"
RequestExecutionLevel user
SetCompress off
ShowInstDetails show
ShowUninstDetails show
VIProductVersion "1.0.0.0"
VIAddVersionKey /LANG=2052 "ProductName" "浏览器站点隐私"
VIAddVersionKey /LANG=2052 "FileDescription" "浏览器站点隐私安装程序"
VIAddVersionKey /LANG=2052 "FileVersion" "1.0.0"
VIAddVersionKey /LANG=2052 "LegalCopyright" "MIT License"

!define MUI_ABORTWARNING
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"
!define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\BrowserSitePrivacy"
Section
    SetShellVarContext current
    SetOutPath "$INSTDIR"
    ClearErrors
    File /oname=BrowserSitePrivacy.exe "${APP}"
    IfErrors install_failed
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    CreateShortcut "$SMPROGRAMS\浏览器站点隐私.lnk" "$INSTDIR\BrowserSitePrivacy.exe"
    WriteRegStr HKCU "${UNKEY}" "DisplayName" "浏览器站点隐私"
    WriteRegStr HKCU "${UNKEY}" "DisplayVersion" "1.0.0"
    WriteRegStr HKCU "${UNKEY}" "DisplayIcon" "$INSTDIR\BrowserSitePrivacy.exe"
    WriteRegStr HKCU "${UNKEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegDWORD HKCU "${UNKEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNKEY}" "NoRepair" 1
    Goto done
    install_failed:
        Abort "无法写入程序文件。请关闭正在运行的「浏览器站点隐私」后重试。"
    done:
SectionEnd
Section "Uninstall"
    SetShellVarContext current
    Delete "$INSTDIR\BrowserSitePrivacy.exe"
    IfErrors 0 +2
        Abort "请先关闭「浏览器站点隐私」，再重试卸载。"
    Delete "$SMPROGRAMS\浏览器站点隐私.lnk"
    DeleteRegKey HKCU "${UNKEY}"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
SectionEnd
