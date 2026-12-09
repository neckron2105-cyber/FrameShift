; FrameShift per-user Windows Installer (Inno Setup 6)
; Installs cleanly into %LocalAppData%\Programs\FrameShift with Start Menu shortcut and Add/Remove Programs uninstaller.

#ifndef MyAppVersion
  #define MyAppVersion "1.0.1"
#endif
#ifndef AppSourceDir
  #define AppSourceDir "..\dist\app"
#endif
#ifndef OutputDir
  #define OutputDir "..\release-artifacts"
#endif
#ifndef OutputBaseName
  #define OutputBaseName "FrameShift-Setup-v" + MyAppVersion + "-win-x64"
#endif

[Setup]
AppId={{8D6B4F72-3C9E-4A4E-B712-9F5C24A8E103}
AppName=FrameShift
AppVersion={#MyAppVersion}
AppVerName=FrameShift {#MyAppVersion}
AppPublisher=neckron2105-cyber
AppPublisherURL=https://github.com/neckron2105-cyber/FrameShift
AppSupportURL=https://github.com/neckron2105-cyber/FrameShift/issues
AppUpdatesURL=https://github.com/neckron2105-cyber/FrameShift/releases
DefaultDirName={localappdata}\Programs\FrameShift
DefaultGroupName=FrameShift
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseName}
SetupIconFile=..\src\MonitorFlow.App\Assets\FrameShift.ico
UninstallDisplayIcon={app}\FrameShift.exe
UninstallDisplayName=FrameShift
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=force
CloseApplicationsFilter=FrameShift.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#AppSourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\FrameShift"; Filename: "{app}\FrameShift.exe"
Name: "{autodesktop}\FrameShift"; Filename: "{app}\FrameShift.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\FrameShift.exe"; Description: "{cm:LaunchProgram,FrameShift}"; Flags: nowait postinstall skipifsilent

[Code]
procedure StopRunningFrameShift();
var
  ResultCode: Integer;
begin
  // FrameShift minimizes to the system tray on WM_CLOSE, so terminate running instances cleanly
  // before overwriting binaries during install/upgrade or removing files during uninstall.
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM FrameShift.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(400);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningFrameShift();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningFrameShift();
  Result := True;
end;
