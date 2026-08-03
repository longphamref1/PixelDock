; Inno Setup script for PixelDock.
; Packages the self-contained single-file publish output into a Setup.exe
; with Start Menu / Desktop shortcuts and a standard Windows uninstaller.
;
; Prereq: run publish.ps1 first so .\publish\PixelDock.exe exists and is current.
; Build:  "C:\Users\Vinmade\AppData\Local\Programs\Inno Setup 6\ISCC.exe" installer.iss

#define MyAppName "PixelDock"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "longphamref1"
#define MyAppURL "https://github.com/longphamref1/PixelDock"
#define MyAppExeName "PixelDock.exe"

[Setup]
AppId={{B6C1F3D2-7A4E-4C1B-9F2A-4D8E5C6A9B10}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#MyAppExeName}
SetupIconFile=PixelDock\AppIcon.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
OutputDir=installer-output
OutputBaseFilename=PixelDock-Setup-{#MyAppVersion}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "publish\PixelDock.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
