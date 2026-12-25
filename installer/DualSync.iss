#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef PublishDir
  #define PublishDir SourcePath + "..\artifacts\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir SourcePath + "..\artifacts\installer"
#endif

[Setup]
AppId={{F7D6F4B1-16A4-46E0-91B5-59D5378F3D46}
AppName=DualSync
AppVersion={#AppVersion}
AppPublisher=DualSync
DefaultDirName={autopf}\DualSync
DefaultGroupName=DualSync
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
UninstallDisplayIcon={app}\DualSync.App.exe
SetupIconFile={#SourcePath}..\src\DualSync.App\Assets\DualSync.ico
OutputDir={#OutputDir}
OutputBaseFilename=DualSync-Setup-{#AppVersion}-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
Uninstallable=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\DualSync"; Filename: "{app}\DualSync.App.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\DualSync"; Filename: "{app}\DualSync.App.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\DualSync.App.exe"; Description: "Launch DualSync"; Flags: nowait postinstall skipifsilent

[Code]
function HasDotNetDesktopRuntime10: Boolean;
var
  Versions: TArrayOfString;
  Index: Integer;
begin
  Result := False;
  if not RegGetValueNames(
    HKLM32,
    'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App',
    Versions) then
    exit;

  for Index := 0 to GetArrayLength(Versions) - 1 do
    if (Copy(Versions[Index], 1, 5) = '10.0.') and (Pos('-', Versions[Index]) = 0) then
    begin
      Result := True;
      exit;
    end;
end;

function InitializeSetup: Boolean;
begin
  Result := HasDotNetDesktopRuntime10;
  if not Result then
    MsgBox(
      'DualSync requires the 64-bit .NET Desktop Runtime 10.0. Install that runtime, then run this installer again.',
      mbError,
      MB_OK);
end;
