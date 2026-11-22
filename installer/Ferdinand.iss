; Installer für Ferdinand – E-Rechnungen (ZUGFeRD) für die Firmengruppe (Inno Setup 6).
;
; Installationsmodus (Dialog beim Start, Standard „Nur für mich“):
;   - Nur für mich:      ohne Administratorrechte nach %LOCALAPPDATA%\Programs\Ferdinand, Startmenü des Benutzers.
;   - Für alle Benutzer: mit Administratorrechten nach C:\Program Files\Ferdinand, Startmenü aller Benutzer.
;     Eine erechnung.settings.json neben Ferdinand.exe gilt dann für alle Benutzer (AppSettings liest zuerst den
;     Programmordner, dann %ProgramData%\ERechnung, dann %APPDATA%\ERechnung).
; Der Zielordner ist in beiden Modi änderbar. Auf der Kommandozeile: /CURRENTUSER bzw. /ALLUSERS.
;
; Update: gleiche AppId wie E-Rechnung 0.1.0. Ist bereits eine Version installiert, übernimmt Setup deren Modus und
; Ordner (UsePreviousPrivileges, UsePreviousAppDir) – ein Update von 0.1.0 bleibt also in
; %LOCALAPPDATA%\Programs\E-Rechnung. Die alte ERechnung.exe und die Verknüpfungen „E-Rechnung“ werden entfernt.
; Datenbank, Ablage und Einstellungen (%APPDATA%\ERechnung usw.) liegen außerhalb des Programmordners und bleiben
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
  #define IconFile "..\src\ERechnung.App\Assets\Ferdinand.ico"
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
  #error Programmsymbol fehlt (IconFile, Standard src\ERechnung.App\Assets\Ferdinand.ico)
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
DisableDirPage=no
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
; erechnung.settings.json bleibt erhalten.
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
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#HelpDir}\Ferdinand-Bedienung.pdf"; DestDir: "{app}\Hilfe"; Flags: ignoreversion
Source: "{#HelpDir}\Ferdinand-Einrichtung.pdf"; DestDir: "{app}\Hilfe"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
