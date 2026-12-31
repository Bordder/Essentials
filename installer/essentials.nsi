; The setup file. Build it with scripts/package.sh, which passes VERSION, NUMBERS, APP and OUT.
;
; It installs for the current user, so Windows never asks for an administrator:
;   <folder>\app            the program. Each version replaces this folder whole, so no old files stay behind.
;   <folder>\Uninstall.exe
; Settings live in %LocalAppData%\Essentials. Setup never touches them.
;
; The new version is unpacked beside the old one and started once before anything is replaced. If Windows
; blocks it, the old version stays. Closing the app and undoing its changes to Windows is done by the app
; itself: see src/Essentials.App/Maintenance.cs.
;
; Switches:
;   /UPDATE   no questions, and Essentials is started again at the end, also when the update failed
;   /TRAY     with /UPDATE: start it hidden, by the clock
;   /S        no window at all
;   /D=path   another folder, for a first install. It has to come last.
; Exit codes: 0 done, 1 cancelled, 2 failed. The reason is in %LocalAppData%\Essentials\setup.log.

Unicode true
Target amd64-unicode
SetCompressor /SOLID lzma
SetCompressorDictSize 64
RequestExecutionLevel user
ManifestDPIAware true
ManifestSupportedOS Win10

!define NAME "Essentials"
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Essentials"
!define SITE "https://github.com/alfbaggers/Essentials"
!define DATA "$LOCALAPPDATA\Essentials"

!include MUI2.nsh
!include LogicLib.nsh
!include FileFunc.nsh
!include WinVer.nsh

Name "${NAME}"
OutFile "${OUT}"
BrandingText "${NAME} ${VERSION}"
ShowInstDetails nevershow
ShowUninstDetails nevershow

VIProductVersion "${NUMBERS}"
VIAddVersionKey ProductName "${NAME}"
VIAddVersionKey ProductVersion "${VERSION}"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey FileDescription "${NAME} setup"
VIAddVersionKey LegalCopyright ""

Var Update      ; 1 with /UPDATE
Var Tray        ; 1 with /TRAY
Var Installed   ; the folder of the installed copy, or empty
Var OldVersion
Var WantIcon    ; 1 for a desktop icon
Var WipeData    ; uninstall: 1 to delete the settings too
Var LogFile
Var FolderBox
Var IconBox
Var DataBox

!define MUI_ICON "..\src\Essentials.App\Assets\essentials.ico"
!define MUI_UNICON "..\src\Essentials.App\Assets\essentials.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "side.bmp"
!define MUI_FINISHPAGE_TITLE "Essentials is installed"
!define MUI_FINISHPAGE_TEXT "You'll find it in the Start menu. To remove it later, use Settings > Apps > Installed apps."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Open Essentials"
!define MUI_FINISHPAGE_RUN_FUNCTION StartApp

Page custom OptionsPage OptionsLeave
!insertmacro MUI_PAGE_INSTFILES
!define MUI_PAGE_CUSTOMFUNCTION_PRE SkipOnUpdate
!insertmacro MUI_PAGE_FINISH

UninstPage custom un.OptionsPage un.OptionsLeave
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"

; ---- Shared by setup and uninstall ----

!macro Log text
    ${If} $LogFile != ""
        FileWriteUTF16LE $LogFile "${text}$\r$\n"
    ${EndIf}
!macroend
!define Log "!insertmacro Log"

!macro OpenLog what
    CreateDirectory "${DATA}"
    ClearErrors
    FileOpen $LogFile "${DATA}\setup.log" w
    ${If} ${Errors}
        StrCpy $LogFile ""
    ${EndIf}
    ${GetTime} "" "L" $0 $1 $2 $3 $4 $5 $6
    ${If} $LogFile != ""
        FileWriteUTF16LE /BOM $LogFile "$2-$1-$0 $4:$5:$6 ${what}$\r$\n"
    ${EndIf}
!macroend

; Says what is going on. NSIS's own lines, such as full commands, stay out of the window.
!macro Step text
    SetDetailsPrint both
    DetailPrint "${text}"
    SetDetailsPrint none
!macroend
!define Step "!insertmacro Step"

