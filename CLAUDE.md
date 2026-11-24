# CLAUDE.md – Ferdinand (ZUGFeRD-Rechnungstool)

Hinweise für Claude Code. Gilt auf jedem Rechner, auf dem an diesem Repo gearbeitet wird.

## Zusammenarbeit

- Immer **Deutsch** – in Antworten, Doku (`docs/PLAN.md`, `docs/anleitung`) und Commit-Nachrichten.
- Arbeit in **Phasen**: nach jeder Phase kurzer Bericht, dann auf ausdrückliche Freigabe („Phase X starten“) warten.
- Vor einer Phase oder bei offenen Entscheidungen: **nummerierte Rückfragen, jeweils mit eigener Empfehlung**.
  Der Nutzer antwortet knapp per Nummer („1. … 2. …“).
- Fachlicher Rahmen: Firmengruppe, Einzelplatz auf Windows Terminal Server (Windows Server 2022), Daten auf
  Netzlaufwerk, Brutto- oder Nettopreise je Absendefirma (Standard brutto), Einheit „1000 Stück“, max. 3 Positionen,
  einseitige Rechnungen.

## Projektstand (Stand 2026-11-24)

- Phasen 0–5 und Phase 5b (Review Fachlogik/Sicherheit, `docs/PLAN.md` Abschnitt 17) sind umgesetzt und committet.
- Release **v0.2.0 „Ferdinand“** veröffentlicht (Umbenennung, Menü, neue UI, Installer, Hilfe-PDFs; PLAN 19).
- **Phase 7** (Feinschliff: Kundennummer statt Namensabgleich, Admin-PIN für Firmenstammdaten/Layout; Schema 4;
  PLAN 20) ist umgesetzt. Nach Schema 4 lehnt 0.2.0 die Datenbank ab – Release nur mit Update aller Benutzer.
- **Phase 8** (Untertitel „für kleine Firmengruppen“, Umbenennung ERechnung → Ferdinand in Code, Projekten und
  Laufzeitpfaden inkl. `ferdinand.db`, Update-Seite im Installer; PLAN 21) ist umgesetzt. Alte Namen (bis 0.2.0)
  stehen nur noch in `LegacyNames`, im Installer ([InstallDelete]) und in der Historie von PLAN.md.
- **Phase 9** (Positionen ein-/ausblenden, Drucken aus Vorschau und Rechnungsliste, Versanddatum wählbar; PLAN 22)
  ist umgesetzt.
- **Phase 10** (Rechnungsliste als Excel/PDF exportieren und drucken, Menü Datei → Rechnungsliste; PLAN 23) ist
  umgesetzt.
- Release **v0.3.0** veröffentlicht (Phasen 7–10; PLAN 23.2).
- **Phase 11** (Brutto- oder Nettoeinzelpreise je Absendefirma, Schema 5, Version 0.4.0; PLAN 24) ist umgesetzt.
  Nach Schema 5 lehnt 0.3.0 die Datenbank ab – Release nur mit Update aller Benutzer. Lizenz: MIT (`LICENSE`).
- **Phase 12** (Demo-Modus `Ferdinand.exe --demo`: temporäre Demodaten aus `DemoSeeder`, Wasserzeichen „DEMO“;
  PLAN 25) ist umgesetzt.
- Release **v0.4.0** veröffentlicht (Phasen 11–12; PLAN 25.2).
- **Phase 13** (Name als Akronym „FERDInAND – Fakturierung Elektronischer Rechnungen Durch Integrierte Ausgabe Nach
  DIN EN 16931“ in „Über“, README, Bedienungsanleitung; PLAN 26) ist umgesetzt, noch nicht veröffentlicht.
- **Phase 6** ist **abgeschlossen** (2026-11-24, PLAN 27): Test auf dem Terminal Server vom Nutzer bestätigt;
  Authenticode-Signatur und Betriebsdoku (NTFS-Rechte, Snapshots, PLAN 17.4) **entfallen** auf Wunsch des Nutzers.
- **Review und Refactoring** (PLAN 28): Phasen R1–R4. **R1** (Altlasten: Migrationen, `LegacyNames`, alte Namen im
  Installer, `spike/`, `tools/MockLetterhead` entfernt; Schema 5 bleibt strukturgleich, `SchemaCompatibilityTests`)
  **R2** (Fehlerbehebungen, PLAN 28.2) und **R3** (Struktur, Testsuite, PLAN 28.3) sind umgesetzt. Ältere Angaben weiter oben zu Migrationen und alten Namen sind damit überholt (Bereinigung in R4).
- Am Sessionstart: `git log`/`git status` prüfen und die letzten Abschnitte von `docs/PLAN.md` lesen
  (dort stehen alle Entscheidungen und der Stand jeder Phase). Neue Stände dort fortschreiben.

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
  `TreatWarningsAsErrors` ist an – Warnungen immer beheben.
- Ist das SDK nur benutzerlokal installiert, vor `dotnet` in Bash `DOTNET_ROOT` und `PATH` auf den SDK-Ordner setzen;
  die Debug-EXE startet dann ebenfalls nur mit gesetztem `DOTNET_ROOT` (zum Ausprobieren lieber `publish` nutzen).
- Integrationstests brauchen **Java 17+** und die Mustang-CLI: `tools/validator/get-mustang.ps1` (Jar nicht eingecheckt).
  Mustang meldet bei PDF/A-Fehlern trotzdem Gesamtstatus „valid“ → immer `isCompliant` und die Meldungen prüfen.
- Installer: Inno Setup 6, `installer/Ferdinand.iss`; Release läuft über `.github/workflows/release.yml` (Tag `v*`).
  Version für lokale Builds in `Directory.Build.props`.

## Fallstricke

- Nach UI-Änderungen Bildschirmfotos mit `tools/DocBuild/screenshots.ps1` erneuern. Das Skript sichert die echten
  Benutzereinstellungen und stellt sie danach wieder her.
- UI-Sichtprüfung per PowerShell UI Automation + Screenshot; owned Windows hängen im UIA-Baum unter dem Hauptfenster.
- UI-Tests per Maus (Drag & Drop): `SetProcessDpiAwarenessContext(-4)` (Per-Monitor-V2) setzen, sonst passen
  UIA-Koordinaten und `SetCursorPos` bei Bildschirmskalierung nicht zusammen.
- MessageBox-Schaltflächen sind per UIA nicht erreichbar → Fenster per `SetForegroundWindow` + `SendKeys "{ENTER}"`.
- PowerShell-5-Skripte mit Umlauten oder „…“ als **UTF-8 mit BOM** speichern.
- Worktree-Isolation des Agent-Tools scheitert hier (Laufwerksbuchstabe groß/klein) → Worktrees selbst neben dem
  Repo anlegen (`<repo>-wt-*`), Mustang-Jar hineinkopieren und die Agents dort arbeiten lassen.
- GateGuard (ECC-Plugin) ist für dieses Projekt abgeschaltet (`.claude/settings.json`).

## Git

- Commit nur auf Wunsch des Nutzers; Push nur zum Remote `github`.
- Einrichtung eines neuen Rechners: `docs/ENTWICKLUNGSUMGEBUNG.md`.
