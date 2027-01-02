; ATF per-user installer. The application never stores its normal library in Program files.
Unicode true
ManifestDPIAware true
ManifestSupportedOS all
RequestExecutionLevel user
SetCompressor /SOLID zlib
CRCCheck force
!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "WordFunc.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "payload.nsh"

!define TITLE "ATF · AnimeTvFilm Manager"
!define APPID "ATF.AnimeTvFilmManager"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APPID}"
!define WV "SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
!define WVURL "https://developer.microsoft.com/zh-cn/microsoft-edge/webview2/"
!define MUI_ICON "ATF.ico"
!define MUI_UNICON "ATF.ico"
!define MUI_CUSTOMFUNCTION_GUIINIT PrepareFont
!define MUI_CUSTOMFUNCTION_UNGUIINIT un.PrepareFont
Name "${TITLE}"
Caption "安装 ATF ${VERSION}"
UninstallCaption "卸载 ATF"
BrandingText " "
OutFile "..\ATF-v${VERSION}-Setup-x64.exe"
InstallDir "$LOCALAPPDATA\Programs\ATF"
ShowInstDetails nevershow
ShowUninstDetails nevershow
AllowRootDirInstall false
VIProductVersion "${NUMERIC}"
VIFileVersion "${NUMERIC}"
VIAddVersionKey /LANG=2052 "ProductName" "${TITLE}"
VIAddVersionKey /LANG=2052 "CompanyName" "ATF"
VIAddVersionKey /LANG=2052 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=2052 "FileVersion" "${NUMERIC}"
VIAddVersionKey /LANG=2052 "FileDescription" "ATF ${VERSION} 安装程序"
VIAddVersionKey /LANG=2052 "LegalCopyright" "ATF"
VIAddVersionKey /LANG=2052 "OriginalFilename" "ATF-v${VERSION}-Setup-x64.exe"

Var IsUpdate
Var DesktopChoice
Var OwnStart
Var OwnDesktop
Var DirCtl
Var CheckCtl
Var TextFont
Var Problem
Var WebReady
Var WorkDir
Var NewDir
Var OldDir
Var RollbackFailed
Var AppMutex
Var LastVersion
Var ExistingDir
Var LaunchCtl
Var AutoUpdate
Var AutoRestart
Var WaitCount

Page custom IntroPage IntroLeave
!define MUI_PAGE_HEADER_TEXT "正在安装 ATF"
!define MUI_PAGE_HEADER_SUBTEXT "复制程序文件并创建快捷方式。"
!insertmacro MUI_PAGE_INSTFILES
Page custom DonePage DoneLeave
UninstPage custom un.Confirm
!define MUI_PAGE_HEADER_TEXT "正在卸载 ATF"
!define MUI_PAGE_HEADER_SUBTEXT "正在移除程序文件。个人片库和媒体文件将会保留。"
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"
SetFont "Microsoft YaHei UI" 9

!macro StopWith CODE
  SetErrorLevel ${CODE}
  MessageBox MB_ICONEXCLAMATION|MB_OK "$Problem" /SD IDOK
  Quit
!macroend

!macro GuardFolder PATH BAD
  System::Call 'kernel32::GetFileAttributesW(w "${PATH}")i.r0'
  ${If} $0 <> -1
    IntOp $0 $0 & 0x410
    ${If} $0 <> 16
      Goto ${BAD}
    ${EndIf}
  ${EndIf}
!macroend

!macro RejectSpecial ITEM
  System::Call 'kernel32::GetFileAttributesW(w "$INSTDIR\${ITEM}")i.r0'
  ${If} $0 <> -1
    IntOp $0 $0 & 0x410
    ${If} $0 <> 0
      Goto bad
    ${EndIf}
  ${EndIf}
!macroend

!macro Shared PREFIX
Function ${PREFIX}PrepareFont
  CreateFont $TextFont "Microsoft YaHei UI" 11 600
  SetAutoClose true
FunctionEnd

Function ${PREFIX}InitCommon
  SetShellVarContext current
  SetRegView 64
  System::Call 'kernel32::CreateMutexW(p0,i0,w "Local\ATF.AnimeTvFilmManager.Setup")p.s ?e'
  Pop $0
  Pop $AppMutex
  ${If} $0 = 183
  ${OrIf} $AppMutex = 0
    StrCpy $Problem "另一个 ATF 安装或卸载窗口正在运行。请先完成该操作。"
    !insertmacro StopWith 32
  ${EndIf}
  ReadRegStr $ExistingDir HKCU "${ARP}" "InstallLocation"
  ReadRegStr $LastVersion HKCU "${ARP}" "DisplayVersion"
  ReadRegDWORD $OwnStart HKCU "${ARP}" "StartMenuShortcut"
  ReadRegDWORD $OwnDesktop HKCU "${ARP}" "DesktopShortcut"
  ClearErrors
