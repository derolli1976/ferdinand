# Entwicklungsumgebung auf einem neuen Rechner einrichten

Schritt für Schritt, damit Claude Code auf einem weiteren Rechner (z. B. Laptop) genauso arbeitet wie auf dem
Hauptrechner. Alles, was dafür nötig ist, steht hier oder liegt im Repo – es muss nichts kopiert werden.

## 1. Programme installieren

| Programm | Wofür | Hinweis |
|---|---|---|
| Git für Windows | Repo, Git Bash (nutzt Claude Code) | Standardoptionen |
| VS Code | Editor | |
| .NET 10 SDK (x64) | Bauen und Testen | Systemweit installieren, dann ist kein `DOTNET_ROOT` nötig |
| Java 17 oder neuer (z. B. Temurin oder Microsoft OpenJDK) | Integrationstests (Mustang) | `java -version` muss ≥ 17 zeigen |
| SQL Server 2019 LocalDB | Tests der Datenschicht gegen SQL Server | Pflicht; siehe unten. Version 2019 wie der Produktivserver |
| PowerShell 7 (`pwsh`) | Skripte wie auf dem Hauptrechner und in der Release-Action | Die Skripte im Repo laufen dank UTF-8-BOM auch unter Windows PowerShell 5.1. winget installiert `pwsh` evtl. als App-Paket (`%LOCALAPPDATA%\Microsoft\WindowsApps\pwsh.exe`), nicht unter `C:\Program Files\PowerShell\7` |
| Inno Setup 6 | nur für den Installer lokal | optional, sonst baut ihn die Release-Action. winget installiert es evtl. benutzerlokal: `%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe` |
| GitHub CLI `gh` | Releases, PRs | optional, danach `gh auth login` |
| ffmpeg | Tutorial-Video (`tools/TutorialBuild`) | optional; benutzerlokal per winget, danach Shell bzw. VS Code neu starten (PATH). Notfalls `FFMPEG_PATH` auf den `bin`-Ordner setzen |

Kurz per `winget` (PowerShell):

```powershell
winget install Git.Git Microsoft.VisualStudioCode Microsoft.DotNet.SDK.10 EclipseAdoptium.Temurin.17.JDK Microsoft.PowerShell
winget install JRSoftware.InnoSetup GitHub.cli   # optional
winget install Gyan.FFmpeg                       # optional, für das Tutorial-Video
```

### SQL Server LocalDB 2019

LocalDB ist nicht per `winget` erhältlich. Das MSI direkt von Microsoft laden (Signatur „Microsoft Corporation“ prüfen)
und mit Adminrechten installieren:

```powershell
Invoke-WebRequest https://download.microsoft.com/download/7/c/1/7c14e92e-bdcb-4f89-b7cf-93543e7112d1/SqlLocalDB.msi -OutFile SqlLocalDB.msi
(Get-AuthenticodeSignature SqlLocalDB.msi).Status          # muss "Valid" sein
msiexec /i SqlLocalDB.msi IACCEPTSQLLOCALDBLICENSETERMS=YES /qb
& "C:\Program Files\Microsoft SQL Server\150\Tools\Binn\SqlLocalDB.exe" start MSSQLLocalDB
```

**Windows 11 mit NVMe-SSD:** Startet die Instanz nicht und steht im Protokoll
(`%LOCALAPPDATA%\Microsoft\Microsoft SQL Server Local DB\Instances\MSSQLLocalDB\error.log`) „misaligned log IOs“,
meldet die SSD eine Sektorgröße über 4 KB. Abhilfe laut Microsoft (als Administrator, danach **neu starten**):

```powershell
$k = 'HKLM:\SYSTEM\CurrentControlSet\Services\stornvme\Parameters\Device'
New-Item -Path $k -Force | Out-Null
New-ItemProperty -Path $k -Name ForcedPhysicalSectorSizeInBytes -PropertyType MultiString -Value '* 4095' -Force
```

Wurde die Instanz schon **vor** dem Neustart einmal gestartet, ist sie dabei kaputt angelegt worden und startet auch
mit dem Fix nicht („SQL Server process failed to start“; im `error.log` stehen Pfade wie
`d:\dbs\sh\…\model.mdf`). Dann die Instanz nach dem Neustart löschen und neu anlegen (sie enthält noch keine Daten):

```powershell
sqllocaldb stop MSSQLLocalDB -k
sqllocaldb delete MSSQLLocalDB
sqllocaldb create MSSQLLocalDB -s
```

### Vertonung des Tutorial-Videos (optional)

Die Sprechtexte vertont ElevenLabs. Den API-Schlüssel nur als **Benutzer-Umgebungsvariable** hinterlegen – nie ins
Repo, in eine Datei oder in den Chat:

```powershell
# fragt den Schlüssel ab, ohne ihn in die Befehlshistorie zu schreiben
[Environment]::SetEnvironmentVariable('ELEVENLABS_API_KEY', (Read-Host 'ElevenLabs-Schlüssel'), 'User')
```

`TutorialBuild` liest die Variable auch, wenn die Shell sie noch nicht kennt. Ohne Schlüssel geht ein Probelauf mit der
Windows-Stimme (`--anbieter windows`). Einzelheiten in `docs/tutorial/README.md`.

## 2. Repo holen und vorbereiten

```powershell
git clone https://github.com/derolli1976/ferdinand.git
cd ferdinand
git remote rename origin github                  # Remote heißt auf dem Hauptrechner "github"
powershell -ExecutionPolicy Bypass -File tools/validator/get-mustang.ps1
dotnet build Ferdinand.slnx
dotnet test Ferdinand.slnx                       # alle Tests müssen grün sein
```

Falls auch der eigene Git-Server genutzt werden soll: `git remote add origin https://git.wohldamm.app/oliver/ferdinand.git`.

Ist das Repo schon vom eigenen Git-Server geklont (Remote `origin`), GitHub ergänzen und `master` darauf umstellen:

```powershell
git remote add github https://github.com/derolli1976/ferdinand.git
git fetch github
git branch -u github/master master
```

## 3. Claude Code einrichten

1. In VS Code die Erweiterung **Claude Code** (Anthropic) installieren.
2. Claude Code öffnen und **mit demselben Konto anmelden**. Die Anthropic-Skills (pdf, docx, xlsx, deep-research …)
   kommen dadurch automatisch mit.
3. Den Repo-Ordner in VS Code öffnen und dem Ordner vertrauen, wenn Claude Code danach fragt.
   Das Repo bringt `CLAUDE.md` (Arbeitsweise, Projektstand, Fallstricke) und `.claude/settings.json` mit. Darin stehen:
   - der Plugin-Marktplatz **ecc** und die Plugins `ecc`, `headroom-large-file-and-log-reader`, `security-guidance`
     – Claude Code bietet an, sie zu installieren; zustimmen,
   - die Abschaltung von GateGuard für dieses Projekt.
4. Mit `/plugin` prüfen, ob die Plugins installiert und aktiv sind. Falls nicht, von Hand:

   ```
   /plugin marketplace add affaan-m/ECC
   /plugin install ecc@ecc
   /plugin install headroom-large-file-and-log-reader@anthropic-plugin-directory
   /plugin install security-guidance@anthropic-plugin-directory
   /plugin install claude-code-setup@anthropic-plugin-directory
   ```

   `claude-code-setup` ist nicht projektbezogen, auf dem Hauptrechner aber global aktiv.

   **In der VS-Code-Erweiterung gibt es `/plugin` nicht** („/plugin isn't available in this environment“). Dann die
   Kommandozeilenversion nehmen, die in der Erweiterung steckt – im Repo-Ordner in Git Bash (Versionsnummer im
   Ordnernamen anpassen):

   ```bash
   C="$USERPROFILE/.vscode/extensions/anthropic.claude-code-<Version>-win32-x64/resources/native-binary/claude.exe"
   "$C" plugin marketplace add affaan-m/ECC
   "$C" plugin install ecc@ecc --scope project
   "$C" plugin install headroom-large-file-and-log-reader@anthropic-plugin-directory --scope project
   "$C" plugin install security-guidance@anthropic-plugin-directory --scope project
   "$C" plugin install claude-code-setup@anthropic-plugin-directory          # global (Scope user)
   "$C" plugin list                                                           # prüfen
   ```

   `--scope project` schreibt in `.claude/settings.json`, ordnet dort aber nur die Einträge um – diese Änderung mit
   `git checkout -- .claude/settings.json` verwerfen. Danach VS Code neu starten.

## 4. Persönliche Einstellungen (global)

Diese gelten für alle Projekte und gehören deshalb nicht ins Repo. Mit `/config` setzen oder die Datei
`%USERPROFILE%\.claude\settings.json` anlegen bzw. ergänzen:

```json
{
  "model": "opus",
  "advisorModel": "opus",
  "effortLevel": "xhigh",
  "theme": "dark",
  "autoUpdatesChannel": "latest"
}
```

Damit lokale Claude-Dateien in keinem Repo versehentlich eingecheckt werden, in `%USERPROFILE%\.config\git\ignore`
die Zeile `**/.claude/settings.local.json` eintragen (für dieses Repo regelt das schon die `.gitignore`).

## 5. Prüfen

In Claude Code fragen: „Wie ist der Projektstand?“ – die Antwort sollte auf Deutsch kommen und sich auf `CLAUDE.md`
und `docs/KONZEPT.md` beziehen. Mit `/memory` sieht man, welche Anweisungsdateien geladen sind.

## Was nicht mitwandert

- Das automatische Gedächtnis von Claude (`%USERPROFILE%\.claude\projects\…\memory`) ist pro Rechner.
  Alles Wichtige steht deshalb in `CLAUDE.md` und `docs/KONZEPT.md` – neue Erkenntnisse dort festhalten, nicht nur im
  Gedächtnis.
- Anmeldedaten (`.credentials.json`) nie kopieren, sondern auf jedem Rechner neu anmelden.
- Testläufe für Bildschirmfotos (`tools/DocBuild/screenshots.ps1`) setzen das Netzlaufwerk bzw. die echten
  Benutzereinstellungen voraus und sind auf dem Laptop eventuell nicht möglich.
