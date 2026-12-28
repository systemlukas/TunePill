#define App "TunePill"
#define Exe "TunePill.exe"

[Setup]
AppId={{B1F4A9D3-58C7-4E0A-A6B2-7D93C5E81F24}
AppName={#App}
AppVersion=1.1.1
AppVerName={#App} 1.1.1
DefaultDirName={autopf}\{#App}
DisableProgramGroupPage=yes
; Per user, so no administrator prompt
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\dist
OutputBaseFilename=TunePill-Setup
SetupIconFile=island.ico
UninstallDisplayIcon={app}\{#Exe}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
en.Startup=Start with Windows
de.Startup=Mit Windows starten

[Tasks]
Name: "startup"; Description: "{cm:Startup}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "..\bin\setup\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "NAudio-LICENSE.txt"; DestDir: "{app}"
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"

[Icons]
Name: "{autoprograms}\{#App}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#App}"; Filename: "{app}\{#Exe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TunePill"; ValueData: """{app}\{#Exe}"""; Tasks: startup

[Run]
Filename: "{app}\{#Exe}"; Description: "{cm:LaunchProgram,{#App}}"; Flags: nowait postinstall skipifsilent

[Code]
const RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

procedure StopIsland;
var Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#Exe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopIsland;
  Result := '';
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var Value: String;
begin
  if Step = usUninstall then
  begin
    StopIsland;
    { Only remove autostart if it points at this copy; the tray menu can also create it. }
    if RegQueryStringValue(HKCU, RunKey, 'TunePill', Value) then
      if Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Value)) > 0 then
        RegDeleteValue(HKCU, RunKey, 'TunePill');
  end;
end;
