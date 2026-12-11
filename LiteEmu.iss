#define MyAppName "LiteEmu"
#define MyAppVersion "1.1.0"
#define MyAppPublisher "Roohu"
#define MyAppExeName "LiteEmu.exe"

[Setup]
AppId={{7B7F3B63-7C4C-4D91-9C21-3D6FBB5A10E4}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\LiteEmu
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
OutputDir=..\installer-out
OutputBaseFilename=LiteEmu-Setup-{#MyAppVersion}-x64
UninstallDisplayIcon={app}\{#MyAppExeName}
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
Uninstallable=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "..\out\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\LiteEmu"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\LiteEmu"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch LiteEmu"; Flags: postinstall nowait skipifsilent

[Code]
function InitializeSetup(): Boolean;
begin
  Result := IsWin64;
  if not Result then
    MsgBox('LiteEmu requires 64-bit Windows.', mbCriticalError, MB_OK);
end;
