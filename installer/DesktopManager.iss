; Build prerequisite:
; 1) Run: powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1 -Runtime x64 -SelfContained
; 2) Open this file in Inno Setup and click Compile.

#define MyAppName "HueDesk"
#define MyAppVersion "0.1.0"
#define MyAppPublisher "HueDesk Contributors"
#define MyAppExeName "HueDesk.exe"
#define MyAppOutputDir "..\dist\win-x64"

[Setup]
AppId={{E5D8A3C5-672D-42AA-92BD-C227FC96A6AD}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
OutputDir=.
OutputBaseFilename=HueDesk-Setup
Compression=lzma
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked

[Files]
Source: "{#MyAppOutputDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent
