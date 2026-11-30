#define AppName "Cheque System"
#define AppVersion "1.3.2"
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
; Company files (.chq) open the program when double-clicked
ChangesAssociations=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"

[Dirs]
; Shared data folder. Users may read and write here. The uninstaller never touches it.
Name: "{commonappdata}\ChequeSystem"; Permissions: users-modify
; Where company files are kept by default. Every Windows user of the PC may work in it (the database also
; needs to create its helper files -wal and -shm here). The uninstaller never touches it.
Name: "{sd}\Cheque System"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{sd}\Cheque System\Company Files"; Permissions: users-modify; Flags: uninsneveruninstall

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
; Double-clicking a company file (C-Range.chq) opens it in the Cheque System, like a QuickBooks .QBW file
Root: HKA; Subkey: "Software\Classes\.chq"; ValueType: string; ValueName: ""; ValueData: "ChequeSystem.Company"; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\ChequeSystem.Company"; ValueType: string; ValueName: ""; ValueData: "Cheque System company"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\ChequeSystem.Company\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"
Root: HKA; Subkey: "Software\Classes\ChequeSystem.Company\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; On a main PC that shares its data: run the server under its own Windows account (not SYSTEM) and make sure the
; database, key files and backups cannot be copied over the network. Does nothing on other PCs.
Filename: "{app}\server\ChequeServer.exe"; Parameters: "--prepare-service"; Flags: runhidden skipifdoesntexist
; If this PC shares its data (main PC), start the server again after the update. Harmless on other PCs.
Filename: "{sys}\sc.exe"; Parameters: "start ChequeSystemServer"; Flags: runhidden
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent runasoriginaluser
; After an update started from inside the program (silent), open the program again
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: WizardSilent

[UninstallRun]
; Removing the program also stops sharing. The data in C:\ProgramData\ChequeSystem is never touched.
Filename: "{sys}\sc.exe"; Parameters: "stop ChequeSystemServer"; Flags: runhidden; RunOnceId: "StopServer"
Filename: "{sys}\sc.exe"; Parameters: "delete ChequeSystemServer"; Flags: runhidden; RunOnceId: "DeleteServer"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Cheque System Server"""; Flags: runhidden; RunOnceId: "DeleteFirewallRule"

[Code]
// Before files are replaced: stop the server so its files are not in use (only on a main PC that shares)
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop ChequeSystemServer', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if ResultCode = 0 then Sleep(3000);
  Result := '';
end;
