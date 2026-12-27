#define AppName "Lingua Engine"
#define AppVersion "0.3.2"
[Setup]
AppId={{36BCE3C7-AAEE-4C49-AA44-4DAD405232D3}
AppName={#AppName}
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\Lingua Engine
DefaultGroupName=Lingua Engine
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=dist
OutputBaseFilename=Lingua-Engine-Setup-v0.3.2
SetupIconFile=assets\lingua.ico
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\Lingua.exe
[Files]
Source: "portable\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\Lingua Engine"; Filename: "{app}\Lingua.exe"
Name: "{userdesktop}\Lingua Engine"; Filename: "{app}\Lingua.exe"; Tasks: desktopicon
[Tasks]
Name: "desktopicon"; Description: "Masaustu kisayolu"; Flags: unchecked
[Run]
Filename: "{app}\Lingua.exe"; Description: "Lingua Engine"; Flags: nowait postinstall skipifsilent
