; Inno Setup script for Satellite Wallpaper (per-user install, no admin rights needed).
; Build: ISCC.exe /DAppVersion=1.0.0 /DSourceDir=..\app /DOutDir=..\dist SatWallpaper.iss
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\app"
#endif
#ifndef OutDir
  #define OutDir "..\dist"
#endif

[Setup]
AppId={{3CAA3768-8831-490E-8F54-22F85A7FE525}
AppName=Satellite Wallpaper
AppVersion={#AppVersion}
AppVerName=Satellite Wallpaper {#AppVersion}
AppPublisher=dwbbk
AppPublisherURL=https://github.com/dwbbk/sat-wallpaper
AppSupportURL=https://github.com/dwbbk/sat-wallpaper/issues
AppUpdatesURL=https://github.com/dwbbk/sat-wallpaper/releases
AppComments=Tapeta z losowym zdjęciem satelitarnym Ziemi
DefaultDirName={localappdata}\SatWallpaper
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir={#OutDir}
OutputBaseFilename=SatWallpaper-Setup
SetupIconFile={#SourceDir}\globe.ico
UninstallDisplayIcon={app}\globe.ico
UninstallDisplayName=Satellite Wallpaper (tapeta satelitarna)
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
VersionInfoVersion={#AppVersion}
VersionInfoCompany=dwbbk
VersionInfoDescription=Satellite Wallpaper - instalator
CloseApplications=no
RestartApplications=no
UsePreviousTasks=yes
SetupLogging=yes

[Languages]
Name: "pl"; MessagesFile: "compiler:Languages\Polish.isl"

[Tasks]
Name: "desktopicon"; Description: "Dodaj skróty na pulpicie"; GroupDescription: "Skróty:"
Name: "autostart"; Description: "Uruchamiaj tapetę razem z Windows (autostart)"; GroupDescription: "Skróty:"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; first install only: the user's own config.json is never overwritten
Source: "{#SourceDir}\config.default.json"; DestDir: "{app}"; DestName: "config.json"; Flags: onlyifdoesntexist uninsneveruninstall
Source: "stop_app.ps1"; Flags: dontcopy

[InstallDelete]
; leftovers of the pre-installer development builds
Type: files; Name: "{app}\install.ps1"
Type: files; Name: "{app}\update4.ps1"
Type: files; Name: "{app}\update5.ps1"
Type: files; Name: "{app}\update6.ps1"
Type: files; Name: "{app}\update7.ps1"
Type: files; Name: "{app}\update8.ps1"
Type: files; Name: "{app}\update9.ps1"
Type: files; Name: "{app}\update10.ps1"
Type: files; Name: "{app}\rotator.ps1.bak"

[Icons]
Name: "{autoprograms}\Satellite Wallpaper Toggle"; Filename: "{sys}\wscript.exe"; Parameters: """{app}\launcher.vbs"" toggle"; WorkingDir: "{app}"; IconFilename: "{app}\globe.ico"; Comment: "Toggle: black wallpaper <-> random satellite wallpaper"
Name: "{autoprograms}\Panel tapety satelitarnej"; Filename: "{sys}\wscript.exe"; Parameters: """{app}\launcher.vbs"" panel"; WorkingDir: "{app}"; IconFilename: "{app}\globe.ico"; Comment: "Panel sterowania tapetą satelitarną"
Name: "{autodesktop}\Satellite Wallpaper Toggle"; Filename: "{sys}\wscript.exe"; Parameters: """{app}\launcher.vbs"" toggle"; WorkingDir: "{app}"; IconFilename: "{app}\globe.ico"; Comment: "Toggle: black wallpaper <-> random satellite wallpaper"; Tasks: desktopicon
Name: "{autodesktop}\Panel tapety satelitarnej"; Filename: "{sys}\wscript.exe"; Parameters: """{app}\launcher.vbs"" panel"; WorkingDir: "{app}"; IconFilename: "{app}\globe.ico"; Comment: "Panel sterowania tapetą satelitarną"; Tasks: desktopicon
Name: "{userstartup}\Satellite Wallpaper Autostart"; Filename: "{sys}\wscript.exe"; Parameters: """{app}\launcher.vbs"" boot"; WorkingDir: "{app}"; IconFilename: "{app}\globe.ico"; Comment: "Restore last wallpaper mode at login"; Tasks: autostart

[Run]
Filename: "{sys}\wscript.exe"; Parameters: """{app}\launcher.vbs"" boot"; WorkingDir: "{app}"; Flags: nowait
Filename: "{sys}\wscript.exe"; Parameters: """{app}\launcher.vbs"" panel"; WorkingDir: "{app}"; Description: "Otwórz panel sterowania"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
procedure StopApp;
var
  rc: Integer;
begin
  ExtractTemporaryFile('stop_app.ps1');
  Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + ExpandConstant('{tmp}\stop_app.ps1') + '"', '', SW_HIDE, ewWaitUntilTerminated, rc);
end;

procedure SaveOriginalWallpaper;
var
  f, wp, st, tl: String;
begin
  f := ExpandConstant('{app}\orig.txt');
  if FileExists(f) then exit;
  wp := ''; st := ''; tl := '';
  RegQueryStringValue(HKEY_CURRENT_USER, 'Control Panel\Desktop', 'Wallpaper', wp);
  RegQueryStringValue(HKEY_CURRENT_USER, 'Control Panel\Desktop', 'WallpaperStyle', st);
  RegQueryStringValue(HKEY_CURRENT_USER, 'Control Panel\Desktop', 'TileWallpaper', tl);
  ForceDirectories(ExpandConstant('{app}'));
  SaveStringToFile(f, wp + #13#10 + st + #13#10 + tl + #13#10, False);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    StopApp;
    SaveOriginalWallpaper;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  rc: Integer;
begin
  if CurUninstallStep = usUninstall then
    Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + ExpandConstant('{app}\uninstall.ps1') + '" -FromInstaller', '', SW_HIDE, ewWaitUntilTerminated, rc);
end;