!macro OneAtATime
    System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Essentials.Setup") p .r1 ?e'
    Pop $0
    ${If} $0 = 183 ; ERROR_ALREADY_EXISTS
        MessageBox MB_OK|MB_ICONEXCLAMATION "Setup or uninstall of Essentials is already open." /SD IDOK
        SetErrorLevel 2
        Quit
    ${EndIf}
!macroend

; Moves a folder, and keeps trying while a closing program still holds a file in it. Sets the error flag.
!macro MoveFolder from to
    StrCpy $R0 0
    ${Do}
        ClearErrors
        Rename "${from}" "${to}"
        ${IfNot} ${Errors}
            ${ExitDo}
        ${EndIf}
        IntOp $R0 $R0 + 1
        ${If} $R0 >= 40
            SetErrors
            ${ExitDo}
        ${EndIf}
        Sleep 500
    ${Loop}
!macroend

; ---- Setup ----

Function .onInit
    StrCpy $LogFile ""
    ${IfNot} ${AtLeastBuild} 19041
        MessageBox MB_OK|MB_ICONSTOP "Essentials needs Windows 10 version 2004 or later." /SD IDOK
        SetErrorLevel 2
        Quit
    ${EndIf}
    !insertmacro OneAtATime

    ${GetParameters} $R1
    ClearErrors
    ${GetOptions} $R1 "/UPDATE" $0
    ${IfNot} ${Errors}
        StrCpy $Update 1
    ${EndIf}
    ClearErrors
    ${GetOptions} $R1 "/TRAY" $0
    ${IfNot} ${Errors}
        StrCpy $Tray 1
    ${EndIf}

    ReadRegStr $Installed HKCU "${KEY}" "InstallLocation"
    ReadRegStr $OldVersion HKCU "${KEY}" "DisplayVersion"
    ${If} $Installed != ""
    ${AndIfNot} ${FileExists} "$Installed\app\Essentials.exe"
    ${AndIfNot} ${FileExists} "$Installed\app.old\Essentials.exe"
        StrCpy $Installed "" ; somebody deleted it by hand
    ${EndIf}
    ${If} $Installed != ""
        StrCpy $INSTDIR $Installed
    ${ElseIf} $INSTDIR == ""
        StrCpy $INSTDIR "$LOCALAPPDATA\Programs\Essentials"
    ${EndIf}
FunctionEnd

Function OptionsPage
    ${If} $Update = 1
        Abort
    ${EndIf}
    ${If} $Installed != ""
        !insertmacro MUI_HEADER_TEXT "Update Essentials" "Version ${VERSION}"
    ${Else}
        !insertmacro MUI_HEADER_TEXT "Install Essentials" "Version ${VERSION}"
    ${EndIf}
    nsDialogs::Create 1018
    Pop $0

    ${If} $Installed != ""
        ${NSD_CreateLabel} 0 0 100% 24u "This replaces version $OldVersion. Your settings stay as they are."
    ${Else}
        ${NSD_CreateLabel} 0 0 100% 24u "Essentials installs for you only and doesn't need an administrator. Settings from an unzipped copy are kept."
    ${EndIf}
    Pop $0

    ${NSD_CreateLabel} 0 34u 100% 10u "Folder"
    Pop $0
    ${NSD_CreateText} 0 46u 78% 13u "$INSTDIR"
    Pop $FolderBox
    ${NSD_CreateBrowseButton} 80% 45u 20% 15u "Browse..."
    Pop $1
    ${NSD_OnClick} $1 BrowseFolder
    ${If} $Installed != ""
        EnableWindow $FolderBox 0
        EnableWindow $1 0
        ${NSD_CreateLabel} 0 63u 100% 10u "To move it, uninstall it first. Your settings can stay."
        Pop $0
    ${EndIf}

    ${NSD_CreateCheckbox} 0 84u 100% 12u "Add a desktop icon"
    Pop $IconBox
    ${If} $Installed == ""
    ${OrIf} ${FileExists} "$DESKTOP\Essentials.lnk"
        ${NSD_Check} $IconBox
    ${EndIf}

    GetDlgItem $0 $HWNDPARENT 1
    ${If} $Installed != ""
        SendMessage $0 ${WM_SETTEXT} 0 "STR:Update"
    ${Else}
        SendMessage $0 ${WM_SETTEXT} 0 "STR:Install"
    ${EndIf}
    nsDialogs::Show
