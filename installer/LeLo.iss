#ifndef MyAppVersion
  #define MyAppVersion "v0.1"
#endif

#ifndef MyAppNumericVersion
  #define MyAppNumericVersion "0.1.0.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\dist\app"
#endif

#ifndef OutputDir
  #define OutputDir "..\dist\release"
#endif

#ifndef OutputBaseFilename
  #define OutputBaseFilename "LeLo-v0.1-win-x64-setup"
#endif

[Setup]
AppId={{8E7B42A1-9E5C-4B3D-A90F-27C5E8D14F60}
AppName=LeLo
AppVersion={#MyAppVersion}
AppVerName=LeLo {#MyAppVersion}
AppPublisher=tombytee-lab
AppPublisherURL=https://github.com/tombytee-lab/LeLo-Lab
AppSupportURL=https://github.com/tombytee-lab/LeLo-Lab/issues
AppUpdatesURL=https://github.com/tombytee-lab/LeLo-Lab/releases
DefaultDirName={autopf}\LeLo
DefaultGroupName=LeLo
UninstallDisplayName=LeLo {#MyAppVersion}
UninstallDisplayIcon={app}\LeLo.exe
SetupIconFile=..\assets\lelo.ico
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Per-user install by default so silent auto-updates never get blocked by UAC prompts
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#MyAppNumericVersion}
VersionInfoProductVersion={#MyAppNumericVersion}
VersionInfoDescription=LeLo Setup
VersionInfoProductName=LeLo
VersionInfoCompany=tombytee-lab

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\LeLo"; Filename: "{app}\LeLo.exe"
Name: "{group}\Uninstall LeLo"; Filename: "{uninstallexe}"
Name: "{autodesktop}\LeLo"; Filename: "{app}\LeLo.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\LeLo.exe"; Description: "{cm:LaunchProgram,LeLo}"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  MarkerPath: String;
begin
  if CurStep = ssPostInstall then
  begin
    MarkerPath := ExpandConstant('{app}\.lelo-installed');
    SaveStringToFile(MarkerPath, '{#MyAppVersion}', False);
  end;
end;

[UninstallDelete]
Type: files; Name: "{app}\.lelo-installed"
