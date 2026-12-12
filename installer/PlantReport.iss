; PlantReport Windows installer. Use scripts\build-release.ps1 to assemble the inputs.
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #error SourceDir must point to the release staging directory.
#endif
#ifndef WebView2Installer
  #error WebView2Installer must point to the signed architecture-matched Evergreen Standalone Installer.
#endif
#ifndef AppArchitecture
  #define AppArchitecture "x64"
#endif
#define ServiceName "PlantReport"
#define ServiceAccount "NT SERVICE\PlantReport"
#define RuntimeKey "SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"

[Setup]
AppId={{6C1F3A52-9D7E-4C1B-8F7A-2B5E0D4A9C11}
AppName=PlantReport
AppVersion={#AppVersion}
AppPublisher=PlantReport
VersionInfoVersion={#AppVersion}
VersionInfoCompany=PlantReport
VersionInfoDescription=PlantReport Windows Setup
DefaultDirName={autopf}\PlantReport
DefaultGroupName=PlantReport
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
OutputDir=..\artifacts
#if AppArchitecture == "x86"
OutputBaseFilename=PlantReport-Setup-{#AppVersion}-x86
#else
OutputBaseFilename=PlantReport-Setup-{#AppVersion}
#endif
SetupIconFile=..\backend\src\PlantReport.Desktop\Resources\PlantReport.ico
UninstallDisplayIcon={app}\Desktop\PlantReport.exe
Compression=lzma2
SolidCompression=yes
#if AppArchitecture == "x86"
; Do not overwrite an existing 64-bit installation with an x86 candidate.
ArchitecturesAllowed=x86os
#else
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
#endif
PrivilegesRequired=admin
; InitializeSetup enforces the build floor with an actionable message.
MinVersion=10.0
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
SetupLogging=yes

[Tasks]
Name: desktopicon; Description: "Create a desktop shortcut"; Flags: unchecked

[Dirs]
Name: "{commonappdata}\PlantReport"; Permissions: admins-full system-full; Flags: uninsneveruninstall

[Files]
Source: "{#WebView2Installer}"; DestName: "PlantReport-WebView2Runtime.exe"; Flags: dontcopy
Source: "{#SourceDir}\Server\*"; DestDir: "{app}"; Excludes: "appsettings.json"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\Server\appsettings.json"; DestDir: "{app}"; Flags: onlyifdoesntexist uninsneveruninstall
Source: "{#SourceDir}\Desktop\*"; DestDir: "{app}\Desktop"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
Type: files; Name: "{group}\Open PlantReport.url"

[Icons]
Name: "{group}\Open PlantReport"; Filename: "{app}\Desktop\PlantReport.exe"
Name: "{group}\Uninstall PlantReport"; Filename: "{uninstallexe}"
Name: "{commondesktop}\PlantReport"; Filename: "{app}\Desktop\PlantReport.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Desktop\PlantReport.exe"; Description: "Launch PlantReport"; Flags: postinstall nowait skipifsilent runasoriginaluser

[Code]
const
  ServiceRegistry = 'SYSTEM\CurrentControlSet\Services\PlantReport';
  MissingService = 1060;
  Stopped = 1;
  Running = 4;

type
  TServiceStatus = record
    ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode,
      CheckPoint, WaitHint, ProcessId, ServiceFlags: Cardinal;
  end;

var
  RestartPreviousService: Boolean;
  InstallationCommitted: Boolean;

function OpenSCManager(MachineName, DatabaseName: Integer; Access: Cardinal): THandle;
  external 'OpenSCManagerW@advapi32.dll stdcall';
function OpenService(Manager: THandle; Name: String; Access: Cardinal): THandle;
  external 'OpenServiceW@advapi32.dll stdcall';
function QueryServiceStatusEx(Service: THandle; Level: Integer; var Status: TServiceStatus;
  Size: Cardinal; var Required: Cardinal): Boolean;
  external 'QueryServiceStatusEx@advapi32.dll stdcall';
function CloseServiceHandle(Handle: THandle): Boolean;
  external 'CloseServiceHandle@advapi32.dll stdcall';
function GetTickCount64(): Int64;
  external 'GetTickCount64@kernel32.dll stdcall';
function MoveFileEx(ExistingFile, NewFile: String; Flags: Cardinal): Boolean;
  external 'MoveFileExW@kernel32.dll stdcall';

function InitializeSetup(): Boolean;
var
  Version: TWindowsVersion;
  Reason: String;
begin
  GetWindowsVersionEx(Version);
  Result := (Version.Major > 10) or ((Version.Major = 10) and (Version.Build >= 17763));
  if not Result then
  begin
    Reason := Format('PlantReport requires Windows build 17763 or later. This PC reports build %d. Run winver and share the edition and build with your site administrator before changing this PC.', [Version.Build]);
    Log(Reason);
    SuppressibleMsgBox(Reason, mbError, MB_OK, IDOK);
  end;
end;

function ServiceState(): Cardinal;
var
  Manager, Service: THandle;
  Status: TServiceStatus;
  Required, ErrorCode: Cardinal;
begin
  Manager := OpenSCManager(0, 0, 1);
  if Manager = 0 then
    RaiseException('Could not open Windows Service Control Manager.');
  try
    Service := OpenService(Manager, '{#ServiceName}', 4);
    if Service = 0 then begin
      ErrorCode := DLLGetLastError();
      if ErrorCode <> MissingService then
        RaiseException(Format('Could not open the PlantReport service (Windows error %d).', [ErrorCode]));
      Result := 0;
    end else begin
      try
        if not QueryServiceStatusEx(Service, 0, Status, 36, Required) then
          RaiseException('Could not read the PlantReport service status.');
        Result := Status.CurrentState;
      finally
        CloseServiceHandle(Service);
      end;
    end;
  finally
    CloseServiceHandle(Manager);
  end;
end;

function RunSystemTool(FileName, Parameters: String): Integer;
begin
  if not Exec(ExpandConstant('{sys}\' + FileName), Parameters, '', SW_HIDE, ewWaitUntilTerminated, Result) then
    RaiseException('Could not run ' + FileName + '.');
  Log(Format('%s %s returned %d', [FileName, Parameters, Result]));
end;

procedure RequireSuccess(FileName, Parameters, Action: String);
var
  Code: Integer;
begin
  Code := RunSystemTool(FileName, Parameters);
  if Code <> 0 then
    RaiseException(Format('%s failed (Windows exit code %d). Review the setup log and Windows Event Viewer.', [Action, Code]));
end;

procedure StopPlantReport();
var
  State: Cardinal;
  Deadline: Int64;
begin
  State := ServiceState();
  if (State = 0) or (State = Stopped) then
    Exit;
  Deadline := GetTickCount64() + 45000;
  repeat
    if (State <> 3) and (State <> 2) then
      RunSystemTool('sc.exe', 'stop {#ServiceName}');
    Sleep(500);
    State := ServiceState();
    if (State = 0) or (State = Stopped) then
      Exit;
  until GetTickCount64() >= Deadline;
  RaiseException('The PlantReport service did not stop within 45 seconds. Check Windows Services and run setup again.');
end;

function HasRuntime(): Boolean;
var
  Version: String;
begin
  { Setup provisions a machine-wide runtime for all Windows users. }
  Result := RegQueryStringValue(HKLM32, '{#RuntimeKey}', 'pv', Version) and
    (Version <> '') and (Version <> '0.0.0.0');
end;

procedure CheckServiceRegistration();
var
  ImagePath, Account, Expected, Expanded: String;
begin
  if ServiceState() = 0 then
    Exit;
  Expected := ExpandConstant('{app}\PlantReport.Server.exe');
  if not RegQueryStringValue(HKLM, ServiceRegistry, 'ImagePath', ImagePath) then
    RaiseException('Could not read the existing PlantReport service executable path.');
  Expanded := Lowercase(Trim(ImagePath));
  if (CompareText(Expanded, Expected) <> 0) and
     (CompareText(Expanded, '"' + Expected + '"') <> 0) and
     (Pos(Lowercase('"' + Expected + '" '), Expanded) <> 1) then
    RaiseException('The existing PlantReport service uses a different installation directory. Select its original directory to upgrade.');
  if not RegQueryStringValue(HKLM, ServiceRegistry, 'ObjectName', Account) or
     (CompareText(Account, '{#ServiceAccount}') <> 0) then
    RaiseException('The existing PlantReport service uses a custom account. Ask an administrator to review the service identity before continuing.');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  try
    CheckServiceRegistration();
    if not HasRuntime() then begin
      WizardForm.StatusLabel.Caption := 'Installing Microsoft Edge WebView2 Runtime...';
      ExtractTemporaryFile('PlantReport-WebView2Runtime.exe');
      if not Exec(ExpandConstant('{tmp}\PlantReport-WebView2Runtime.exe'), '/silent /install',
          '', SW_HIDE, ewWaitUntilTerminated, Code) then
        RaiseException('Could not start the Microsoft Edge WebView2 Runtime installer.');
      if (Code = 3010) or (Code = 1641) then begin
        NeedsRestart := True;
        Result := 'Restart Windows to complete WebView2 Runtime installation, then run PlantReport Setup again.';
        Exit;
      end;
      if (Code <> 0) or not HasRuntime() then
        RaiseException(Format('WebView2 Runtime installation failed (exit code %d). Ask an administrator to install the Microsoft Evergreen x64 Runtime and retry.', [Code]));
    end;

    if ServiceState() > Stopped then
      RestartPreviousService := True;
    StopPlantReport();
  except
    Result := GetExceptionMessage();
  end;
end;

function LegacyLanEnabled(): Boolean;
var
  Policy, Rules, Rule: Variant;
  Enabled: Boolean;
  Direction, Action: Integer;
begin
  Result := False;
  try
    Policy := CreateOleObject('HNetCfg.FwPolicy2');
    Rules := Policy.Rules;
    Rule := Rules.Item('PlantReport');
    Enabled := Rule.Enabled;
    Direction := Rule.Direction;
    Action := Rule.Action;
    Result := Enabled and (Direction = 1) and (Action = 1);
  except
    { The previous installer only created this rule when its LAN task was selected. }
  end;
end;

procedure MigrateLegacyDefaultListener();
var
  ConfigPath, Hash, Updated: String;
  Config: AnsiString;
begin
  ConfigPath := ExpandConstant('{app}\appsettings.json');
  if not FileExists(ConfigPath) then
    Exit;
  Hash := Lowercase(GetSHA256OfFile(ConfigPath));
  { Exact legacy defaults with LF and CRLF. Treat modified configuration as an explicit deployment choice. }
  if (Hash <> 'b60cb058f9d00efc7d97e4f927ae3c7b6e2df9e2c7c0a4728e7632e51fb6166f') and
     (Hash <> 'd7c4f0b3908151f989144376b72c4543a8344a962ea1313c46f34bb8233de135') then
    Exit;
  if LegacyLanEnabled() then
    Exit;

  if not LoadStringFromFile(ConfigPath, Config) then
    RaiseException('Could not read the legacy PlantReport listener configuration.');
  Updated := Config;
  StringChange(Updated, 'http://*:5080', 'http://localhost:5080');
  if not SaveStringToFile(ConfigPath + '.new', Updated, False) then
    RaiseException('Could not stage the loopback listener configuration.');
  { Keep the old file available for recovery, without putting it in the service configuration search path. }
  if not FileExists(ConfigPath + '.pre-desktop') then begin
    if not FileCopy(ConfigPath, ConfigPath + '.pre-desktop', True) then
      RaiseException('Could not back up the legacy PlantReport listener configuration.');
  end;
  if not MoveFileEx(ConfigPath + '.new', ConfigPath, 1) then
    RaiseException('Could not apply the loopback listener configuration.');
end;

function BackendReady(): Boolean;
var
  Request: Variant;
  Status: Integer;
  Protocol, Reply: String;
begin
  Result := False;
  try
    Request := CreateOleObject('WinHttp.WinHttpRequest.5.1');
    Request.SetProxy(1);
    Request.SetTimeouts(500, 500, 500, 500);
    Request.Open('GET', 'http://127.0.0.1:5080/api/health', False);
    Request.Send();
    Status := Request.Status;
    Protocol := Request.GetResponseHeader('X-PlantReport-Desktop');
    Reply := Request.ResponseText;
    Result := (Status = 200) and (Protocol = '1') and
      (Pos('"status":"ok"', Reply) > 0) and (Pos('"version":"{#AppVersion}"', Reply) > 0);
  except
  end;
end;

procedure StartAndCheckPlantReport();
var
  Deadline: Int64;
begin
  RequireSuccess('sc.exe', 'start {#ServiceName}', 'Starting the PlantReport service');
  Deadline := GetTickCount64() + 35000;
  repeat
    if (ServiceState() = Running) and BackendReady() and (ServiceState() = Running) then
      Exit;
    if ServiceState() = Stopped then
      Break;
    Sleep(500);
  until GetTickCount64() >= Deadline;
  RaiseException('The PlantReport service did not become ready on TCP port 5080. Check the Windows Application event log and ensure port 5080 is available.');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then
    Exit;
  MigrateLegacyDefaultListener();
  if ServiceState() = 0 then begin
    RequireSuccess('sc.exe', 'create {#ServiceName} binPath= "\"' +
      ExpandConstant('{app}\PlantReport.Server.exe') + '\"" start= delayed-auto obj= "{#ServiceAccount}"' +
      ' DisplayName= "PlantReport Reporting Service"', 'Registering the PlantReport service');
  end else begin
    RequireSuccess('sc.exe', 'config {#ServiceName} start= delayed-auto', 'Configuring PlantReport automatic startup');
  end;
  RequireSuccess('sc.exe', 'description {#ServiceName} "Reporting for Beijer Data Collector databases (read-only)."',
    'Setting the PlantReport service description');
  RequireSuccess('sc.exe', 'failure {#ServiceName} reset= 86400 actions= restart/10000/restart/30000/restart/60000',
    'Configuring PlantReport service recovery');
  RequireSuccess('icacls.exe', '"' + ExpandConstant('{commonappdata}\PlantReport') +
    '" /grant:r "{#ServiceAccount}:(OI)(CI)M"', 'Setting PlantReport data permissions');
  StartAndCheckPlantReport();
  InstallationCommitted := True;
end;

procedure DeinitializeSetup();
begin
  if RestartPreviousService and not InstallationCommitted then
    if ServiceState() = Stopped then
      RunSystemTool('sc.exe', 'start {#ServiceName}');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then begin
    CheckServiceRegistration();
    StopPlantReport();
    if ServiceState() <> 0 then
      RequireSuccess('sc.exe', 'delete {#ServiceName}', 'Removing the PlantReport service');
    if LegacyLanEnabled() then
      RunSystemTool('netsh.exe', 'advfirewall firewall delete rule name="PlantReport"');
  end;
end;