FunctionEnd

; Do not follow links in a previously installed directory or delete user content.
Function ${PREFIX}CheckPath
  StrCpy $Problem "请选择本机磁盘中的独立文件夹，路径长度不超过 170 个字符。"
  StrLen $0 $INSTDIR
  ${If} $0 > 170
  ${OrIf} $0 < 4
    Return
  ${EndIf}
  StrCpy $0 $INSTDIR 2 1
  StrCmp $0 ":\" 0 bad
  System::Call 'kernel32::GetFullPathNameW(w "$INSTDIR",i 512,w .r0,p 0)i.r1'
  StrCmp $1 0 bad
  StrCmp $0 "$INSTDIR" 0 bad
  StrCpy $0 "$LOCALAPPDATA\ATF\"
  StrLen $1 $0
  StrCpy $2 "$INSTDIR\" $1
  StrCpy $Problem "该位置用于保存 ATF 片库。请选择其他程序安装目录。"
  StrCmp $0 $2 bad
  StrCpy $Problem "安装路径包含重定向链接或无效文件夹。请选择新的独立文件夹。"
  !insertmacro GuardFolder "$INSTDIR" bad
  !insertmacro GuardFolder "$INSTDIR\ui" bad
  !insertmacro GuardFolder "$INSTDIR\ui\assets" bad
  !insertmacro GuardFolder "$INSTDIR\Notices" bad
  !insertmacro EachManagedFile RejectSpecial
  StrCpy $Problem ""
  bad:
FunctionEnd

Function ${PREFIX}CheckClosed
  StrCpy $Problem ""
  IfFileExists "$INSTDIR\ATF.exe" 0 done
  StrCpy $WaitCount 0
  retry:
  ; OPEN_EXISTING probes for an image lock without writing any data.
  System::Call 'kernel32::CreateFileW(w "$INSTDIR\ATF.exe",i 0x40000000,i 7,p 0,i 3,i 0,p 0)p.r0'
  ${If} $0 P<> -1
    System::Call 'kernel32::CloseHandle(p r0)'
    StrCpy $Problem ""
    Return
  ${EndIf}
  ; The update was started by the closing app. Wait for the executable lock
  ; to be released without killing a player or another ATF process.
  ${If} $AutoUpdate == 1
  ${AndIf} $WaitCount < 150
    IntOp $WaitCount $WaitCount + 1
    Sleep 200
    Goto retry
  ${EndIf}
  StrCpy $Problem "无法更新正在使用的文件。请退出 ATF 和托盘进程，确认目录可写后重试。"
  MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$Problem" /SD IDCANCEL IDRETRY retry
  done:
FunctionEnd
!macroend
!insertmacro Shared ""
!insertmacro Shared "un."

Function CheckWebView
  StrCpy $WebReady 1
  SetRegView 32
  ReadRegStr $0 HKLM "${WV}" "pv"
  SetRegView 64
  ${If} $0 == ""
  ${OrIf} $0 == "0.0.0.0"
    ReadRegStr $1 HKCU "${WV}" "pv"
    ${If} $1 == ""
    ${OrIf} $1 == "0.0.0.0"
      StrCpy $WebReady 0
    ${EndIf}
  ${EndIf}
  ClearErrors
FunctionEnd

