; The desktop app's installer for Windows, compiled by Inno Setup through build/package.py, which gives it Version, Source
; (the published app), Output and Name. It installs for the user alone, so it asks for no administrator.
[Setup]
AppId={{6E0B3C7E-5C0E-4F0B-9C57-2C1D3B0F6A41}
AppName=Naqel
AppVersion={#Version}
AppVerName=Naqel {#Version}
AppPublisher=Proless
AppPublisherURL=https://github.com/Proless/Naqel
AppSupportURL=https://github.com/Proless/Naqel/issues
DefaultDirName={autopf}\Naqel
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#Output}
OutputBaseFilename={#Name}
SetupIconFile=naqel.ico
UninstallDisplayIcon={app}\Naqel.exe
LicenseFile=..\..\LICENSE.md
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; Naqel stays in the tray when its window closes, so it's ended to replace its files; its transfers go on after
CloseApplications=force
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[InstallDelete]
; What another version left, such as its plugins' packages, which carry its version in their names
Type: filesandordirs; Name: "{app}\plugins"
Type: filesandordirs; Name: "{app}\wwwroot"
Type: files; Name: "{app}\*.dll"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Naqel"; Filename: "{app}\Naqel.exe"; AppUserModelID: "Naqel.Desktop"
Name: "{autodesktop}\Naqel"; Filename: "{app}\Naqel.exe"; AppUserModelID: "Naqel.Desktop"; Tasks: desktopicon

[Run]
Filename: "{app}\Naqel.exe"; Description: "{cm:LaunchProgram,Naqel}"; Flags: nowait postinstall skipifsilent

[Code]
procedure EndNaqel;
var
  Code: Integer;
  Path: String;
begin
  Path := ExpandConstant('{app}\Naqel.exe');
  StringChangeEx(Path, '''', '''''', True);
  // Only the one installed here, not another copy that runs from elsewhere
  Exec('powershell.exe', '-NoProfile -Command "Get-Process Naqel -ErrorAction SilentlyContinue | Where-Object Path -eq ''' + Path + ''' | Stop-Process -Force"', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

// What Naqel registered for the user while it was installed, but only where it's this Naqel's
procedure Forget(Key, ValueName: String; WholeKey: String);
var
  Command: String;
begin
  if RegQueryStringValue(HKCU, Key, ValueName, Command) and (Pos(Lowercase(ExpandConstant('{app}\Naqel.exe')), Lowercase(Command)) > 0) then
    if WholeKey <> '' then
      RegDeleteKeyIncludingSubkeys(HKCU, WholeKey)
    else
      RegDeleteValue(HKCU, Key, ValueName);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Owner: String;
begin
  if Step = usUninstall then
  begin
    EndNaqel;
    Forget('Software\Microsoft\Windows\CurrentVersion\Run', 'Naqel', '');
    Forget('Software\Classes\magnet\shell\open\command', '', 'Software\Classes\magnet');
    Forget('Software\Classes\Naqel.Torrent\shell\open\command', '', 'Software\Classes\Naqel.Torrent');
    if RegQueryStringValue(HKCU, 'Software\Classes\.torrent', '', Owner) and (Owner = 'Naqel.Torrent') and not RegKeyExists(HKCU, 'Software\Classes\Naqel.Torrent') then
      RegDeleteValue(HKCU, 'Software\Classes\.torrent', '');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\AppUserModelId\Naqel.Desktop');
  end;
end;
