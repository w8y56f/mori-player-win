[Setup]
AppId={#Profile}
AppName={#ProductName}
AppVersion={#ReleaseVersion}
VersionInfoVersion={#ReleaseVersion}
DefaultDirName={localappdata}\Programs\{#Profile}
DefaultGroupName={#ProductName}
OutputDir={#ArtifactPath}
OutputBaseFilename={#Profile}-Windows-x64-{#ReleaseVersion}-Setup
SetupIconFile=..\Assets\Mori.ico
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
CloseApplications=yes
RestartApplications=no
AppMutex={#Profile}.Running
Compression=lzma2/fast
SolidCompression=yes
UninstallDisplayIcon={app}\MoriPlayer.exe
UsePreviousAppDir=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#PublishPath}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#ProductName}"; Filename: "{app}\MoriPlayer.exe"

[Registry]
Root: HKCU; Subkey: "Software\{#Profile}\Installer"; ValueType: string; ValueName: "InstallPath"; ValueData: "{app}"; Flags: uninsdeletekey

[Run]
Filename: "{app}\MoriPlayer.exe"; Flags: nowait; Check: IsPlayerUpdate
Filename: "{app}\MoriPlayer.exe"; Description: "{cm:LaunchProgram,{#ProductName}}"; Flags: nowait postinstall skipifsilent; Check: IsManualSetup

[CustomMessages]
english.PlayerStillRunning=Close all Mori Player windows and tray instances, then try the update again. The setup log is saved in %%TEMP%%.
english.PlayerVersionMismatch=An older installation of this Mori Player edition could not be found.

[Code]
function IsPlayerUpdate: Boolean;
var
  Index: Integer;
begin
  Result := True;
  for Index := 1 to ParamCount do
    if CompareText(ParamStr(Index), '/MORIUPDATE') = 0 then
      exit;
  Result := False;
end;

function IsManualSetup: Boolean;
begin
  Result := not IsPlayerUpdate;
end;

function InitializeSetup: Boolean;
var
  InstallPath, ExistingVersion: String;
  Installed, Incoming: Int64;
  Attempt: Integer;
begin
  Result := True;
  if not IsPlayerUpdate then
    exit;

  Result := False;
  if not RegQueryStringValue(HKCU, 'Software\{#Profile}\Installer', 'InstallPath', InstallPath)
    or not GetVersionNumbersString(AddBackslash(InstallPath) + 'MoriPlayer.exe', ExistingVersion)
    or not StrToVersion(ExistingVersion, Installed)
    or not StrToVersion('{#ReleaseVersion}.0', Incoming)
    or (ComparePackedVersion(Incoming, Installed) <= 0) then
  begin
    Log('Update refused because the installed version could not be upgraded.');
    MsgBox(CustomMessage('PlayerVersionMismatch'), mbError, MB_OK);
    exit;
  end;

  for Attempt := 1 to 100 do
  begin
    if not CheckForMutexes('{#Profile}.Running') then
    begin
      Result := True;
      exit;
    end;
    Sleep(100);
  end;
  Log('Update refused because one or more player processes are still running.');
  MsgBox(CustomMessage('PlayerStillRunning'), mbError, MB_OK);
end;