Function .onInit
  ${IfNot} ${AtLeastWin10}
  ${OrIfNot} ${IsNativeAMD64}
    StrCpy $Problem "ATF 需要 Windows 10 或 11 的 x64 系统。"
    !insertmacro StopWith 20
  ${EndIf}
  Call InitCommon
  StrCpy $IsUpdate 0
  StrCpy $AutoUpdate 0
  StrCpy $AutoRestart 0
  ${If} ${Silent}
    ${GetParameters} $0
    ${If} $0 == "/S /ATFUPDATE /ATFRESTART"
      StrCpy $AutoRestart 1
      StrCpy $AutoUpdate 1
    ${ElseIf} $0 == "/S /ATFUPDATE"
      StrCpy $AutoUpdate 1
    ${EndIf}
  ${EndIf}
  StrCpy $DesktopChoice 0
  ${If} $ExistingDir != ""
    ${VersionCompare} "$LastVersion" "${VERSION}" $0
    ${If} $0 == 1
      StrCpy $Problem "已经安装较新的 ATF $LastVersion。为保护片库，安装程序不会覆盖较新版本。"
      !insertmacro StopWith 21
    ${EndIf}
    StrCpy $INSTDIR $ExistingDir
    StrCpy $IsUpdate 1
    ${If} $OwnDesktop == 1
      IfFileExists "$DESKTOP\${TITLE}.lnk" 0 +2
        StrCpy $DesktopChoice 1
    ${EndIf}
  ${EndIf}
  ${If} $AutoUpdate == 1
    ; Never turn a scheduled update into a new installation or a downgrade.
    ${VersionCompare} "$LastVersion" "${VERSION}" $0
    ReadINIStr $1 "$INSTDIR\ATF-install.ini" "ATF" "Product"
    ReadINIStr $2 "$INSTDIR\ATF-install.ini" "ATF" "Version"
    ${If} $IsUpdate != 1
    ${OrIf} $0 != 2
    ${OrIf} $1 != "${APPID}"
    ${OrIf} $2 != $LastVersion
    ${OrIfNot} ${FileExists} "$INSTDIR\ATF.exe"
      StrCpy $Problem "自动更新需要已安装的旧版 ATF。"
      !insertmacro StopWith 23
    ${EndIf}
  ${EndIf}
  Call CheckWebView
FunctionEnd

Function CheckInstall
  Call CheckPath
  StrCmp $Problem "" 0 done
  Call CheckWebView
  ${If} $WebReady == 0
    StrCpy $Problem "未检测到 WebView2 运行时。请从微软官网安装常青版 WebView2 运行时，再重新点击安装。"
    Return
  ${EndIf}
  StrCpy $Problem "这个目录中有便携版或个人片库。请另选空文件夹，原有数据不会被改动。"
  IfFileExists "$INSTDIR\portable.flag" done
  IfFileExists "$INSTDIR\LibraryData\*.*" done
  ${If} $IsUpdate == 1
    ReadINIStr $0 "$INSTDIR\ATF-install.ini" "ATF" "Product"
    ${If} $0 == "${APPID}"
      StrCpy $Problem ""
      Return
    ${EndIf}
  ${EndIf}
  ; Only previously registered ATF installations may be updated in place.
  StrCpy $Problem "所选文件夹不为空。请另选一个空文件夹，避免覆盖其他文件。"
  IfFileExists "$INSTDIR\*.*" 0 empty
  FindFirst $0 $1 "$INSTDIR\*"
  StrCmp $0 "" empty
  loop:
    StrCmp $1 "" finish
    StrCmp $1 "." next
    StrCmp $1 ".." next
    FindClose $0
    Return
    next:
    FindNext $0 $1
    Goto loop
  finish:
  FindClose $0
  empty:
  ClearErrors
  StrCpy $Problem ""
  done:
FunctionEnd

Function un.onInit
  Call un.InitCommon
  Call un.CheckPath
  StrCmp $Problem "" 0 invalid
  StrCpy $Problem "无法确认此目录属于已安装的 ATF，已停止卸载以保护现有文件。"
  StrCmp $ExistingDir "$INSTDIR" 0 invalid
  ReadINIStr $0 "$INSTDIR\ATF-install.ini" "ATF" "Product"
  StrCmp $0 "${APPID}" 0 invalid
  StrCpy $Problem ""
  Return
  invalid:
  !insertmacro StopWith 22
FunctionEnd

!macro PageHeading TITLETEXT
  ${NSD_CreateLabel} 0u 3u 100% 19u "${TITLETEXT}"
  Pop $0
  SendMessage $0 ${WM_SETFONT} $TextFont 1
!macroend

