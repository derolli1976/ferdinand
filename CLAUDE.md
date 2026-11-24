# CLAUDE.md – Ferdinand (ZUGFeRD-Rechnungstool)

Hinweise für Claude Code. Gilt auf jedem Rechner, auf dem an diesem Repo gearbeitet wird.

## Zusammenarbeit

- Immer **Deutsch** – in Antworten, Doku (`docs/KONZEPT.md`, `docs/anleitung`) und Commit-Nachrichten.
- Arbeit in **Phasen**: nach jeder Phase kurzer Bericht, dann auf ausdrückliche Freigabe („Phase X starten“) warten.
- Vor einer Phase oder bei offenen Entscheidungen: **nummerierte Rückfragen, jeweils mit eigener Empfehlung**.
  Der Nutzer antwortet knapp per Nummer („1. … 2. …“).
- Fachlicher Rahmen: Firmengruppe, Einzelplatz auf Windows Terminal Server (Windows Server 2022), Daten auf
  Netzlaufwerk, Brutto- oder Nettopreise je Absendefirma (Standard brutto), Einheit „1000 Stück“, max. 3 Positionen,
  einseitige Rechnungen.

## Projektstand (Stand 2026-11-24)

- Funktional vollständig für den ersten Einsatz; auf dem Terminal Server getestet. Noch **nicht an Kunden
  ausgeliefert**. Releases v0.1.0–v0.5.1 gibt es auf GitHub; 1.0.0 bei Auslieferung.
- Review und Refactoring (Altlasten, Fehler, Struktur, Doku) sind abgeschlossen.
- **`docs/KONZEPT.md`** beschreibt Architektur, Regeln, gültige Entscheidungen und offene Punkte – vor Änderungen
  lesen und neue Entscheidungen/Stände dort fortschreiben (kein Phasenprotokoll; die Geschichte steht in git).
- Am Sessionstart: `git log`/`git status` prüfen und „Offene Punkte“ in `docs/KONZEPT.md` lesen.

## Bauen und testen

```
dotnet build Ferdinand.slnx
dotnet test Ferdinand.slnx
dotnet publish src/Ferdinand.App -c Release -r win-x64 --self-contained -o artifacts/app
dotnet run --project tools/DemoData -- <Ordner>     # fiktive Demodaten (DemoSeeder)
artifacts/app/Ferdinand.exe --demo                  # Demo-Modus (temporär, nichts bleibt erhalten)
dotnet run --project tools/DocBuild                 # Anleitungen als PDF
```

- .NET 10 SDK; App-Projekt zielt auf `net10.0-windows10.0.19041.0` (für `Windows.Data.Pdf` im Layout-Editor).
  `TreatWarningsAsErrors` ist an – Warnungen immer beheben. Gemeinsame Einstellungen: `Directory.Build.props`,
  `tests/Directory.Build.props`; gemeinsame Testhilfen in `tests/Ferdinand.TestSupport`.
- Ist das SDK nur benutzerlokal installiert, vor `dotnet` in Bash `DOTNET_ROOT` und `PATH` auf den SDK-Ordner setzen;
  die Debug-EXE startet dann ebenfalls nur mit gesetztem `DOTNET_ROOT` (zum Ausprobieren lieber `publish` nutzen).
- Integrationstests brauchen **Java 17+** und die Mustang-CLI: `tools/validator/get-mustang.ps1` (Jar nicht eingecheckt).
  Mustang meldet bei PDF/A-Fehlern trotzdem Gesamtstatus „valid“ → immer `isCompliant` und die Meldungen prüfen.
- Data-Tests brauchen **SQL Server LocalDB 2019** (Einrichtung in `docs/ENTWICKLUNGSUMGEBUNG.md`, unter Windows 11
  mit NVMe ggf. Registry-Fix + Neustart). Momentaufnahmen und Einrichtungsskript neu schreiben:
  `dotnet test tests/Ferdinand.Data.Tests -e FERDINAND_UPDATE_SNAPSHOTS=1`.
- Installer: Inno Setup 6, `installer/Ferdinand.iss`; Release läuft über `.github/workflows/release.yml` (Tag `v*`).
  Version für lokale Builds in `Directory.Build.props`.

## Fallstricke

- **Datenbankschema:** Schemaversion 5 ist im Einsatz. Die Struktur einer neuen Datenbank ist per
  `SchemaCompatibilityTests` gegen `tests/Ferdinand.Data.Tests/schema-v5.txt` fixiert. Jede Schemaänderung braucht eine
  neue Version, eine Migration in `SqliteDatabase.EnsureCreated` und eine neue Momentaufnahme. Einzige vorhandene
  Migration: Schema 4 (0.3.0) → 5, getestet mit `schema-v4.db`. Nie Migrationen entfernen, solange eine Datenbank
  dieses Standes im Einsatz sein kann – vorher beim Nutzer nachfragen.
- **SQL Server** (Schema `ferdinand`, Version in `schema_info`, Kapitel 3.4 im Konzept): Das Programm führt keine DDL
  aus. Strukturänderungen brauchen eine neue `SqlServerSchema.Version`, ein Update-Skript für die IT und neue
  Momentaufnahmen (`sqlserver-schema-v*.txt`, `installer/sqlserver/ferdinand-einrichtung.sql`). Nur Sprachmittel von
  SQL Server 2019 verwenden (kein `IS DISTINCT FROM`, kein `RTRIM` mit Zeichenliste).
- Nach UI-Änderungen Bildschirmfotos mit `tools/DocBuild/screenshots.ps1` erneuern. Das Skript sichert die echten
  Benutzereinstellungen und stellt sie danach wieder her.
- UI-Sichtprüfung per PowerShell UI Automation + Screenshot; owned Windows hängen im UIA-Baum unter dem Hauptfenster.
  Falsche XAML-Bindungspfade fallen beim Build nicht auf – nach Umbauten an ViewModels die Fenster ansehen.
- UI-Tests per Maus (Drag & Drop): `SetProcessDpiAwarenessContext(-4)` (Per-Monitor-V2) setzen, sonst passen
  UIA-Koordinaten und `SetCursorPos` bei Bildschirmskalierung nicht zusammen.
- MessageBox-Schaltflächen sind per UIA nicht erreichbar → Fenster per `SetForegroundWindow` + `SendKeys "{ENTER}"`.
- PowerShell-5-Skripte mit Umlauten oder „…“ als **UTF-8 mit BOM** speichern.
- Worktree-Isolation des Agent-Tools scheitert hier (Laufwerksbuchstabe groß/klein) → Worktrees selbst neben dem
  Repo anlegen (`<repo>-wt-*`), Mustang-Jar hineinkopieren und die Agents dort arbeiten lassen. Änderungen per Patch
  übernehmen: `git add -A -N` + `git diff --binary` enthält **keine Löschungen/Umbenennungen** – diese mit
  `git diff HEAD --name-status` prüfen und von Hand nachziehen.
- Dateien mit Backslashes (Pfade in C#-Kommentaren, XAML, Inno Setup) nicht per Python-Heredoc ersetzen
  (`\f`, `\e` werden zu Steuerzeichen) – Edit-Werkzeug verwenden.
- GateGuard (ECC-Plugin) ist für dieses Projekt abgeschaltet (`.claude/settings.json`).

## Git

- Commit nur auf Wunsch des Nutzers; Push nur zum Remote `github`.
- Einrichtung eines neuen Rechners: `docs/ENTWICKLUNGSUMGEBUNG.md`.
