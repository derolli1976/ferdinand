# CLAUDE.md – FERDInAND (ZUGFeRD-Rechnungstool)

Hinweise für Claude Code. Gilt auf jedem Rechner, auf dem an diesem Repo gearbeitet wird.

## Übergabe vom 2026-11-30 (Copilot → Claude Code) – nach der Übernahme diesen Abschnitt löschen

Die Sitzung endete nach **F4a**, vor **F4b**. Der Nutzer hat F4b noch nicht freigegeben („F4b starten“ abwarten) und
die Rückfragen dazu noch nicht beantwortet.

**Stand im Arbeitsbaum** (zuerst `git fetch github`, `git status`, `git log -3` ansehen):

- `7e0217a` (Paket A der Review-Befunde) liegt auf `github` und `digicreate`; Probelauf der Release-Action darauf grün.
- F4a ist als eigener Commit darauf committet und nach `github` und `digicreate` gepusht („feat: Angebot – Abläufe,
  PDF/A ohne XML und Rechnung aus Angebot (Phase F4a)“, zusammen mit dieser Übergabe). Der Arbeitsbaum war danach
  sauber.
- Geprüft mit diesem Stand: `dotnet build` ohne Warnungen, `dotnet test Ferdinand.slnx` grün (1.167 Tests: Core 207,
  Output 94, App 297, Data 432, Integration 137; mit Mustang und LocalDB). Nicht geprüft: F4a auf dem GitHub-Runner
  (dafür `gh workflow run release.yml --ref master -R derolli1976/ferdinand`, nur auf Wunsch des Nutzers);
  nichts davon im laufenden Programm (es gibt noch keine Oberfläche für Angebote).

