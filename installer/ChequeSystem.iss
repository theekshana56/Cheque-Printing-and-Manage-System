#define AppName "Cheque System"
#define AppVersion "1.3.29"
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
Source: "..\publish\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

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
; If this PC shares its data (main PC), start the server again after the update and wait until it really runs
; (sharing stays on after every update). Harmless on other PCs.
Filename: "{sys}\sc.exe"; Parameters: "start ChequeSystemServer"; Flags: runhidden; AfterInstall: WaitForServer
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent runasoriginaluser
; After an update started from inside the program (silent), open the program again.
; Not after the main PC's automatic update (/AUTO=1): nobody is sitting at it, and it runs as the system account.
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: WizardSilent and not AutoUpdate

[UninstallRun]
; Removing the program also stops sharing. The data in C:\ProgramData\ChequeSystem is never touched.
Filename: "{sys}\sc.exe"; Parameters: "stop ChequeSystemServer"; Flags: runhidden; RunOnceId: "StopServer"
Filename: "{sys}\sc.exe"; Parameters: "delete ChequeSystemServer"; Flags: runhidden; RunOnceId: "DeleteServer"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Cheque System Server"""; Flags: runhidden; RunOnceId: "DeleteFirewallRule"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""Cheque System Updater"" /F"; Flags: runhidden; RunOnceId: "DeleteUpdaterTask"

[UninstallDelete]
; Downloaded updates of the main PC's automatic update
Type: filesandordirs; Name: "{app}\updates"

[Code]
// Before files are replaced: stop the server so its files are not in use (only on a main PC that shares).
// "sc stop" only asks the service to stop, so wait until it really has (up to 30 seconds), and close it if it
// hangs: otherwise the old server could keep running after the update and the other PCs would see the old version.
function ServerRunning(): Boolean;
var
  ResultCode: Integer;
begin
  // findstr finds RUNNING or STOP_PENDING in the service state: exit code 0 means it is still running
  Exec(ExpandConstant('{cmd}'), '/C sc query ChequeSystemServer | findstr /I "RUNNING STOP_PENDING"', '', SW_HIDE,
       ewWaitUntilTerminated, ResultCode);
  Result := ResultCode = 0;
end;

// Started by the main PC's automatic update ("Cheque System Updater")
function AutoUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:auto|0}') = '1';
end;

// While this file exists, the updater task does not start the server (the installer does it at the end)
function InstallingFile(): String;
begin
  Result := ExpandConstant('{commonappdata}\ChequeSystem\installing.txt');
end;

function ServiceExists(): Boolean;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\sc.exe'), 'query ChequeSystemServer', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := ResultCode <> 1060;
end;

function ServerUp(): Boolean;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{cmd}'), '/C sc query ChequeSystemServer | findstr /I "RUNNING"', '', SW_HIDE,
       ewWaitUntilTerminated, ResultCode);
  Result := ResultCode = 0;
end;

// After the update: the server must really be running again. Asks Windows to start it every 10 seconds, up to 1 minute.
procedure WaitForServer();
var
  ResultCode, Waited: Integer;
begin
  Waited := 0;
  while ServiceExists() and (not ServerUp()) and (Waited < 60000) do
  begin
    Sleep(2000);
    Waited := Waited + 2000;
    if (Waited mod 10000) = 0 then
      Exec(ExpandConstant('{sys}\sc.exe'), 'start ChequeSystemServer', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
  DeleteFile(InstallingFile());
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode, Waited: Integer;
begin
  SaveStringToFile(InstallingFile(), GetDateTimeString('yyyy-mm-dd hh:nn:ss', '-', ':'), False);
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop ChequeSystemServer', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Waited := 0;
  while ServerRunning() and (Waited < 30000) do
  begin
    Sleep(1000);
    Waited := Waited + 1000;
  end;
  // Still there: close it, so its files can be replaced
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM ChequeServer.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1000);
  Result := '';
end;
