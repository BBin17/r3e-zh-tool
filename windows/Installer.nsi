Unicode true
RequestExecutionLevel user
SetCompressor /SOLID lzma

!include "MUI2.nsh"
!include "LogicLib.nsh"

!define EXE_NAME "R3E-ZH-Tool.exe"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${INSTALL_ID}"

Name "R3E 汉化工具 ${PRODUCT_VERSION}"
OutFile "${OUTPUT_FILE}"
InstallDir "$LOCALAPPDATA\Programs\${INSTALL_ID}"

Var ExistingFolder

!define MUI_ICON "${APP_ICON}"
!insertmacro MUI_PAGE_WELCOME

!define MUI_PAGE_CUSTOMFUNCTION_LEAVE ValidateDirectory
!insertmacro MUI_PAGE_DIRECTORY

!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\${EXE_NAME}"
!define MUI_FINISHPAGE_RUN_TEXT "打开 R3E 汉化工具"
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_LANGUAGE "SimpChinese"

Function .onInit
    SetRegView 64
    ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallLocation"
    IfFileExists "$0\${EXE_NAME}" 0 check_default
    StrCpy $ExistingFolder $0
    Goto use_existing
check_default:
    IfFileExists "$LOCALAPPDATA\Programs\${INSTALL_ID}\${EXE_NAME}" 0 done
    StrCpy $ExistingFolder "$LOCALAPPDATA\Programs\${INSTALL_ID}"
use_existing:
    StrCpy $INSTDIR $ExistingFolder
done:
FunctionEnd

Function ValidateDirectory
    ${If} $ExistingFolder != ""
    ${AndIf} $INSTDIR != $ExistingFolder
        MessageBox MB_OK|MB_ICONEXCLAMATION "已检测到现有安装，请继续使用原来的安装目录。"
        StrCpy $INSTDIR $ExistingFolder
        Abort
    ${EndIf}
FunctionEnd

Section "R3E 汉化工具"
    InitPluginsDir
    SetOutPath "$PLUGINSDIR"
    File "${PAYLOAD_FILE}"
    AddSize ${EXTRA_SIZE_KB}
    DetailPrint "正在安装 R3E 汉化工具…"
    ClearErrors
    ExecWait '"$PLUGINSDIR\${EXE_NAME}" --install-from-setup "$INSTDIR"' $0
    ${If} ${Errors}
        Abort "无法启动安装程序。"
    ${ElseIf} $0 != 0
        Abort "安装未完成。请检查安装目录和提示信息后重试。"
    ${EndIf}
    SetOutPath "$INSTDIR"
SectionEnd