FunctionEnd

Function BrowseFolder
    ${NSD_GetText} $FolderBox $0
    nsDialogs::SelectFolderDialog "Where should Essentials go?" "$0"
    Pop $0
    ${If} $0 != error
        Call TidyFolder
        ${NSD_SetText} $FolderBox $0
    ${EndIf}
FunctionEnd

; $0 always ends in a folder called Essentials, so a choice like D:\ or Downloads never fills with our files.
Function TidyFolder
    ${Do}
        StrCpy $1 $0 1 -1
        ${If} $1 != "\"
            ${ExitDo}
        ${EndIf}
        StrCpy $0 $0 -1
    ${Loop}
    ${GetFileName} $0 $1
    ${If} $1 != "Essentials"
        StrCpy $0 "$0\Essentials"
    ${EndIf}
FunctionEnd

Function OptionsLeave
    ${NSD_GetState} $IconBox $WantIcon
    ${If} $Installed == ""
        ${NSD_GetText} $FolderBox $0
        Call TidyFolder
        StrCpy $1 $0 1 1
        ${If} $1 != ":"
            MessageBox MB_OK|MB_ICONEXCLAMATION "Choose a folder on one of your drives, such as D:\Apps."
            Abort
        ${EndIf}
        StrCpy $INSTDIR $0
        Call CheckFolder
        ${If} $0 != ""
            MessageBox MB_OK|MB_ICONEXCLAMATION "$0"
            Abort
        ${EndIf}
    ${EndIf}
FunctionEnd

; $0 says what is wrong with $INSTDIR, or is empty.
Function CheckFolder
    StrCpy $0 ""
    ${If} $INSTDIR == "${DATA}"
        StrCpy $0 "Essentials keeps its settings in that folder. Choose another one."
        Return
    ${EndIf}
    ${If} ${FileExists} "$INSTDIR\app\*.*"
    ${AndIfNot} ${FileExists} "$INSTDIR\app\Essentials.exe"
    ${AndIfNot} ${FileExists} "$INSTDIR\app.old\Essentials.exe"
        StrCpy $0 "$INSTDIR already holds something else. Choose another folder."
        Return
    ${EndIf}
    ClearErrors
    CreateDirectory "$INSTDIR"
    GetTempFileName $1 "$INSTDIR"
    ${If} ${Errors}
        StrCpy $0 "Windows doesn't let you write to $INSTDIR. Choose another folder."
        Return
    ${EndIf}
    Delete $1
    ${GetRoot} "$INSTDIR" $1
    ${DriveSpace} "$1\" "/D=F /S=M" $2
    ${If} $2 < ${MEGABYTES}
        StrCpy $0 "Essentials needs ${MEGABYTES} MB free on $1, and there is only $2 MB."
        RMDir "$INSTDIR"
    ${EndIf}
FunctionEnd

Function SkipOnUpdate
    ${If} $Update = 1
        Abort
    ${EndIf}
FunctionEnd

Function StartApp
    SetOutPath "$INSTDIR\app"
    ${If} $Tray = 1
        Exec '"$INSTDIR\app\Essentials.exe" --tray'
    ${Else}
        Exec '"$INSTDIR\app\Essentials.exe"'
    ${EndIf}
    SetOutPath "$TEMP"
FunctionEnd

; $R9 is the reason, for the person.
Function Fail
    ${Log} "Failed: $R9"
    SetOutPath "$TEMP"
    RMDir /r "$INSTDIR\app.new"
    RMDir "$INSTDIR"
    MessageBox MB_OK|MB_ICONSTOP "$R9" /SD IDOK
    SetErrorLevel 2
    ${If} $Update = 1
        ${If} ${FileExists} "$INSTDIR\app\Essentials.exe"
            Call StartApp
        ${EndIf}
        Quit
    ${EndIf}
    Abort
FunctionEnd

!macro Fail reason
    StrCpy $R9 "${reason}"
    Call Fail
!macroend
!define Fail "!insertmacro Fail"