Function IntroPage
  ${If} $IsUpdate == 1
    !insertmacro MUI_HEADER_TEXT "${TITLE}" "已安装 $LastVersion。更新或修复将保留你的片库。"
  ${Else}
    !insertmacro MUI_HEADER_TEXT "${TITLE}" "版本 ${VERSION}   ·   Windows x64"
  ${EndIf}
  nsDialogs::Create 1018
  Pop $0
  StrCmp $0 error 0 +2
    Abort
  !insertmacro PageHeading "安装位置"
  ${NSD_CreateDirRequest} 0u 26u 240u 16u "$INSTDIR"
  Pop $DirCtl
  ${NSD_CreateBrowseButton} 245u 25u 54u 18u "浏览…"
  Pop $1
  ${NSD_OnClick} $1 SelectDir
  ${If} $IsUpdate == 1
    EnableWindow $DirCtl 0
    EnableWindow $1 0
  ${EndIf}
  ${NSD_CreateLabel} 0u 49u 100% 14u "仅为当前用户安装，约需 52 MB 磁盘空间。"
  Pop $0
  ${NSD_CreateCheckBox} 0u 73u 100% 15u "创建桌面快捷方式"
  Pop $CheckCtl
  ${NSD_SetState} $CheckCtl $DesktopChoice
  ${If} $WebReady == 0
    ${NSD_CreateLink} 0u 96u 100% 14u "需要 WebView2 运行时，点击前往微软官网下载"
    Pop $0
    ${NSD_OnClick} $0 WebLink
  ${Else}
    ${NSD_CreateLabel} 0u 100u 100% 14u "片库与程序分开保存，卸载时会保留个人数据。"
    Pop $0
  ${EndIf}
  ${NSD_CreateLabel} 0u 117u 100% 15u "播放视频需另装 PotPlayer。"
  Pop $0
  nsDialogs::Show
FunctionEnd

Function WebLink
  Pop $0
  ExecShell "open" "${WVURL}"
FunctionEnd

Function SelectDir
  Pop $0
  ${NSD_GetText} $DirCtl $1
  nsDialogs::SelectFolderDialog "选择 ATF 的安装位置" "$1"
  Pop $0
  StrCmp $0 error done
  ${GetFileName} "$0" $1
  ${If} $1 != "ATF"
    StrCpy $1 $0 1 -1
    ${If} $1 == "\"
      StrCpy $0 "$0ATF"
    ${Else}
      StrCpy $0 "$0\ATF"
    ${EndIf}
  ${EndIf}
  ${NSD_SetText} $DirCtl "$0"
  done:
FunctionEnd

Function IntroLeave
  ${NSD_GetText} $DirCtl $INSTDIR
  ${NSD_GetState} $CheckCtl $DesktopChoice
  Call CheckInstall
  ${If} $Problem != ""
    MessageBox MB_OK|MB_ICONEXCLAMATION "$Problem"
    Abort
  ${EndIf}
FunctionEnd

Function DonePage
  !insertmacro MUI_HEADER_TEXT "${TITLE}" "ATF ${VERSION} 已安装完成。"
  nsDialogs::Create 1018
  Pop $0
  StrCmp $0 error 0 +2
    Abort
  ShowWindow $mui.Button.Back 0
  ShowWindow $mui.Button.Cancel 0
  SendMessage $mui.Button.Next ${WM_SETTEXT} 0 "STR:完成(&F)"
  !insertmacro PageHeading "开始使用"
  ${NSD_CreateLabel} 0u 27u 100% 31u "从「设置 → 媒体位置」添加视频，或前往「发现」浏览作品。"
  Pop $0
  ${NSD_CreateLabel} 0u 64u 100% 36u "迁移便携版片库，请进入「设置 → 备份与恢复」。$\r$\n先在旧版点「立即备份」，再在新版点「恢复备份」。"
  Pop $0
  ${NSD_CreateCheckBox} 0u 111u 100% 16u "启动 ATF"
  Pop $LaunchCtl
  ${NSD_Check} $LaunchCtl
  nsDialogs::Show
FunctionEnd

Function DoneLeave
  ${NSD_GetState} $LaunchCtl $0
  ${If} $0 == 1
    SetOutPath "$INSTDIR"
    Exec '"$INSTDIR\ATF.exe"'
  ${EndIf}
FunctionEnd

Function un.Confirm
  !insertmacro MUI_HEADER_TEXT "${TITLE}" "即将移除程序和安装时创建的快捷方式。"
  nsDialogs::Create 1018
  Pop $0
  StrCmp $0 error 0 +2
    Abort
  !insertmacro PageHeading "卸载 ATF"
  ${NSD_CreateLabel} 0u 28u 100% 38u "$INSTDIR"
  Pop $0
  ${NSD_CreateLabel} 0u 72u 100% 34u "收藏、评分、播放记录和账号设置会保留。原始视频与字幕文件不会被删除。"
  Pop $0
  ${NSD_CreateLabel} 0u 114u 100% 16u "请先退出 ATF，包括托盘进程。"
  Pop $0
  nsDialogs::Show
