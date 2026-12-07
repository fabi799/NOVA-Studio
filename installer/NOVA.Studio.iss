; NOVA Studio 5.0 — Portable Inno Setup Script (zero hardcoded personal paths)
; Note: Installer is currently unsigned (no commercial code-signing certificate).
; Upgrades preserve user profiles and configuration in %LocalAppData%\NOVA Studio.
#define MyAppName "NOVA Studio"
#ifndef MyAppVersion
  #define MyAppVersion "5.0.0"
#endif
#define MyAppPublisher "NOVA Studio"
#define MyAppExeName "NOVA.Studio.exe"
#define PublishDir "..\publish\win-x64"

[Setup]
AppId={{7E8C9F3A-2B4D-4A5E-9F1B-3C6D8E0A5B2C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=licenses\COMPONENTES.md
OutputDir=output
OutputBaseFilename=NOVA-Studio-Setup
SetupIconFile=..\src\NOVA.Studio\nova.ico
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
CloseApplications=yes
RestartApplications=no
WizardStyle=modern

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "Iniciar NOVA Studio automáticamente con Windows (tarea elevada)"; GroupDescription: "Arranque:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "installed.marker"; DestDir: "{app}"; Flags: ignoreversion
Source: "licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "prerequisites\*"; DestDir: "{app}\prerequisites"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--install-config --auto --hidden --restore"; Tasks: autostart; Flags: runhidden waituntilterminated
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runascurrentuser shellexec

[UninstallRun]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--unregister-task"; Flags: runhidden waituntilterminated; RunOnceId: "UnregisterNovaTask"

[Registry]
; Clean any stale portable HKCU Run autostart entry for NOVA Studio only (prevents duplicate launch alongside Scheduled Task)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "NOVA Studio"; Flags: deletevalue uninsdeletevalue
