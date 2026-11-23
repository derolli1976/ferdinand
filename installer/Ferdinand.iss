; Installer für Ferdinand – E-Rechnungen (ZUGFeRD) für kleine Firmengruppen (Inno Setup 6).
;
; Installationsmodus (Dialog beim Start, Standard „Nur für mich“):
;   - Nur für mich:      ohne Administratorrechte nach %LOCALAPPDATA%\Programs\Ferdinand, Startmenü des Benutzers.
;   - Für alle Benutzer: mit Administratorrechten nach C:\Program Files\Ferdinand, Startmenü aller Benutzer.
;     Eine ferdinand.settings.json neben Ferdinand.exe gilt dann für alle Benutzer (AppSettings liest zuerst den
;     Programmordner, dann %ProgramData%\Ferdinand, dann %APPDATA%\Ferdinand; jeweils auch die alten Orte bis 0.2.0).
; Der Zielordner ist in beiden Modi änderbar. Auf der Kommandozeile: /CURRENTUSER bzw. /ALLUSERS.
;
; Update: gleiche AppId wie E-Rechnung 0.1.0. Ist bereits eine Version installiert, übernimmt Setup deren Modus und
; Ordner (UsePreviousPrivileges, UsePreviousAppDir; Moduswahl und Zielordner entfallen) und zeigt vorab eine Seite
; „Update“ mit Pfad und Version der gefundenen Installation(en) – siehe [Code]. Ein Update von 0.1.0 bleibt also in
; %LOCALAPPDATA%\Programs\E-Rechnung. Die alte ERechnung.exe und die Verknüpfungen „E-Rechnung“ werden entfernt
; (die Namen „ERechnung“ in [InstallDelete] sind bewusst die alten).
; Datenbank, Ablage und Einstellungen (%APPDATA%\Ferdinand usw.) liegen außerhalb des Programmordners und bleiben
; bei Update und Deinstallation unberührt.
;
; Aufruf (siehe .github/workflows/release.yml), Pfade relativ zu dieser Datei:
;   ISCC.exe /DAppVersion=1.2.3 /DNumericVersion=1.2.3 /DSourceDir=..\artifacts\app /DHelpDir=..\artifacts\anleitung
;            installer\Ferdinand.iss
; SourceDir: Ausgabe von dotnet publish (enthält Ferdinand.exe); HelpDir: Ausgabe von tools/DocBuild
; (Ferdinand-Bedienung.pdf, Ferdinand-Einrichtung.pdf). IconFile und AppGuid nur zum Testen überschreiben. Fehlt die Icon-Datei,
; bricht ISCC bewusst ab.

#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif
#ifndef NumericVersion
  #define NumericVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\app"
#endif
#ifndef HelpDir
  #define HelpDir "..\artifacts\anleitung"
#endif
#ifndef IconFile
  #define IconFile "..\src\Ferdinand.App\Assets\Ferdinand.ico"
#endif

; AppGuid nur für Testinstallationen überschreiben (nie für ein Release: sonst kein Update der Installation 0.1.0).
#ifndef AppGuid
  #define AppGuid "DB586F0B-18B9-46BD-A846-622444EF8982"
#endif

#define AppName "Ferdinand"
#define AppExe "Ferdinand.exe"

; Frühe, verständliche Fehlermeldung statt eines Installers mit toten Verknüpfungen.
#if !FileExists(AddBackslash(SourcePath) + SourceDir + "\" + AppExe) && !FileExists(SourceDir + "\" + AppExe)
  #error Ferdinand.exe fehlt in SourceDir - zuerst dotnet publish ausfuehren
#endif
#if !FileExists(AddBackslash(SourcePath) + IconFile) && !FileExists(IconFile)
  #error Programmsymbol fehlt (IconFile, Standard src\Ferdinand.App\Assets\Ferdinand.ico)
#endif