FunctionEnd

; Swap only the files in the verified distribution. Never remove a directory recursively.
!macro MakeTree ROOT
  CreateDirectory "${ROOT}\ui\assets"
  CreateDirectory "${ROOT}\Notices"
!macroend
!macro DropEmpty ROOT
  RMDir "${ROOT}\ui\assets"
  RMDir "${ROOT}\ui"
  RMDir "${ROOT}\Notices"
  RMDir "${ROOT}"
!macroend
!macro SaveFile ITEM
  ${If} ${FileExists} "$INSTDIR\${ITEM}"
    Rename "$INSTDIR\${ITEM}" "$OldDir\${ITEM}"
    IfErrors save_failed
  ${EndIf}
!macroend
!macro DeployFile ITEM
  Rename "$NewDir\${ITEM}" "$INSTDIR\${ITEM}"
  IfErrors deploy_failed
!macroend
!macro RemoveDeployed ITEM
  ${IfNot} ${FileExists} "$NewDir\${ITEM}"
    Delete "$INSTDIR\${ITEM}"
  ${EndIf}
!macroend
!macro RestoreFile ITEM
  ${If} ${FileExists} "$OldDir\${ITEM}"
    ClearErrors
    Rename "$OldDir\${ITEM}" "$INSTDIR\${ITEM}"
    IfErrors 0 +2
      StrCpy $RollbackFailed 1
  ${EndIf}
!macroend
!macro RemoveStaged ITEM
  Delete "$NewDir\${ITEM}"
!macroend
!macro RemoveOld ITEM
  Delete "$OldDir\${ITEM}"
!macroend

!macro BeginWork
  ClearErrors
  CreateDirectory "$INSTDIR"
  IfErrors no_workspace
  GetTempFileName $WorkDir "$INSTDIR"
  IfErrors no_workspace
  Delete "$WorkDir"
  IfErrors no_workspace
  StrCpy $NewDir "$WorkDir\new"
  StrCpy $OldDir "$WorkDir\old"
  StrCpy $RollbackFailed 0
  !insertmacro MakeTree "$OldDir"
  IfErrors no_workspace
!macroend

!macro EndWork
  SetOutPath "$TEMP"
  !insertmacro DropEmpty "$OldDir"
  RMDir "$WorkDir"
!macroend

!macro CannotWrite
  no_workspace:
  StrCpy $Problem "无法在所选目录准备文件，请检查磁盘空间和写入权限。"
  !insertmacro StopWith 24
!macroend

!macro ReportFailure
  ${If} $RollbackFailed == 1
    StrCpy $Problem "部分文件仍被占用，原文件已保存在 $OldDir 。请关闭 ATF 后重试。"
  ${Else}
    StrCpy $Problem "文件可能被占用或无法写入。原有程序文件未更改，请退出 ATF 后重试。"
  ${EndIf}
  !insertmacro StopWith 25
!macroend

