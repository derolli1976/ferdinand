; Installer für E-Rechnung (Inno Setup 6).
;
; Installiert pro Benutzer ohne Administratorrechte nach %LOCALAPPDATA%\Programs\E-Rechnung
; (Startmenü des Benutzers, Eintrag unter „Apps“ zum Deinstallieren). Ein Update installiert einfach über die
; vorhandene Version. Datenbank, Ablage und Einstellungen liegen außerhalb des Programmordners und bleiben bei
; Update und Deinstallation unberührt.
;
; Aufruf (siehe .github/workflows/release.yml):
;   ISCC.exe /DAppVersion=1.2.3 /DNumericVersion=1.2.3 /DSourceDir=..\artifacts\app installer\ERechnung.iss

#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif
#ifndef NumericVersion
  #define NumericVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\app"
#endif

[Setup]
AppId={{DB586F0B-18B9-46BD-A846-622444EF8982}
AppName=E-Rechnung
AppVersion={#AppVersion}
AppVerName=E-Rechnung {#AppVersion}
VersionInfoVersion={#NumericVersion}
VersionInfoProductName=E-Rechnung
VersionInfoDescription=E-Rechnung Setup

; ohne Administratorrechte: {autopf} = %LOCALAPPDATA%\Programs, {autoprograms} = Startmenü des Benutzers
PrivilegesRequired=lowest
DefaultDirName={autopf}\E-Rechnung
DisableDirPage=yes
DisableProgramGroupPage=yes
DefaultGroupName=E-Rechnung
UsePreviousAppDir=yes

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 1809 / Server 2019
MinVersion=10.0.17763

OutputDir=..\artifacts\installer
OutputBaseFilename=E-Rechnung-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no
UninstallDisplayIcon={app}\ERechnung.exe
UninstallDisplayName=E-Rechnung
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

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\E-Rechnung"; Filename: "{app}\ERechnung.exe"
Name: "{autodesktop}\E-Rechnung"; Filename: "{app}\ERechnung.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ERechnung.exe"; Description: "{cm:LaunchProgram,E-Rechnung}"; Flags: nowait postinstall skipifsilent
