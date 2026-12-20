#define MyAppName "t'Custos"
#define MyAppVersion "0.1.1"
#define MyAppPublisher "t'Custos"
#define MyAppExeName "t'Custos.exe"

[Setup]
AppId={{B149E7D6-8D45-4C8D-98B2-7048EE092AC1}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\t'Custos
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts
OutputBaseFilename=t'Custos-Setup
SetupIconFile=..\src\SwiftCoreStudio\Assets\tcustos.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
SetupLogging=yes
CloseApplications=yes
RestartIfNeededByRun=no
VersionInfoVersion=0.1.1.0
VersionInfoProductName={#MyAppName}
VersionInfoDescription=t'Custos - Swift code analysis and quality workspace
UsePreviousAppDir=no

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Masaüstü kısayolu oluştur"; GroupDescription: "Ek seçenekler:"; Flags: unchecked

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{#MyAppName} uygulamasını başlat"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Preserve migrated user projects and reports under %LOCALAPPDATA%\t'Custos.
Type: filesandordirs; Name: "{app}"
