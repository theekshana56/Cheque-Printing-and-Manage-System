#define AppName "Cheque System"
#define AppVersion "1.0.1"
#define AppExe "Cheque.App.exe"

[Setup]
; Never change this AppId. It is how upgrades recognise the same product.
AppId={{7D2E4B1A-3C5F-4E8A-9B60-1F2A3C4D5E6F}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=C-Range (PVT) LTD
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=..\installer-output
OutputBaseFilename=ChequeSystem-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\src\Cheque.App\Assets\app.ico

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"

[Dirs]
; Shared data folder. Users may read and write here. The uninstaller never touches it.
Name: "{commonappdata}\ChequeSystem"; Permissions: users-modify

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent
; After an update started from inside the program (silent), open the program again
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: WizardSilent