**Was F4a enthält** (Einzelheiten: Konzept 7.4, 8.2, Kapitel 12 mit den Entscheidungen vom 2026-11-30, Kapitel 13
„Stand F4a“): Prüfregeln und Bezeichnungen für Angebote (`InvoiceValidator`, `CorrectionTexts`), Angebots-PDF als
PDF/A-3b ohne XML (`PdfADocument`, `InvoiceDocumentGenerator.CreateFinal`), Ablage unter `<Firma>\Angebote\<Jahr>\`,
`InvoiceRepository.CreateInvoiceFromOffer` / `SetOfferDecision` / `IsOfferBilled` / `InvoicesFromOffer` /
`SuggestNumber`, Bezug „Unser Angebot“ auf dem PDF (`LayoutLabels.OfferReference`) und im XML (BG-24, Typ 916).

**Nächster Schritt F4b (Oberfläche)** – vom Nutzer entschieden: Angebote in der **gemeinsamen Rechnungsliste mit
Spalte „Belegart“**; Angebotsmaske mit Gültig bis, Einleitung, Positionen, Zahlungsbedingungen, Schlusstext
(= `FreeText`), Bestellnummer, Referenz, eigener Auftragsnummer – ohne Leistungsdatum und Fälligkeit; „Rechnung aus
Angebot“ nur aus erstellten/versendeten Angeboten. Vor dem Start als nummerierte Rückfragen mit Empfehlung stellen
(noch nicht gefragt; Empfehlungen des Vorgängers in Klammern):

1. Filter „Belegart“ (Alle / Rechnungen / Angebote) neben dem Statusfilter? (ja, Vorgabe „Alle“)
2. Status von Angeboten in Spalte und Filter: Entwurf / Erstellt / Versendet, dazu Angenommen / Abgelehnt /
   Abgerechnet? („Abgerechnet“ vor der Entscheidung anzeigen; der Filter „Finalisiert (nicht versendet)“ umfasst
   „Erstellt“)
3. Offene Summe und Summen im Export nur aus Rechnungen; Zähler „x Belege“ statt „x Rechnungen“? (ja)
4. Export Excel/PDF/Druck: Angebote mit Spalte „Belegart“ aufnehmen oder nur Rechnungen? (aufnehmen, Summen nur
   Rechnungen)
5. Befehle: „Neues Angebot“ (Menü Datei, Werkzeugleiste), „Rechnung aus Angebot“, „Angenommen“/„Abgelehnt“/
   „Entscheidung zurücknehmen“ (Menü Rechnung, Kontextmenü)? (ja; Storno, Korrektur und Prüfung bleiben Rechnungen
   vorbehalten)
6. Demodaten: zwei bis drei Angebote in `DemoSeeder` (Entwurf, erstellt, abgerechnet)? (ja – auch für die
   Bildschirmfotos in F5)

Technische Hinweise für F4b:

- `InvoiceRepository.List` kennt nur eine Belegart (Vorgabe `Invoice`) – für die gemischte Liste erweitern (z. B.
  `DocumentType?`), `InvoiceSummary` um Belegart, Entscheidung, „abgerechnet“ (Unterabfrage auf `offer_id`) und
  „Gültig bis“; `InvoiceSearch` um `intro_text`/`valid_until` prüfen. Alle anderen Aufrufer von `List` (Summen,
  `LatestInvoice`, Export) müssen weiter nur Rechnungen sehen, wo das fachlich gemeint ist.
- `MainViewModel`: `OpenSum`, `CountText`, Freigabe der Befehle je Zeile (`InvoiceRow`: Storno/Korrektur/Prüfstatus nur
  Rechnungen), neue Spalte im Katalog `InvoiceListColumns` (gespeicherte Spalten je Benutzer: `Normalize` setzt neue
  Spalten hinter ihren Vorgänger), Spalte „Art“ gibt es schon (Rechnung/Storno/Korrektur).
- `InvoiceEditorViewModel`: Belegart beim Anlegen festlegen und in `BuildInvoice` mitführen, ebenso `ValidUntil`,
  `IntroText`, **`OfferId` und `Offer`** (sonst fehlt „Unser Angebot“ in der Vorschau – beim Finalisieren liest der
  Workflow neu); Felder je Belegart ein-/ausblenden, Titel über `CorrectionTexts.Title(invoice)` (`KindTitle` nutzt
  bisher die Überladung ohne Belegart), Nummernvorschlag `SuggestNumber(senderId, DocumentType.Offer)` nur für neue
  Angebote, Schaltfläche „Angebot erstellen“ statt „Finalisieren“, kein Prüfbereich (`RequiresReview` ist für
  Angebote `false`).
- Listenexport: `src/Ferdinand.Output/Lists/InvoiceListExcel.cs`, `InvoiceListPdf.cs`; Demodaten:
  `src/Ferdinand.Application/Demo/DemoSeeder.cs`; Protokolltexte: `AuditTexts` (Art „Rechnung“ gilt auch für Angebote).
- Nach dem Umbau die Fenster ansehen (falsche Bindungspfade fallen beim Build nicht auf). Anleitungen und
  Bildschirmfotos bleiben bis F5 zurückgestellt.

**Danach Paket B vor F5** (`docs/REVIEW-BEFUNDE.md`): Befunde 11 (erst nachstellen), 9, 10, 4 (Prüfung im Programm,
entschieden), Freigabe fällt bei geänderter Bankverbindung/Steuerdaten zurück (entschieden), übrige niedrige. Aus
Paket A noch offen: im laufenden Programm mit getrennter Datenbank ansehen, ob Liste und Auswahlfelder nach der
Fehlermeldung zurückspringen.

## Zusammenarbeit

- Immer **Deutsch** – in Antworten, Doku (`docs/KONZEPT.md`, `docs/anleitung`) und Commit-Nachrichten.
- Arbeit in **Phasen**: nach jeder Phase kurzer Bericht, dann auf ausdrückliche Freigabe („Phase X starten“) warten.
- Vor einer Phase oder bei offenen Entscheidungen: **nummerierte Rückfragen, jeweils mit eigener Empfehlung**.
  Der Nutzer antwortet knapp per Nummer („1. … 2. …“).
- Programmname: sichtbar immer **„FERDInAND“** (Texte, Fenstertitel, Installer, Verknüpfungen, Anleitungen); technische
  Namen bleiben „Ferdinand“ (EXE, Ordner, Setup-/Hilfe-Dateinamen, Namespaces, SQL-Schema). Siehe Konzept, Kapitel 1.
- Fachlicher Rahmen: Firmengruppe, Windows Terminal Server (Windows Server 2022); bisher Einzelplatz mit SQLite auf
  dem Netzlaufwerk, künftig wahlweise Mehrbenutzerbetrieb (bis 5 Benutzer) mit SQL Server 2019 ohne Zertifikat.
  Brutto- oder Nettopreise je Absendefirma (Standard brutto), Einheit „1000 Stück“, max. 3 Positionen, einseitige
  Rechnungen.

## Projektstand (Stand 2026-11-30)

- Funktional vollständig für den ersten Einsatz; auf dem Terminal Server getestet. Noch **nicht an Kunden
  ausgeliefert**. Releases v0.1.0–v0.7.0 gibt es auf GitHub; 1.0.0 bei Auslieferung.
- Review und Refactoring (Altlasten, Fehler, Struktur, Doku) sind abgeschlossen.
- **Mehrbenutzerbetrieb mit SQL Server** (M1–M5) ist fertig und mit v0.6.0 auf dem Terminal Server getestet
  (2026-11-26, ohne Auffälligkeiten).
- **Bearbeitungsprotokoll** (L1–L4, Konzept 3.6 und Kapitel 13) ist fertig und mit v0.7.0 auf dem Terminal Server
  getestet (2026-11-26, Update von 0.6.0 mit SQLite und SQL Server, Protokoll mit zwei Benutzern, ohne Auffälligkeiten).
  Präsentation am 2026-11-27, danach Entscheidung über 1.0.0.
- **Geplant vor 1.0.0** (Konzept Kapitel 13): S1 globale Suche und Empfängerfilter sowie S2 Spaltenauswahl je
  Benutzer (mit gemeinsamer Schemaversion 7) und S3 Auswertungssichten (`invoice_totals`, fünf Sichten, Rolle
  `ferdinand_auswertung`) erledigt, Version 0.8.0. Der Test von 0.8 auf dem Terminal Server entfällt; getestet wird
  0.9.0 nach F5 (Update 7 → 8, Prüfliste kommt mit F5).
- **Kundenfeedback nach der Präsentation** (Konzept Kapitel 13, Phasen F1–F5): Layout (Textarten, Nummer im Titel,
  Beschriftungen, aus Beispielrechnung), dann Schema 8 mit Prüfstatus („zur Prüfung“/„freigegeben“) und Angebot als
  Dokumenttyp. F1 (Layout), F2 (Schemaversion 8), F3 (Prüfablauf) und **F4a** (Angebot: Abläufe, PDF/A ohne XML,
  Ablage, Rechnung aus Angebot – noch ohne Oberfläche) umgesetzt, Version 0.9.0 (nicht ausgeliefert); **nächster
  Schritt F4b** (gemeinsame Liste mit Spalte „Belegart“, Angebotsmaske, Befehle, Export, Demodaten – Hinweise dazu im
  Konzept, Kapitel 13 „Stand F4a“). Zurückgestellt auf Wunsch des Nutzers: Anleitungen und
  Bildschirmfotos (Layout-Editor, Maske mit Auftragsnummer und Prüfbereich, Einrichtung mit `ferdinand-update-v8.sql`)
  – vor dem Release in F5 nachziehen. Kundendokumente nie ins Repo einchecken.
- **Code-Review vom 2026-11-29** (Stand F3): Behoben sind die beiden hohen Befunde (`1b9526c`) und am 2026-11-30 fünf
  mittlere (Paket A: Befunde 3, 5, 6, 7, 8; `7e0217a`). **Alle weiteren Befunde stehen in `docs/REVIEW-BEFUNDE.md`** –
  am Sessionstart lesen, Erledigtes dort streichen. Reihenfolge (vom Nutzer bestätigt): F4b, dann Paket B vor F5
  (Befunde 11, 9, 10, 4 und die niedrigen). Für Paket B entschieden: Vorgabedatei unter `%ProgramData%` im Programm
  prüfen (Besitzer Administratoren/SYSTEM); geänderte Bankverbindung oder Steuerdaten der Absendefirma setzen ihre
  freigegebenen Rechnungen auf „zur Prüfung“ zurück. Der Probelauf der Release-Action auf `7e0217a` war grün.
- **Tutorial-Video** (Konzept Kapitel 13, Phasen V1–V4): V1 und V2 erledigt (`tools/TutorialBuild`, Drehbuch
  `docs/tutorial/drehbuch.yaml`, Video nur lokal unter `artifacts/tutorial`). Aufnahmen im Demo-Modus für Kapitel 2–3;
  **pausiert** wegen F1–F5, danach V3 (vollständiges Drehbuch). Stimme: ElevenLabs `eleven_v4`, „Carla Blum“ (`ELEVENLABS_API_KEY`).
- Zwei Instanzen auf SQL Server ausprobieren: LocalDB-Datenbank mit dem Einrichtungsskript anlegen,
  `ferdinand.settings.json` mit `DatabaseKind`, `SqlServerConnectionString` und `ArchiveDirectory` neben eine
  `publish`-EXE legen (Vorgabedatei, echte Benutzereinstellungen bleiben unberührt). Eine LocalDB-Instanz ohne
  Datenbank ist für „nicht erreichbar“ nützlich: `(localdb)\gibts_nicht`.
- **`docs/KONZEPT.md`** beschreibt Architektur, Regeln, gültige Entscheidungen und offene Punkte – vor Änderungen
  lesen und neue Entscheidungen/Stände dort fortschreiben (kein Phasenprotokoll; die Geschichte steht in git).
- Am Sessionstart: **zuerst `git fetch github`** und mit `github/master` vergleichen (es wird auf mehreren Rechnern
  gearbeitet, der lokale Stand kann veraltet sein), dann `git log`/`git status` und „Offene Punkte“ im Konzept lesen.
- Diese Datei ist das gemeinsame Gedächtnis aller Rechner (Claudes lokales Gedächtnis ist es nicht): neue
  Arbeitsregeln, Fallstricke und den Projektstand hier pflegen.

## Bauen und testen

```
dotnet build Ferdinand.slnx
dotnet test Ferdinand.slnx
dotnet publish src/Ferdinand.App -c Release -r win-x64 --self-contained -o artifacts/app
dotnet run --project tools/DemoData -- <Ordner>     # fiktive Demodaten (DemoSeeder)
artifacts/app/Ferdinand.exe --demo                  # Demo-Modus (temporär, nichts bleibt erhalten)
dotnet run --project tools/DocBuild                 # Anleitungen als PDF
dotnet run --project tools/TutorialBuild            # Tutorial-Video (docs/tutorial/README.md)
```

- .NET 10 SDK; App-Projekt zielt auf `net10.0-windows10.0.19041.0` (für `Windows.Data.Pdf` im Layout-Editor).
  `TreatWarningsAsErrors` ist an – Warnungen immer beheben. Gemeinsame Einstellungen: `Directory.Build.props`,
  `tests/Directory.Build.props`; gemeinsame Testhilfen in `tests/Ferdinand.TestSupport`.
- Ist das SDK nur benutzerlokal installiert, vor `dotnet` in Bash `DOTNET_ROOT` und `PATH` auf den SDK-Ordner setzen;
  die Debug-EXE startet dann ebenfalls nur mit gesetztem `DOTNET_ROOT` (zum Ausprobieren lieber `publish` nutzen).
- Integrationstests brauchen **Java 17+** und die Mustang-CLI: `tools/validator/get-mustang.ps1` (Jar nicht eingecheckt).
  Mustang meldet bei PDF/A-Fehlern trotzdem Gesamtstatus „valid“ → immer `isCompliant` und die Meldungen prüfen.
- Data-Tests brauchen **SQL Server LocalDB 2019** (Einrichtung in `docs/ENTWICKLUNGSUMGEBUNG.md`, unter Windows 11
  mit NVMe ggf. Registry-Fix + Neustart). Testdatenbanken liefert `tests/Ferdinand.TestSupport/LocalDb.cs` (auch für
  Integrations- und App-Tests): `LocalDb.Rent()` für Tests von Daten und Sperren (Pool, nach dem Test zurückgesetzt –
  `CREATE DATABASE` je Test hat die Suite auf 8 bzw. 14 min auf dem Runner gebracht), `LocalDb.CreateDatabase()` nur
  für Tests von Schema, Rollen und Benutzern. Pool-Reste entfernt der nächste Lauf (älter als 1 h). Manipulationen an gesperrten Daten im Test nur mit kurz abgeschaltetem Sperr-Trigger
  (Beispiel `PdfStorageTests.Tamper`). Momentaufnahmen und Einrichtungsskript neu schreiben:
  `dotnet test tests/Ferdinand.Data.Tests -e FERDINAND_UPDATE_SNAPSHOTS=1`.
- Installer: Inno Setup 6, `installer/Ferdinand.iss`; Release läuft über `.github/workflows/release.yml` (Tag `v*`).
  Version für lokale Builds in `Directory.Build.props`. Probelauf ohne Release:
  `gh workflow run release.yml --ref master -R derolli1976/ferdinand` (GitHub-Release nur bei Tags).

## Fallstricke

- **Gemeinsame Schemaversion:** Ab 7 (0.8.0) tragen SQLite und SQL Server **dieselbe** Nummer (ein Test prüft das).
  Jede Schemaänderung erhöht beide, auch wenn sich nur eine Datenbank ändert. Version 7 (0.8.x) ist ausgeliefert und
  bleibt umstellbar; Version 8 (0.9.0) ist bis zu dessen Release nirgends im Einsatz und darf bis dahin noch ergänzt
  werden (dann Momentaufnahmen und `ferdinand-update-v8.sql` neu schreiben).
- **Prüfstatus und Angebote** (ab Schema 8): Rechnungen „zur Prüfung“/„freigegeben“ bleiben `Draft` (`review_status`);
  Angebote stehen in `invoices` mit `document_type = 'Offer'`. Neue Abfragen auf `invoices` müssen die Belegart
  beachten (Listen, Summen, Nummern, Auswertungen nur Rechnungen). `Invoice.Offer` (Nummer und Datum des Angebots
  einer Rechnung) wird nur beim Lesen ergänzt (`InvoiceMapping.SelectWithOffer`) und nicht gespeichert – wer eine
  Rechnung aus Feldern neu aufbaut (Maske), muss `OfferId` und `Offer` übernehmen, sonst fehlt der Bezug auf PDF und
  im XML. Angebots-PDFs prüft Mustang nur als PDF/A (`PdfACompliant`); als E-Rechnung sind sie absichtlich ungültig.
- **Datenbankschema (SQLite):** Die Struktur einer neuen Datenbank ist per `SchemaCompatibilityTests` gegen
  `tests/Ferdinand.Data.Tests/schema-v8.txt` fixiert. Jede Schemaänderung braucht eine neue Version, eine Migration in
  `SqliteDatabase.EnsureCreated` (vorher Sicherung `ferdinand.db.v<alt>.bak`) und eine neue Momentaufnahme.
  Migrationen: 4 (0.3.0) → 5 → 6 → 7 → 8, getestet mit `schema-v4.db`; 5 → …, mit `schema-v5.db` (von 0.6.0 angelegt);
  6 → …, mit `schema-v6.db` (vom Stand 0.7.0 angelegt, mit Protokoll); 7 → 8, mit `schema-v7.db` (Schema 7, angelegt mit Stand b934fb2).
  Neue Spalten per `ADD COLUMN` müssen beim Anlegen wörtlich gleich und am Ende stehen (Spalten vor den
  Tabellenregeln); Regeln über mehrere Spalten als CHECK an der Spalte. Vor einer neuen Version eine Fixture der
  bisherigen anlegen (mit dem alten Code, z. B. per kurzzeitigem Hilfstest). Nie Migrationen entfernen, solange eine
  Datenbank dieses Standes im Einsatz sein kann – vorher beim Nutzer nachfragen.
- **SQL Server** (Schema `ferdinand`, Version in `schema_info`, Kapitel 3.4 im Konzept): Das Programm führt keine DDL
  aus. Strukturänderungen brauchen eine neue `SqlServerSchema.Version`, ein Update-Skript für die IT
  (`installer/sqlserver/ferdinand-update-v<neu>.sql`, aus `SqlServerSchema.UpdateScriptV…` über `UpdateScript`
  erzeugt, mit `XACT_ABORT` und Versionsprüfung) und neue Momentaufnahmen (`sqlserver-schema-v*.txt`,
  Einrichtungsskript). Vor der Änderung das aktuelle Einrichtungsskript als `tests/Ferdinand.Data.Tests/
  ferdinand-einrichtung-v<alt>.sql` einfrieren (vorhanden: v1, v2, v7) – dagegen wird das Update getestet; die alten
  Momentaufnahmen (`sqlserver-schema-v1.txt`, `-v2.txt`, `-v7.txt`) bleiben. Was ein älteres Update-Skript erzeugt
  (z. B. die Sichten von Schema 7, `ViewBatchesV7`), bleibt eingefroren, sonst ändert sich das eingecheckte Skript.
  Trigger und Sichten im Update per `DROP` + `CREATE` ersetzen (Rechte auf Sichten neu vergeben), und zwar mit
  `guarded: true`: `sqlcmd` ohne `-b` und Management Studio laufen nach einem Fehler mit dem nächsten Batch weiter –
  ohne Wächter liefe z. B. das `DROP TRIGGER` nach der zurückgenommenen Transaktion einzeln. Solche Fälle mit
  `RunScriptContinuing` testen (`RunScript` bricht beim ersten Fehler ab). Nur Sprachmittel von SQL Server 2019 verwenden
  (kein `IS DISTINCT FROM`, kein `RTRIM` mit Zeichenliste).
- Momentaufnahmen nicht parallel zu anderen Schematests neu schreiben: Mit `FERDINAND_UPDATE_SNAPSHOTS=1` können
  Migrationstests fehlschlagen, weil die Datei gerade geschrieben wird – danach normal wiederholen.
- Ohne Internetverbindung dauern die Integrationstests (Mustang) statt ~1,5 min bis zu 30 min (beobachtet 2026-11-26).
- SQL-Server-Testdatenbanken haben absichtlich die Sortierfolge `Latin1_General_100_BIN2`: Textspalten brauchen ein
  ausdrückliches `COLLATE`, und Abfragen auf Systemsichten (`sys.*`, teils `…_CI_AS_KS_WS`) in `CONCAT` o. Ä. ein
  `COLLATE DATABASE_DEFAULT`, sonst „Cannot resolve collation conflict“.
- SQL Server prüft Fremdschlüssel **vor** `AFTER`-Triggern: Das Löschen einer finalisierten Rechnung scheitert ab
  Schema 7 mit Fehler 547 (Summen in `invoice_totals`, ebenso ein PDF in `invoice_documents`), nicht mit
  `invoice_locked` (gewollt, Konzept 3.4).
- Nach UI-Änderungen Bildschirmfotos mit `tools/DocBuild/screenshots.ps1` erneuern. Das Skript sichert die echten
  Benutzereinstellungen und stellt sie danach wieder her.
- UI-Sichtprüfung per PowerShell UI Automation + Screenshot; owned Windows hängen im UIA-Baum unter dem Hauptfenster.
  Falsche XAML-Bindungspfade fallen beim Build nicht auf – nach Umbauten an ViewModels die Fenster ansehen.
- WPF schließt ein Fenster zu Ende, wenn die Behandlung von `Closing` eine Ausnahme wirft (ungespeicherte Eingaben
  wären weg). Rückfragen beim Schließen deshalb immer über `WindowClosing.MayClose` bzw. `ConfirmWith` führen.
- WPF fängt Ausnahmen im Setter einer Bindung still ab (Filter, Suche, Auswahl in Listen): Die Anzeige passt dann nicht
  mehr zu den Daten, ohne Meldung. Datenzugriffe dort mit `DatabaseMessages.IsAccessFailure` fangen und über `_ui.Error`
  melden; erst lesen, dann die Anzeige tauschen. In App-Tests macht `AppTestContext.BreakDatabase()` die
  SQLite-Datenbank unlesbar.
- Ein nicht verwendbares gespeichertes Layout ergibt das Standardlayout mit Begründung
  (`LayoutConfig.FromJson(json, out problem)`) – wer damit Rechnungen erzeugt, muss sie melden. Defektes JSON lässt
  sich im Test nicht über `SenderRepository.SetLayout` speichern (das Protokoll liest das neue JSON); gültiges JSON mit
  unbekanntem `Kind` geht.
- UI-Tests per Maus (Drag & Drop): `SetProcessDpiAwarenessContext(-4)` (Per-Monitor-V2) setzen, sonst passen
  UIA-Koordinaten und `SetCursorPos` bei Bildschirmskalierung nicht zusammen.
- MessageBox-Schaltflächen haben kein Invoke-Pattern; sie erscheinen aber als `Pane` mit Namen „OK“/„Ja“ und lassen
  sich per Mausklick auf ihr Rechteck bestätigen – oder Fenster per `SetForegroundWindow` + `SendKeys "{ENTER}"`.
  Vorher nie ALT als „Eingabe“ senden: Im Dialog aktiviert ALT das Systemmenü, das Enter landet dort.
- PowerShell-5-Skripte mit Umlauten oder „…“ als **UTF-8 mit BOM** speichern.
- Worktree-Isolation des Agent-Tools scheitert hier (Laufwerksbuchstabe groß/klein) → Worktrees selbst neben dem
  Repo anlegen (`<repo>-wt-*`), Mustang-Jar hineinkopieren und die Agents dort arbeiten lassen. Änderungen per Patch
  übernehmen: `git add -A -N` + `git diff --binary` enthält **keine Löschungen/Umbenennungen** – diese mit
  `git diff HEAD --name-status` prüfen und von Hand nachziehen.
- Dateien mit Backslashes (Pfade in C#-Kommentaren, XAML, Inno Setup) nicht per Python-Heredoc ersetzen
  (`\f`, `\e` werden zu Steuerzeichen) – Edit-Werkzeug verwenden.
- Tutorial-Video: Vertonte Schritte liegen in `artifacts/tutorial/ton` (Schlüssel aus Stimme und Text). Nicht ohne
  Grund löschen – die Stimme klingt bei jedem Aufruf anders und kostet. API-Schlüssel nur als Benutzervariable, nie
  ausgeben oder in Dateien schreiben; das Werkzeug liest sie auch, wenn die Shell sie noch nicht kennt (ebenso ffmpeg
  aus dem Benutzer-PATH). Probelauf ohne Kosten: `--anbieter windows`.
  `aufnehmen` und `bauen` (bei geänderten Aktionen oder neuer App) steuern Maus und Tastatur – den Nutzer vorher
  warnen und nie ungeprüft hinter andere Befehle hängen.
- GateGuard (ECC-Plugin) ist für dieses Projekt abgeschaltet (`.claude/settings.json`). Das gilt für Claude Code; unter
  Copilot in VS Code hat der ECC-Hook am 2026-11-30 zunächst jeden Werkzeugaufruf abgelehnt („hook errored“).

## Git

- Commit nur auf Wunsch des Nutzers. Push zu `github` (derolli1976/ferdinand) **und** `digicreate`
  (mwgroup-digicreate/FERDiNAND, GitHub Enterprise Cloud der Firma, Repo `internal`) – zusätzlich, bis feststeht,
  welches Repo führend ist. `origin` (wohldamm) nur auf ausdrücklichen Wunsch.
- Tags immer ausdrücklich pushen (`git push <remote> vX.Y.Z`); jeder `v*`-Tag startet dort die Release-Action.
- `gh` kennt zwei Konten (`gh auth switch`): `derolli1976` für `github`, `ostock_mwgroup` (Admin am Repo, nicht an der
  Organisation) für `digicreate`.
- Einrichtung eines neuen Rechners: `docs/ENTWICKLUNGSUMGEBUNG.md`.
