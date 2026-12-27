#ifndef AppVersion
  #error Build using Build-Installer.ps1 to supply AppVersion
#endif
#ifndef PublishDir
  #error Build using Build-Installer.ps1 to supply PublishDir
#endif
#ifndef OutputDir
  #define OutputDir SourcePath + "..\artifacts\installer"
#endif

[Setup]
AppId={{F7D6F4B1-16A4-46E0-91B5-59D5378F3D46}
AppName=DualSync
AppVersion={#AppVersion}
AppPublisher=DualSync
AppPublisherURL=https://github.com/arunxdev-007/DualSync
AppSupportURL=https://github.com/arunxdev-007/DualSync/issues
AppUpdatesURL=https://github.com/arunxdev-007/DualSync/releases
VersionInfoVersion={#AppVersion}.0
VersionInfoDescription=DualSync Setup
DefaultDirName={localappdata}\Programs\DualSync
DisableDirPage=yes
DefaultGroupName=DualSync
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
RestartApplications=no
UninstallDisplayIcon={app}\DualSync.App.exe
SetupIconFile={#SourcePath}..\src\DualSync.App\Assets\DualSync.ico
OutputDir={#OutputDir}
#ifdef SignBuild
OutputBaseFilename=DualSync-Setup-{#AppVersion}-win-x64
SignTool=DualSyncAuthenticode
SignedUninstaller=yes
#else
OutputBaseFilename=DualSync-Setup-{#AppVersion}-win-x64-unsigned-preview
AppVerName=DualSync {#AppVersion} (unsigned preview)
#endif
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
Uninstallable=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\DualSync"; Filename: "{app}\DualSync.App.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\DualSync"; Filename: "{app}\DualSync.App.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\DualSync.App.exe"; Flags: nowait; Check: IsAppUpdate
Filename: "{app}\DualSync.App.exe"; Description: "Launch DualSync"; Flags: nowait postinstall skipifsilent

[Code]
function IsAppUpdate: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:DUALSYNCUPDATE|0}') = '1');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  RunKey, Command: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RunKey := 'Software\Microsoft\Windows\CurrentVersion\Run';
    if RegQueryStringValue(HKCU, RunKey, 'DualSync', Command) then
      if CompareText(Command, '"' + ExpandConstant('{app}\DualSync.App.exe') + '"') = 0 then
        RegDeleteValue(HKCU, RunKey, 'DualSync');
  end;
end;
