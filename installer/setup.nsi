Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!define APP "Codex Quota Monitor"
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\CodexQuotaMonitor"
!define RUNKEY "Software\Microsoft\Windows\CurrentVersion\Run"
Name "${APP} ${APPVERSION}"
OutFile "..\release\CodexQuotaMonitor-${APPVERSION}-Setup.exe"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\CodexQuotaMonitor"
SetCompressor /SOLID lzma
VIProductVersion "${APPVERSION}.0"
VIAddVersionKey "ProductName" "${APP}"
VIAddVersionKey "ProductVersion" "${APPVERSION}"
VIAddVersionKey "FileVersion" "${APPVERSION}"
VIAddVersionKey "FileDescription" "${APP} Setup"
VIAddVersionKey "LegalCopyright" "sorry-every"
!define MUI_FINISHPAGE_RUN "$INSTDIR\CodexQuotaMonitor.exe"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "English"

!macro CheckClosed
    System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\CodexQuotaMonitor.SingleInstance") p.r0'
    ${If} $0 != 0
        System::Call 'kernel32::CloseHandle(p r0)'
        MessageBox MB_OK|MB_ICONEXCLAMATION "请先从托盘菜单退出 Codex Quota Monitor，再运行安装或卸载程序。" /SD IDOK
        Abort
    ${EndIf}
!macroend

Section "Install"
    !insertmacro CheckClosed
    SetShellVarContext current
    SetRegView 64
    SetOutPath "$INSTDIR"
    File "..\CodexQuotaMonitor.exe"
    File "..\FeishuBridge.exe"
    File "..\codex-feishu-hook.ps1"
    ${If} ${FileExists} "$APPDATA\CodexQuotaMonitor\codex-feishu-hook.ps1"
        SetOutPath "$APPDATA\CodexQuotaMonitor"
        File "..\codex-feishu-hook.ps1"
        SetOutPath "$INSTDIR"
    ${EndIf}
    File "..\README.md"
    File "..\LICENSE"
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    CreateShortcut "$SMPROGRAMS\Codex Quota Monitor.lnk" "$INSTDIR\CodexQuotaMonitor.exe"
    CreateShortcut "$DESKTOP\Codex Quota Monitor.lnk" "$INSTDIR\CodexQuotaMonitor.exe"
    WriteRegStr HKCU "${KEY}" "DisplayName" "Codex 账号额度状态栏监控工具"
    WriteRegStr HKCU "${KEY}" "DisplayVersion" "${APPVERSION}"
    WriteRegStr HKCU "${KEY}" "Publisher" "sorry-every"
    WriteRegStr HKCU "${KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${KEY}" "DisplayIcon" "$INSTDIR\CodexQuotaMonitor.exe"
    WriteRegStr HKCU "${KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    Delete "$INSTDIR\uninstall.ps1"
SectionEnd

Section "Uninstall"
    !insertmacro CheckClosed
    SetShellVarContext current
    SetRegView 64
    Delete "$SMPROGRAMS\Codex Quota Monitor.lnk"
    Delete "$DESKTOP\Codex Quota Monitor.lnk"
    DeleteRegKey HKCU "${KEY}"
    DeleteRegValue HKCU "${RUNKEY}" "CodexQuotaMonitor"
    Delete "$INSTDIR\CodexQuotaMonitor.exe"
    Delete "$INSTDIR\FeishuBridge.exe"
    Delete "$INSTDIR\codex-feishu-hook.ps1"
    Delete "$INSTDIR\LICENSE"
    Delete "$INSTDIR\README.md"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
SectionEnd
