; Monolith Installer (Inno Setup 7)
; Bauen: ISCC.exe installer\Monolith.iss  (vorher: dotnet publish ... -o out\app, siehe README)
; Installiert nur fuer den aktuellen Benutzer, ohne Adminrechte. Persoenliche Daten (Profile, Einstellungen)
; legt Monolith erst beim ersten Start unter %APPDATA%\Monolith an - im Installer ist nichts davon.

#define AppName "Monolith"
#define AppVersion "1.2.0"

[Setup]
AppId={{C27B9F10-6E54-4D83-A1B7-0F92D3E85A46}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\out\installer
OutputBaseFilename=Monolith-Setup-{#AppVersion}
SetupIconFile=..\Monolith.ico
UninstallDisplayIcon={app}\Monolith.exe
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
CloseApplications=yes

[Languages]
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
german.AutoStart=Monolith beim Anmelden bei Windows starten (wie eine Konsole)
english.AutoStart=Start Monolith when signing in to Windows (like a console)

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart"; Description: "{cm:AutoStart}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\out\app\Monolith.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\Monolith.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\Monolith.exe"; Tasks: desktopicon

[Registry]
; Autostart (dieselbe Stelle, die auch Monoliths eigene Einstellung "Mit Windows starten" nutzt)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Monolith"; ValueData: """{app}\Monolith.exe"""; Tasks: autostart

[Run]
Filename: "{app}\Monolith.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
// Nach dem Deinstallieren fragen, ob auch Profile, Einstellungen und Anmeldungen geloescht werden sollen.
// Screenshots und Clips in "Bilder\Monolith" bleiben immer erhalten.
procedure CurUninstallStepChanged2(CurUninstallStep: TUninstallStep);
var
  Msg: string;
begin
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) then
  begin
    if ActiveLanguage = 'german' then
      Msg := 'Sollen auch alle Monolith-Daten gelöscht werden (Profile, Einstellungen, Erfolge, Anmeldungen im Monolith-Browser)?' + #13#10#13#10 + 'Screenshots und Clips in "Bilder\Monolith" bleiben erhalten.'
    else
      Msg := 'Also delete all Monolith data (profiles, settings, achievements, sign-ins in the Monolith browser)?' + #13#10#13#10 + 'Screenshots and clips in "Pictures\Monolith" are kept.';
    if MsgBox(Msg, mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      DelTree(ExpandConstant('{userappdata}\Monolith'), True, True, True);
      DelTree(ExpandConstant('{localappdata}\Monolith'), True, True, True);
    end;
  end;
end;

// Beim Deinstallieren den Autostart nur entfernen, wenn er auf genau diese Installation zeigt
// (auch wenn er spaeter in Monolith selbst eingeschaltet wurde). Andere Monolith-Kopien bleiben unberuehrt.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Value: string;
begin
  if CurUninstallStep = usUninstall then
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Monolith', Value) then
      if Pos(Lowercase(ExpandConstant('{app}')), Lowercase(Value)) > 0 then
        RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Monolith');
  CurUninstallStepChanged2(CurUninstallStep);
end;