Section "ATF"
  Call CheckInstall
  ${If} $Problem != ""
    !insertmacro StopWith 23
  ${EndIf}
  Call CheckClosed
  ${If} $Problem != ""
    !insertmacro StopWith 26
  ${EndIf}
  !insertmacro BeginWork
  SetDetailsPrint textonly
  DetailPrint "正在准备 ATF ${VERSION}…"
  SetDetailsPrint listonly
  ClearErrors
  !insertmacro MakeTree "$NewDir"
  IfErrors stage_failed
  SetOverwrite try
  !insertmacro StagePayload
  IfErrors stage_failed
  WriteUninstaller "$NewDir\Uninstall.exe"
  IfErrors stage_failed
  WriteINIStr "$NewDir\ATF-install.ini" "ATF" "Product" "${APPID}"
  WriteINIStr "$NewDir\ATF-install.ini" "ATF" "Version" "${VERSION}"
  IfErrors stage_failed
  SetOutPath "$INSTDIR"
  SetDetailsPrint textonly
  DetailPrint "正在安装程序文件…"
  SetDetailsPrint listonly
  !insertmacro MakeTree "$INSTDIR"
  IfErrors stage_failed
  ClearErrors
  ${If} $IsUpdate == 1
    !insertmacro EachManagedFile SaveFile
  ${EndIf}
  ClearErrors
  !insertmacro EachManagedFile DeployFile
  ClearErrors
  WriteRegStr HKCU "${ARP}" "DisplayName" "${TITLE}"
  WriteRegStr HKCU "${ARP}" "Publisher" "ATF"
  WriteRegStr HKCU "${ARP}" "DisplayIcon" '"$INSTDIR\ATF.exe",0'
  WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${ARP}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${ARP}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${ARP}" "NoModify" 1
  WriteRegDWORD HKCU "${ARP}" "NoRepair" 1
  WriteRegDWORD HKCU "${ARP}" "EstimatedSize" ${ESTIMATED}
  WriteRegStr HKCU "${ARP}" "DisplayVersion" "${VERSION}"
  IfErrors registration_failed
  SetDetailsPrint textonly
  DetailPrint "正在创建快捷方式…"
  SetDetailsPrint listonly
  ${IfNot} ${FileExists} "$SMPROGRAMS\${TITLE}.lnk"
    ClearErrors
    CreateShortCut "$SMPROGRAMS\${TITLE}.lnk" "$INSTDIR\ATF.exe" "" "$INSTDIR\ATF.exe" 0 SW_SHOWNORMAL "" "${TITLE}"
    IfErrors +2
      WriteRegDWORD HKCU "${ARP}" "StartMenuShortcut" 1
  ${EndIf}
  ${If} $DesktopChoice == 1
    ${IfNot} ${FileExists} "$DESKTOP\${TITLE}.lnk"
      ClearErrors
      CreateShortCut "$DESKTOP\${TITLE}.lnk" "$INSTDIR\ATF.exe" "" "$INSTDIR\ATF.exe" 0 SW_SHOWNORMAL "" "${TITLE}"
      IfErrors +2
        WriteRegDWORD HKCU "${ARP}" "DesktopShortcut" 1
    ${EndIf}
  ${ElseIf} $OwnDesktop == 1
    Delete "$DESKTOP\${TITLE}.lnk"
    WriteRegDWORD HKCU "${ARP}" "DesktopShortcut" 0
  ${EndIf}
  !insertmacro EachManagedFile RemoveOld
  !insertmacro DropEmpty "$NewDir"
  !insertmacro EndWork
  ${If} $AutoRestart == 1
    Exec '"$INSTDIR\ATF.exe"'
  ${EndIf}
  SetErrorLevel 0
  Goto completed
  registration_failed:
    ${If} $IsUpdate == 0
      DeleteRegKey HKCU "${ARP}"
    ${Else}
      WriteRegStr HKCU "${ARP}" "DisplayVersion" "$LastVersion"
    ${EndIf}
  deploy_failed:
    !insertmacro EachManagedFile RemoveDeployed
  save_failed:
    !insertmacro EachManagedFile RestoreFile
  stage_failed:
    SetOutPath "$TEMP"
    !insertmacro EachManagedFile RemoveStaged
    !insertmacro DropEmpty "$NewDir"
    !insertmacro EndWork
    ${If} $IsUpdate == 0
      !insertmacro DropEmpty "$INSTDIR"
    ${EndIf}
    !insertmacro ReportFailure
  !insertmacro CannotWrite
  completed:
SectionEnd

Section "Uninstall"
  Call un.CheckClosed
  ${If} $Problem != ""
    !insertmacro StopWith 26
  ${EndIf}
  !insertmacro BeginWork
  SetDetailsPrint textonly
  DetailPrint "正在卸载 ATF…"
  SetDetailsPrint listonly
  SetOutPath "$TEMP"
  ClearErrors
  !insertmacro EachManagedFile SaveFile
  ClearErrors
  DeleteRegKey HKCU "${ARP}"
  IfErrors save_failed
  ${If} $OwnStart == 1
    Delete "$SMPROGRAMS\${TITLE}.lnk"
  ${EndIf}
  ${If} $OwnDesktop == 1
    Delete "$DESKTOP\${TITLE}.lnk"
  ${EndIf}
  !insertmacro EachManagedFile RemoveOld
  !insertmacro EndWork
  !insertmacro DropEmpty "$INSTDIR"
  SetErrorLevel 0
  Goto completed
  save_failed:
    !insertmacro EachManagedFile RestoreFile
    !insertmacro EndWork
    !insertmacro ReportFailure
  !insertmacro CannotWrite
  completed:
SectionEnd
