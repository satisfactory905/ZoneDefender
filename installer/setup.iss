#define MyAppName "ZoneDefender"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "ZoneDefender"
#define ServiceExe "ZoneDefender.Service.exe"
#define UiExe "ZoneDefender.UI.exe"

[Setup]
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
OutputDir=output
OutputBaseFilename=ZoneDefenderSetup
Compression=lzma
SolidCompression=yes
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64
UninstallDisplayIcon={app}\ui\Assets\app.ico

[Dirs]
Name: "{app}\service"
Name: "{app}\ui"

[Icons]
Name: "{group}\ZoneDefender"; Filename: "{app}\ui\{#UiExe}"; Comment: "ZoneDefender Firewall"
Name: "{group}\Uninstall ZoneDefender"; Filename: "{uninstallexe}"

[Files]
; Service
Source: "publish\service\*"; DestDir: "{app}\service"; Flags: recursesubdirs
; UI
Source: "publish\ui\*"; DestDir: "{app}\ui"; Flags: recursesubdirs

[Run]
; Launch UI after install (service is installed in [Code] CurStepChanged for rollback support)
Filename: "{app}\ui\{#UiExe}"; Parameters: "--open-rules-manager"; Flags: nowait postinstall skipifsilent; Description: "Launch ZoneDefender"

[Registry]
; UI auto-start on login
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "ZoneDefender"; ValueData: """{app}\ui\{#UiExe}"""

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if CurStep = ssInstall then
  begin
    // Kill UI and stop service before copying new files, so no EXEs are locked.
    // Errors are intentionally ignored — processes may not be running yet.
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#UiExe}',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec(ExpandConstant('{sys}\sc.exe'), 'stop ZoneDefender',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec(ExpandConstant('{sys}\sc.exe'), 'delete ZoneDefender',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    // Give the SCM a moment to finish removing the service
    Sleep(1000);
  end;

  if CurStep = ssPostInstall then
  begin
    // Install service — abort and rollback if this fails
    if not Exec(ExpandConstant('{sys}\sc.exe'),
      'create ZoneDefender binPath="' + ExpandConstant('{app}') + '\service\{#ServiceExe}" start=auto DisplayName="ZoneDefender Firewall"',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
    begin
      MsgBox('Failed to install ZoneDefender service (error ' + IntToStr(ResultCode) + '). The installation will be rolled back.', mbError, MB_OK);
      Abort();
    end;

    // Grant authenticated users permission to START the service only (RP), not stop it.
    // The non-elevated UI calls ServiceController.Start() on launch and reads status; it stops the
    // service through the pipe (the service stops itself), never via ServiceController.Stop(), so it
    // does not need SERVICE_STOP. STOP, pause, and config rights remain restricted to SYSTEM and Admins.
    // SDDL: SY=SYSTEM full control, BA=Admins full control, IU=interactive users query/interrogate,
    // SU=service-logon users query/interrogate, AU=AuthenticatedUsers START only (RP).
    Exec(ExpandConstant('{sys}\sc.exe'),
      'sdset ZoneDefender "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)(A;;RP;;;AU)"',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

    // Start service — not fatal if this fails (SCM will retry on next boot)
    Exec(ExpandConstant('{sys}\sc.exe'), 'start ZoneDefender',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  MsgResult: Integer;
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    // Kill UI process (may not be running — errors ignored)
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#UiExe}',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

    // Stop service, then wait for the process to fully exit before files are deleted
    Exec(ExpandConstant('{sys}\sc.exe'), 'stop ZoneDefender',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(2000);

    // Mark service for deletion
    Exec(ExpandConstant('{sys}\sc.exe'), 'delete ZoneDefender',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

    // Stop and delete the WinDivert kernel driver service so WinDivert64.sys is
    // released by the kernel before the file-deletion pass runs.
    Exec(ExpandConstant('{sys}\sc.exe'), 'stop WinDivert',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec(ExpandConstant('{sys}\sc.exe'), 'delete WinDivert',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(1000);

    // Offer to delete saved rules and logs
    MsgResult := MsgBox('Delete your saved rules and logs?', mbConfirmation, MB_YESNO);
    if MsgResult = IDYES then
      DelTree(ExpandConstant('{commonappdata}\ZoneDefender'), True, True, True);
  end;

  if CurUninstallStep = usPostUninstall then
  begin
    // Remove startup registry key
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'ZoneDefender');
    // Force-delete the install directory — catches any files that were locked during
    // standard removal (e.g. service executable still winding down)
    DelTree(ExpandConstant('{app}'), True, True, True);
  end;
end;