[Setup]
AppId={{{#AppGuid}}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#NumericVersion}
VersionInfoProductName={#AppName}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup

; Standard „Nur für mich“ (ohne Adminrechte); Dialog bzw. /ALLUSERS für „Für alle Benutzer“.
; {autopf} = %LOCALAPPDATA%\Programs bzw. C:\Program Files, {autoprograms}/{autodesktop} je nach Modus.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=yes
DefaultDirName={autopf}\{#AppName}
; Zielordner nur bei einer Neuinstallation abfragen (bei einem Update gilt der bisherige)
DisableDirPage=auto
UsePreviousAppDir=yes
DisableProgramGroupPage=yes
DefaultGroupName={#AppName}

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 1809 / Server 2019
MinVersion=10.0.17763

OutputDir=..\artifacts\installer
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
SetupIconFile={#IconFile}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
; laufendes Programm vor dem Update schließen (Restart Manager)
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; Bibliotheken einer älteren Version entfernen (self-contained: neue Laufzeit, ggf. andere Dateinamen).
; ferdinand.settings.json (bzw. erechnung.settings.json bis 0.2.0) bleibt erhalten.
Type: files; Name: "{app}\*.dll"
; Programm unter altem Namen (E-Rechnung 0.1.0: ERechnung.exe)
Type: files; Name: "{app}\ERechnung.exe"
Type: files; Name: "{app}\ERechnung.pdb"
Type: files; Name: "{app}\ERechnung.deps.json"
Type: files; Name: "{app}\ERechnung.runtimeconfig.json"
; alte Verknüpfungen „E-Rechnung“
Type: files; Name: "{autoprograms}\E-Rechnung.lnk"
Type: files; Name: "{autodesktop}\E-Rechnung.lnk"
; Anleitungen werden jedes Mal neu installiert
Type: files; Name: "{app}\Hilfe\*.pdf"

[Files]
; Einstellungsdateien aus dem Build-Ordner (z. B. vom Bildschirmfoto-Skript) nie mitliefern – sie hätten Vorrang vor
; den Einstellungen der Benutzer und würden eine vorhandene Vorgabe im Programmordner überschreiben
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "ferdinand.settings.json,erechnung.settings.json"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#HelpDir}\Ferdinand-Bedienung.pdf"; DestDir: "{app}\Hilfe"; Flags: ignoreversion
Source: "{#HelpDir}\Ferdinand-Einrichtung.pdf"; DestDir: "{app}\Hilfe"; Flags: ignoreversion
; Lizenz (MIT) – muss jeder Weitergabe des Programms beiliegen
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
// Update-Hinweis: Ist Ferdinand (bzw. E-Rechnung 0.1.0) schon installiert, zeigt eine eigene Seite Modus, Ordner und
// Version jeder gefundenen Installation und welche davon aktualisiert wird. Gesucht wird im Uninstall-Schlüssel der
// AppId – „Nur für mich“ unter HKCU, „Für alle Benutzer“ unter HKLM (64 Bit).
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#AppGuid}}_is1';

function FindInstall(RootKey: Integer; var Location, Version: String): Boolean;
begin
  Location := '';
  Version := '';
  Result := RegQueryStringValue(RootKey, UninstallKey, 'InstallLocation', Location);
  if Result then
  begin
    if not RegQueryStringValue(RootKey, UninstallKey, 'DisplayVersion', Version) then Version := 'unbekannt';
    Location := RemoveBackslashUnlessRoot(Location);
  end;
end;

function DescribeInstall(Mode, Location, Version: String; Updated: Boolean): String;
begin
  Result := Mode + #13#10 + '    Ordner:  ' + Location + #13#10 + '    Version: ' + Version + #13#10;
  if Updated then
    Result := Result + '    Aktion:  Update auf Version {#AppVersion}' + #13#10
  else
    Result := Result + '    Aktion:  keine (anderer Installationsmodus)' + #13#10;
end;

procedure InitializeWizard;
var
  UserLocation, UserVersion, AllLocation, AllVersion, Details, Caption, Description: String;
  HasUser, HasAll, CurrentFound: Boolean;
begin
  HasUser := FindInstall(HKCU, UserLocation, UserVersion);
  HasAll := FindInstall(HKLM64, AllLocation, AllVersion);
  if not (HasUser or HasAll) then Exit;

  Details := '';
  if HasUser then
    Details := Details + DescribeInstall('Nur für mich (Benutzer ' + GetUserNameString + ')', UserLocation, UserVersion,
      not IsAdminInstallMode) + #13#10;
  if HasAll then
    Details := Details + DescribeInstall('Für alle Benutzer', AllLocation, AllVersion, IsAdminInstallMode) + #13#10;
  Details := Details + 'Datenbank, Ablage und Einstellungen liegen außerhalb des Programmordners und bleiben erhalten. ' +
    'Bitte Ferdinand vorher auf allen Arbeitsplätzen beenden.';

  CurrentFound := (IsAdminInstallMode and HasAll) or ((not IsAdminInstallMode) and HasUser);
  if CurrentFound then
  begin
    Caption := 'Ferdinand ist auf diesem Rechner bereits installiert.';
    Description := 'Setup führt ein Update der vorhandenen Installation durch. Gefundene Installationen:';
  end
  else
  begin
    Caption := 'Ferdinand ist bereits in einem anderen Installationsmodus installiert.';
    Description := 'Setup legt eine zusätzliche Installation an; die vorhandene bleibt unverändert. Gefundene Installationen:';
  end;
  CreateOutputMsgMemoPage(wpWelcome, 'Update', Caption, Description, Details);
end;
