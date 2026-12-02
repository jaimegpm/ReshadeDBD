Unicode true
RequestExecutionLevel user
ManifestDPIAwareness PerMonitorV2
SetCompressor /SOLID lzma
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"

Name "ReshadeDBD"
Caption "ReshadeDBD Installer"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\ReshadeDBD.Desktop\"
InstallDirRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\ReshadeDBD.Desktop" "InstallLocation"
BrandingText "ReshadeDBD"
VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductName" "ReshadeDBD"
VIAddVersionKey /LANG=1033 "FileDescription" "ReshadeDBD Installer"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "ReshadeDBD"

!define MUI_ICON "${BRAND_ICON}"
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "${HEADER_BITMAP}"
!define MUI_WELCOMEFINISHPAGE_BITMAP "${FINISH_BITMAP}"
!define MUI_ABORTWARNING
!define MUI_DIRECTORYPAGE_TEXT_TOP "Choose where to install ReshadeDBD. Setup will download the latest release for Windows."
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE CheckDirectory
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "ReshadeDBD is installed"
!define MUI_FINISHPAGE_TEXT "Your preset library is ready to open."
!define MUI_FINISHPAGE_RUN "$INSTDIR\ReshadeDBD.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Open ReshadeDBD"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_LANGUAGE "English"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "ReshadeDBD requires 64-bit Windows." /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
  SetRegView 64
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File "/oname=ReleaseDownload.exe" "${HELPER}"
FunctionEnd

Function CheckDirectory
  nsExec::ExecToStack '"$PLUGINSDIR\ReleaseDownload.exe" folder "$INSTDIR\."'
  Pop $0
  Pop $1
  ${If} $0 != 0
    MessageBox MB_OK|MB_ICONEXCLAMATION "$1" /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
FunctionEnd

Section
  Call CheckDirectory
download:
  DetailPrint "Downloading the latest Windows release..."
  nsExec::ExecToStack '"$PLUGINSDIR\ReleaseDownload.exe" download "$PLUGINSDIR\ReleaseSetup.exe"'
  Pop $0
  Pop $1
  ${If} $0 != 0
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Could not download ReshadeDBD.$\r$\n$\r$\n$1" /SD IDCANCEL IDRETRY download
    SetErrorLevel 1
    Abort
  ${EndIf}
  DetailPrint "Installing ReshadeDBD..."
  nsExec::ExecToStack '"$PLUGINSDIR\ReleaseDownload.exe" install "$INSTDIR\." "$PLUGINSDIR\ReleaseSetup.exe"'
  Pop $0
  Pop $1
  ${If} $0 != 0
    MessageBox MB_OK|MB_ICONSTOP "$1" /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
  ${If} $1 != ""
    MessageBox MB_OK|MB_ICONINFORMATION "$1" /SD IDOK
  ${EndIf}
  SetErrorLevel 0
SectionEnd