Section "Essentials"
    !insertmacro OpenLog "Setup ${VERSION}"
    ${Log} "Folder: $INSTDIR"
    ${Log} "Replaces: $OldVersion"

    Call CheckFolder
    ${If} $0 != ""
        ${Fail} "$0"
    ${EndIf}

    ; The power went out halfway through the last update.
    ${If} ${FileExists} "$INSTDIR\app.old\Essentials.exe"
    ${AndIfNot} ${FileExists} "$INSTDIR\app\Essentials.exe"
        Rename "$INSTDIR\app.old" "$INSTDIR\app"
    ${EndIf}
    RMDir /r "$INSTDIR\app.new"
    RMDir /r "$INSTDIR\app.old"

    ${Step} "Unpacking..."
    ClearErrors
    SetOverwrite try
    SetOutPath "$INSTDIR\app.new"
    File /r "${APP}/*"
    SetOutPath "$TEMP" ; a folder can't be moved while it is the current one
    ${If} ${Errors}
        ${Fail} "Essentials could not be unpacked. Your antivirus may have blocked a file."
    ${EndIf}
    ${Log} "Unpacked"

    ${Step} "Closing Essentials..."
    ${Do}
        ClearErrors
        ExecWait '"$INSTDIR\app.new\Essentials.exe" --quit' $0
        ${If} ${Errors}
            ${Fail} "Windows blocked this version of Essentials, so nothing was changed. This is probably Smart App Control, because the app isn't signed."
        ${EndIf}
        ${Log} "Close request: $0"
        ${If} $0 = 0
            ${ExitDo}
        ${ElseIf} $0 = 10
        ${OrIf} $0 = 11
            MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Essentials is still open.$\n$\nRight-click its icon by the clock, choose Exit, then press Retry." /SD IDCANCEL IDRETRY again
            ${Fail} "Essentials was still open, so nothing was changed."
            again:
        ${Else}
            ${Fail} "This version of Essentials doesn't start on this PC, so nothing was changed. Windows may have blocked one of its files. (code $0)"
        ${EndIf}
    ${Loop}

    ${Step} "Installing..."
    ${If} ${FileExists} "$INSTDIR\app\Essentials.exe"
        !insertmacro MoveFolder "$INSTDIR\app" "$INSTDIR\app.old"
        ${If} ${Errors}
            ${Fail} "A file of the old version is still in use, so nothing was changed. Restart the PC and try again."
        ${EndIf}
    ${EndIf}
    RMDir "$INSTDIR\app" ; only if it is empty
    !insertmacro MoveFolder "$INSTDIR\app.new" "$INSTDIR\app"
    ${If} ${Errors}
        Rename "$INSTDIR\app.old" "$INSTDIR\app"
        ${Fail} "The new version could not be put in place, so nothing was changed. Try again."
    ${EndIf}
    RMDir /r "$INSTDIR\app.old"
    ${Log} "In place"

    WriteUninstaller "$INSTDIR\Uninstall.exe"
    WriteRegStr HKCU "${KEY}" "DisplayName" "${NAME}"
    WriteRegStr HKCU "${KEY}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKCU "${KEY}" "Publisher" "alfbaggers"
    WriteRegStr HKCU "${KEY}" "DisplayIcon" "$INSTDIR\app\Essentials.exe"
    WriteRegStr HKCU "${KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKCU "${KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
    WriteRegStr HKCU "${KEY}" "URLInfoAbout" "${SITE}"
    WriteRegDWORD HKCU "${KEY}" "EstimatedSize" ${KILOBYTES}
    WriteRegDWORD HKCU "${KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${KEY}" "NoRepair" 1

    ; An icon that is already there may point at an unzipped copy.
    ${If} $WantIcon <> 1
    ${AndIf} ${FileExists} "$DESKTOP\Essentials.lnk"
    ${AndIf} $Update = 1
        StrCpy $WantIcon 1
    ${EndIf}
    SetOutPath "$INSTDIR\app" ; shortcuts start in the current folder
    CreateShortcut "$SMPROGRAMS\Essentials.lnk" "$INSTDIR\app\Essentials.exe"
    ${If} $WantIcon = 1
        CreateShortcut "$DESKTOP\Essentials.lnk" "$INSTDIR\app\Essentials.exe"
    ${EndIf}
    SetOutPath "$TEMP"

    ${Log} "Done"
    ${If} $Update = 1
        SetAutoClose true
        Call StartApp
    ${EndIf}
SectionEnd

; Reached when Windows refuses to write a file and setup gives up by itself, for example on a full drive.
Function .onInstFailed
    ${IfNot} ${FileExists} "$INSTDIR\app.new\*.*"
        Return
    ${EndIf}
    ${Log} "Stopped while unpacking"
    SetOutPath "$TEMP"
    RMDir /r "$INSTDIR\app.new"
    ${If} $Update = 1
    ${AndIf} ${FileExists} "$INSTDIR\app\Essentials.exe"
        Call StartApp
    ${EndIf}
FunctionEnd

; ---- Uninstall ----

Function un.onInit
    StrCpy $LogFile ""
    !insertmacro OneAtATime
FunctionEnd

Function un.OptionsPage
    !insertmacro MUI_HEADER_TEXT "Uninstall Essentials" "Remove it from this PC"
    nsDialogs::Create 1018
    Pop $0
    ${NSD_CreateLabel} 0 0 100% 34u "This removes the app, its shortcuts and its right-click entries, and puts back what Taskbar && Start changed. Your clips and screenshots stay where they are."
    Pop $0
    ${NSD_CreateCheckbox} 0 44u 100% 12u "Also delete my settings, file index, sensor logs and benchmark results"
    Pop $DataBox
    GetDlgItem $0 $HWNDPARENT 1
    SendMessage $0 ${WM_SETTEXT} 0 "STR:Uninstall"
    nsDialogs::Show
FunctionEnd

Function un.OptionsLeave
    ${NSD_GetState} $DataBox $WipeData
FunctionEnd

Section "Uninstall"
    !insertmacro OpenLog "Uninstall ${VERSION}"
    SetOutPath "$TEMP"

    ${If} ${FileExists} "$INSTDIR\app\Essentials.exe"
        ${Step} "Closing Essentials..."
        ${Do}
            ClearErrors
            ExecWait '"$INSTDIR\app\Essentials.exe" --quit' $0
            ${If} ${Errors}
                StrCpy $0 blocked
                ${ExitDo}
            ${EndIf}
            ${Log} "Close request: $0"
            ${If} $0 <> 10
            ${AndIf} $0 <> 11
                ${ExitDo}
            ${EndIf}
            MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Essentials is still open.$\n$\nRight-click its icon by the clock, choose Exit, then press Retry." /SD IDCANCEL IDRETRY again
            SetErrorLevel 2
            Abort "Essentials was still open, so it was not removed."
            again:
        ${Loop}

        ${Step} "Undoing changes to Windows..."
        ${If} $0 != blocked
            ExecWait '"$INSTDIR\app\Essentials.exe" --remove-traces' $0
        ${EndIf}
        ${Log} "Undo changes to Windows: $0"
        ${If} $0 != 0
            MessageBox MB_OK|MB_ICONEXCLAMATION "Some changes to Windows could not be undone, such as right-click entries or taskbar settings. The rest will still be removed." /SD IDOK
        ${EndIf}

        ${Step} "Removing files..."
        !insertmacro MoveFolder "$INSTDIR\app" "$INSTDIR\app.old"
        ${If} ${Errors}
            ${Log} "Failed: a file is in use"
            MessageBox MB_OK|MB_ICONSTOP "A file is still in use. Restart the PC and uninstall again." /SD IDOK
            SetErrorLevel 2
            Abort "Essentials was not removed."
        ${EndIf}
    ${EndIf}
    ; These three folder names are only ever made by setup.
    RMDir /r "$INSTDIR\app.old"
    RMDir /r "$INSTDIR\app.new"
    RMDir /r "$TEMP\essentials-archive-view"
    Delete "$SMPROGRAMS\Essentials.lnk"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR" ; only if nothing else is in it
    DeleteRegKey HKCU "${KEY}"
    ${Log} "Done"
    ${If} $LogFile != ""
        FileClose $LogFile
        StrCpy $LogFile ""
    ${EndIf}
    ${If} $WipeData = 1
        RMDir /r "${DATA}"
    ${EndIf}
SectionEnd
