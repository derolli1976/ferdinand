# FERDInAND – Konzept

FERDInAND („Fakturierung Elektronischer Rechnungen Durch Integrierte Ausgabe Nach DIN EN 16931“) erfasst einfache
Rechnungen kleiner Firmengruppen und gibt sie als ZUGFeRD-Rechnung aus: PDF/A-3 mit eingebettetem XML im Profil
EN 16931 (Comfort).

Dieses Dokument beschreibt den aktuellen Stand und die gültigen Entscheidungen mit Begründung. Es richtet sich an
Entwickler bzw. Claude-Sitzungen, die das Programm weiterentwickeln, und an fachliche Prüfer (Steuerberatung).
Bedienung und Einrichtung stehen in `docs/anleitung/bedienung.md` und `docs/anleitung/einrichtung.md`.

## 1. Zweck und Rahmen

| Thema | Festlegung |
|---|---|
| Einsatz | Windows Terminal Server (Windows Server 2022): Einzelplatz mit SQLite auf einem Netzlaufwerk oder Mehrbenutzerbetrieb (bis 5) mit SQL Server ab 2019 |
| Name | sichtbar immer „FERDInAND“ (Fenster, Meldungen, Installer, Verknüpfungen, Anleitungen, PDF-Ersteller); technische Namen bleiben „Ferdinand“ (`Ferdinand.exe`, Programm- und Datenordner, Setup- und Hilfe-Dateinamen, Namespaces, SQL-Schema `ferdinand`) |
| Format | ZUGFeRD 2.3, Profil EN 16931 (Comfort), Syntax CII, PDF/A-3 |
| Belege | Rechnung (Typ 380); Rechnungskorrektur und Storno eigener Rechnungen (Typ 381) |
| Umfang | höchstens 3 Positionen (Bezeichnung + mehrzeilige Beschreibung), einseitige Rechnungen |
| Preise | je Absendefirma Brutto- (Standard) oder Nettoeinzelpreise |
| Einheiten | feste Auswahlliste, u. a. „1000 Stück“ (Kapitel 4.4) |
| Rechnungsnummer | manuell, eindeutig je Absendefirma |
| Versand | manuell; das Programm vermerkt nur „versendet“ mit Datum |

**Bewusst nicht enthalten:** Artikelstamm (stattdessen Vorschläge aus früheren Rechnungen und „Duplizieren“),
Rabatte/Zuschläge, mehrseitige Rechnungen, E-Mail-Versand, XRechnung (UBL/CIUS), Self-Billing, Mehrbenutzerbetrieb
(es arbeitet immer nur eine Person mit einem Datenbestand).

**Haftung:** Das Programm bildet die Pflichtangaben nach § 14 UStG und die Regeln der EN 16931 nach bestem Wissen
ab. Es ersetzt keine steuerliche Beratung; die fachliche Verantwortung für jede Rechnung bleibt beim Rechnungssteller.

## 2. Architektur

### 2.1 Projekte und Schichten

```
Ferdinand.App (WPF, MVVM) → Ferdinand.Application (Abläufe) → Ferdinand.Output (PDF, XML, Listen)
                                      ↓                                  ↓
                            Ferdinand.Data (SQLite)  →  Ferdinand.Core (Modell, Rechnen, Prüfen)
```

| Projekt | Inhalt |
|---|---|
| `Ferdinand.Core` | Modell (`Invoice`, `SenderCompany`, `Recipient`), `InvoiceCalculator`, `TotalsBlock`, `InvoiceValidator`, `CorrectionRules`, Texte (`TaxTexts`, `PriceTexts`, `CorrectionTexts`), `ArchiveNames`, `CustomerNumbers`, `TextCleaner`, `VatIdFormat`, `Units` |
| `Ferdinand.Data` | `Database` (abstrakt) mit `SqliteDatabase`/`SqliteSchema` und `SqlServerDatabase`/`SqlServerSchema`; SQL-Dialekt `SqlDialect` (`SqliteDialect`, `SqlServerDialect`); Repositories für Rechnungen, Absendefirmen, Empfänger, Einstellungen |
| `Ferdinand.Output` | `InvoicePdfRenderer`, `PdfASanitizer`, `TemplateInspector`, `IEInvoiceWriter`/`ZugferdCsharpWriter`, `InvoiceDocumentGenerator`, `LayoutConfig`, `LayoutSample`, Rechnungsliste (Excel, PDF) |
| `Ferdinand.Application` | `InvoiceWorkflow` (Prüfen, Vorschau, Finalisieren, Integrität, Briefbogen, Layout), `AppSettings`/`SettingsStore`, `SessionLock`, `AdminLock`, `DemoSeeder`/`DemoSession` |
| `Ferdinand.App` | Fenster, ViewModels, `PdfWebView` (WebView2), `PdfRasterizer` (`Windows.Data.Pdf`) |

Die Repositories kennen keine bestimmte Datenbank: Tabellennamen, abweichende SQL-Bausteine (Zeitsortierung, Begrenzung,
JSON, Einfügen mit neuer Id, Fehlerauswertung) liefert `SqlDialect`, Schreibtransaktionen `Database.BeginWrite`
(SQLite: `BEGIN IMMEDIATE`, SQL Server: exklusive Anwendungssperre, Kapitel 3.4).

Rechnen und Prüfen sind UI-unabhängig und per Unit-Test abgedeckt. Native Desktop-App statt lokaler Web-App, weil
sich auf einem Terminal Server sonst mehrere Sitzungen einen Port teilen müssten.

### 2.2 Technik

| Baustein | Version | Lizenz |
|---|---|---|
| .NET / WPF | 10 (LTS); App `net10.0-windows10.0.19041.0`, sonst `net10.0` | MIT |
| ZUGFeRD-csharp, ZUGFeRD.PDF-csharp | 18.0.1 (eingefroren, Kapitel 12) | Apache-2.0 |
| PDFsharp (Paket `PDFsharp-extended`, über ZUGFeRD.PDF-csharp) | 1.3.0 | MIT |
| Microsoft.Data.Sqlite / Dapper | 10.0.15 / 2.1.100 | MIT / Apache-2.0 |
| DocumentFormat.OpenXml (Excel-Export) | 3.5.1 | MIT |
| CommunityToolkit.Mvvm / Microsoft.Web.WebView2 | 8.4.2 / 1.0.4370.26 | MIT / Lizenzbedingungen von Microsoft |
| System.Security.Cryptography.Pkcs | 10.0.15, gepinnt (die Bibliothek zieht sonst eine Version mit Sicherheitslücke nach) | MIT |

Das Windows-Ziel ist für `Windows.Data.Pdf` im Layout-Editor nötig (mindestens Windows 10 1809 / Server 2019).
`TreatWarningsAsErrors` ist an. Die Version steht in `Directory.Build.props`; die Release-Action setzt sie aus dem
Git-Tag. Lizenz des Programms: MIT (`LICENSE`).

### 2.3 Auslieferung

- `dotnet publish … --self-contained -r win-x64`: Laufzeit wird mitgeliefert, keine .NET-Installation auf dem Server.
- Installer (Inno Setup 6, `installer/Ferdinand.iss`): „Nur für mich“ (Standard, ohne Adminrechte,
  `%LOCALAPPDATA%\Programs\Ferdinand`) oder „Für alle Benutzer“ (Admin, `C:\Program Files\Ferdinand`). Bei vorhandener
  Installation zeigt er eine Seite „Update“ und behält Modus und Ordner. Hilfe-PDFs nach `{app}\Hilfe`, Lizenz als
  `LICENSE.txt`; eine `ferdinand.settings.json` aus dem Build wird nie mit ausgeliefert. Nicht signiert (SmartScreen).
- Release: `.github/workflows/release.yml` bei Tag `v*` – Build, alle Tests inkl. Mustang, Anleitungen per
  `tools/DocBuild`, Installer mit `.sha256`.

### 2.4 Speicherorte und Einstellungen

`AppSettings`: Datenbankart (`DatabaseKind`, Standard SQLite), bei SQLite der Datenordner (`ferdinand.db`,
Sitzungssperre), bei SQL Server die Verbindungszeichenfolge (`SqlServerConnectionString`), dazu der Ablageordner (leer
= `<Datenordner>\Ablage`; bei SQL Server optional – nötig bei PDF-Ablage „Datenbank und Datei“ (7.2) – und für alle
Benutzer derselbe Ordner, weil `pdf_path` relativ zur Ablage gespeichert ist). Empfohlen ist ein Netzlaufwerk (zentrale Datensicherung). Beim Laden gilt die erste Datei
mit vollständigen Einstellungen:

1. `ferdinand.settings.json` neben der EXE,
2. `%ProgramData%\Ferdinand\ferdinand.settings.json` (Vorgabe für alle Benutzer bei Installation pro Benutzer),
3. `%APPDATA%\Ferdinand\settings.json` (pro Benutzer).

Ist keine Datei vollständig, gilt die erste lesbare (z. B. eine SQL-Server-Vorgabe der IT ohne Ablage), damit der
Dialog mit der richtigen Datenbankart öffnet. „Datei → Datenbank und Speicherorte…“ speichert immer pro Benutzer
(atomar: Temp-Datei + Move). **Enthält eine Vorgabedatei (1./2.) vollständige Einstellungen, hat die
Benutzereinstellung keine Wirkung.** Eine defekte oder unlesbare Datei wird mit Meldung übersprungen. Änderungen gelten
nach einem Neustart.

**Dialog „Datenbank und Speicherorte“** (`SettingsViewModel`): Einzelplatz (Datenordner) oder Mehrbenutzer (SQL
Server). Die Verbindung erscheint als Felder (`SqlServerConnection`): Server, Datenbank, Verschlüsselung – (a)
verschlüsselt mit Zertifikatsprüfung, (b) verschlüsselt ohne Zertifikatsprüfung (Vorgabe; SQL Server ohne Zertifikat
nutzt ein selbst erzeugtes), (c) unverschlüsselt; immer Windows-Anmeldung, kein `Encrypt=Strict` (erst SQL Server
2022). Weitere Angaben einer Vorgabedatei (z. B. `Connect Timeout`, SQL-Anmeldung) zeigt ein Hinweis; bei unveränderten
Feldern bleibt die Zeichenfolge byte-gleich, sonst werden nur die Felder ersetzt (eine SQL-Anmeldung wird dabei
entfernt). „Verbindung testen“ und das Übernehmen prüfen lesend (`SqlServerErrors.Check`, Zeitlimit 10 s): Anmeldung,
Schema und Version, Rechte `SELECT`/`INSERT`/`UPDATE`/`DELETE` im Schema, Datenstand; bei Fehler „Trotzdem
speichern?“. Ein Wechsel der Datenbankart (in beide Richtungen) wird mit dem Hinweis bestätigt, dass keine Daten
übernommen werden. Weitere Arbeitsordner: `%TEMP%\Ferdinand` (Vorschau-PDFs, beim Start werden Dateien älter als 12 h
gelöscht) und `%LOCALAPPDATA%\Ferdinand\WebView2` (WebView2-Profil; der Programmordner ist meist schreibgeschützt).

### 2.5 Sitzungssperre und Start

`SessionLock` hält `ferdinand.lock` im Datenordner exklusiv offen; `ferdinand.lock.info` zeigt, wer sie seit wann
hält. Bei Absturz gibt das Betriebssystem die Sperre frei. Nur eine Freigabeverletzung (Fehler 32/33) gilt als
„belegt“; andere Fehler (Netzlaufwerk weg) erscheinen als „Datenordner nicht erreichbar“.

Startreihenfolge: Startbild → Einstellungen (ggf. Dialog „Datenbank und Speicherorte“) → Sperre (nur SQLite) →
Datenbank öffnen → Notfall-Datei `pin-reset` auswerten (nur SQLite, 9.4) → Hauptfenster. Bei SQL Server führen
ungültige Verbindungsangaben, ein nicht erreichbarer Server und ein fehlendes oder unpassendes Schema zur Meldung
„Erneut versuchen / Einstellungen ändern / Beenden“ (`ChoiceWindow`, Texte in `DatabaseMessages`). Jede andere
unerwartete Ausnahme beim Start schließt das Startbild, gibt Sperre bzw. Demodaten frei, meldet den Fehler und beendet
das Programm.

Fällt die Datenbank **während der Arbeit** aus (SQL Server: Netzwerkfehler, Zeitüberschreitung, Anmeldung abgelehnt,
Schweregrad ≥ 20; `SqlServerErrors.IsUnavailable`), meldet der zentrale Fehlerhandler „Die Datenbank (…) ist gerade
nicht erreichbar. Die Aktion wurde nicht ausgeführt.“ mit Ursache statt der rohen Meldung. Eine automatische
Wiederverbindung gibt es nicht; der Verbindungspool baut beim nächsten Versuch neu auf.

### 2.6 Demo-Modus

`Ferdinand.exe --demo` startet mit den Demodaten aus `DemoSeeder` in `%TEMP%\Ferdinand\Demo-<zufällig>`; echte
Einstellungen, Daten und Sperre bleiben unberührt. Datumswerte relativ zu heute, Nummern mit dem aktuellen Jahr,
Muster-Briefbögen als eingebettete Ressource. Gelbes Band, „(Demo)“ in allen Fenstertiteln, Wasserzeichen „DEMO“ auf
allen PDFs (8.5), Excel-Liste mit „DEMO“ im Titel; „Datenbank und Speicherorte…“ gesperrt. Beim Beenden wird der Ordner gelöscht;
Reste abgestürzter Sitzungen (ohne gehaltene Sperre) räumt der nächste Demo-Start weg. `tools/DemoData` legt dieselben
Daten dauerhaft an (Bildschirmfotos).

## 3. Datenmodell und Datenbank

### 3.1 Tabellen (`SqliteSchema.cs`)

| Tabelle | Inhalt |
|---|---|
| `senders` | Kürzel, Stammdaten als JSON (`SenderCompany` inkl. Preisart), Briefbogen (BLOB), Layout (JSON) |
| `recipients` | Name (Suche), Stammdaten als JSON, `customer_number` (eindeutig ohne Groß-/Kleinschreibung; maßgeblich, nicht das JSON) |
| `settings` | Schlüssel/Wert für alle Benutzer: `admin_pin` (PBKDF2-Hash), `recipients.highest_customer_number` |
| `invoices` | Rechnungen **und Angebote** (ab Schema 8, `document_type` `Invoice`/`Offer`): Kopf, Status, Art, Preisart, Empfänger-Stand (JSON), Lieferanschrift, Bezug einer Korrektur, Zahlbetrag, Zeitstempel, `pdf_path` (relativ), `pdf_sha256`, `sender_snapshot`; ab Schema 8 außerdem eigene Auftragsnummer (`seller_order_reference`, BT-14), bei Angeboten `valid_until`, `intro_text`, `offer_decision` (`Accepted`/`Rejected`), bei Rechnungen `offer_id` (aus welchem Angebot) und die Prüfung vor dem Finalisieren (`review_status` `InReview`/`Approved`, `approved_fingerprint`, `review_note`) |
| `invoice_lines` | Position 1–3: Bezeichnung, Beschreibung, Menge, Einheit, Einzelpreis, Steuerkategorie, Satz, Befreiungsgrund |
| `audit_log` | Bearbeitungsprotokoll (ab Schema 6): Zeitpunkt (UTC), Benutzer, Rechner, Art (`invoice`, `sender`, `recipient`, `setting`), Id, Bezeichnung zum Zeitpunkt der Aktion, Aktion, Änderungen (JSON); unveränderbar und nicht löschbar (Trigger, Meldung `audit_log_locked`) |
| `invoice_totals` | Summen je Steuergruppe einer finalisierten Rechnung (ab Schema 7): Kategorie, Satz, Netto, USt, Brutto – vom Rechenkern beim Finalisieren in derselben Transaktion geschrieben, für ältere Rechnungen beim Start ergänzt (`CompleteTotals`, mehrere Sitzungen gleichzeitig unschädlich); unveränderlich (Trigger), bei SQL Server zusätzlich durch den Fremdschlüssel vor dem Löschen der Rechnung geschützt. Grundlage für Netto/USt in den Auswertungssichten |
| `user_settings` | Einstellungen je Benutzer (ab Schema 7), Schlüssel `user_name` (ohne Groß-/Kleinschreibung) + `key`: derzeit `invoice_list.columns` (Spalten der Rechnungsliste als JSON: Schlüssel, sichtbar, Breite). Bei SQL Server setzt der Server den Benutzer (`ORIGINAL_LOGIN()`, Vorgabewert und `CurrentUser` im Dialekt), bei SQLite `Database.Actor`. Nicht im Protokoll |

- Beträge, Preise, Mengen als **TEXT in invarianter Kultur** (SQLite würde DECIMAL in `double` wandeln); Datumswerte
  als ISO-Text, Zeitpunkte ISO 8601 mit Offset, sortiert über `julianday`.
- `gross_unit_price` enthält den Einzelpreis in der Preisart der Rechnung (im Code `UnitPrice`, per Alias gelesen);
  `gross_total` ist der Zahlbetrag.
- Die Rechnung speichert eine Kopie des Empfängers; `recipient_id` dient nur der Wiederverwendung (kein FK).
- Beim Finalisieren wird der Stand der Absendefirma als `sender_snapshot` gespeichert – spätere Stammdatenänderungen
  wirken nicht auf alte Rechnungen.
- Eindeutig für Nicht-Entwürfe: `(sender_id, document_type, number)` – Angebote haben einen eigenen Nummernkreis – und
  `pdf_path COLLATE NOCASE` (über beide Belegarten).
- **Prüfung vor dem Finalisieren** ist kein eigener Status: Eine Rechnung „zur Prüfung“ oder „freigegeben“ bleibt
  `Draft` (änderbar, Nummer nicht reserviert; alle Abfragen, Indizes und Trigger mit `status <> 'Draft'` bleiben
  richtig). „Freigegeben“ gilt nur für den Inhalt mit `approved_fingerprint`; so wird nur der freigegebene Stand
  finalisiert (Ablauf in F3). Wer eingereicht und freigegeben hat, steht im Protokoll.
- **Angebote** nutzen `Draft`/`Finalized`/`Sent` als Entwurf/erstellt/versendet; „abgerechnet“ wird nicht gespeichert,
  sondern abgeleitet (eine nicht-Entwurfs-Rechnung mit `offer_id` = Angebot). Angebote sind nie Korrekturen, haben keine
  `invoice_totals` und erscheinen nicht in Rechnungslisten, -suche und -auswertungen (`List(documentType: …)`).
- Regeln über mehrere Spalten (Angebot ⇒ keine Korrektur, kein `offer_id`; Entscheidung nur bei erstellten Angeboten;
  Prüfstatus nur bei Rechnungen) stehen bei SQLite als CHECK an der Spalte (eine Tabellenregel ließe sich nicht per
  `ADD COLUMN` anfügen), bei SQL Server als benannte Tabellenregeln.

### 3.2 Unveränderlichkeit (GoBD)

Trigger sperren Ändern und Löschen von Rechnungen und Positionen, sobald der Status nicht mehr `Draft` ist. Erlaubt
sind nur: `Finalized → Sent` mit gesetztem `sent_at` (ein Versanddatum lässt sich danach nicht mehr ändern) und bei
Angeboten das Setzen, Ändern oder Entfernen von `offer_decision` (ohne jede andere Änderung). Alle übrigen Spalten
stehen in `InvoiceMapping.LockedColumns`; ein Test stellt sicher, dass jede neue Spalte dort landet.
CHECK-Regeln verlangen für Nicht-Entwürfe Nummer, Snapshot, `finalized_at` und Hash. Löschen geht nur bei Entwürfen.

### 3.3 Betrieb und Schemaversion

- **Kein WAL** (Standard-Journal) – WAL ist auf Netzlaufwerken und umgeleiteten Profilen unzuverlässig. Jede
  Verbindung: `synchronous=FULL`, `busy_timeout=5000`, Fremdschlüssel an, kein Pooling.
- **Schemaversion 8** (`PRAGMA user_version`, ab 0.9.0; **ab 7 dieselbe Nummer wie bei SQL Server**).
  `SqliteDatabase.EnsureCreated` legt eine neue Datei in einem Schritt an, öffnet Version 8 und stellt ältere
  Datenbanken nach einer Sicherungskopie `ferdinand.db.v<alt>.bak` um: Version 7 (0.8.x) durch neue Spalten (`ADD
  COLUMN`, wörtlich gleich wie beim Anlegen; alle Belege werden Rechnungen), neuen Sperr-Trigger und Nummernindex je
  Belegart; Version 6 (0.7.x) vorher durch Anlegen von `user_settings` und `invoice_totals`, Version 5 (0.5.1–0.6.x)
  vorher zusätzlich durch `audit_log`, Version 4 (0.3.0) vorher zusätzlich durch Spalte `price_mode` (alle Rechnungen
  brutto). Vorhandene Daten bekommen keine nachträglichen
  Protokolleinträge. Jede andere Version sowie den WAL-Modus lehnt sie mit `IncompatibleDatabaseException` ab
  (Meldung, Programmende).
- `SchemaCompatibilityTests` vergleicht eine neu angelegte und je eine von Version 4 (`schema-v4.db`, SQL von 0.3.0),
  5 (`schema-v5.db`, von 0.6.0 angelegt), 6 (`schema-v6.db`, vom Stand 0.7.0 angelegt, mit Daten und Protokoll) und 7
  (`schema-v7.db`, Schema 7, angelegt mit Stand b934fb2: versendete Rechnung, Korrektur mit Summen, Entwurf, Protokoll,
  Benutzereinstellung) umgestellte Datenbank mit der Momentaufnahme `tests/Ferdinand.Data.Tests/schema-v8.txt`. Version 5 stimmte mit den
  Datenbanken überein, die 0.4.0 über die Kette Version 1 → Migrationen 2–5 angelegt hatte; so bleibt die Datenbank
  auf dem Terminal Server umstellbar.
- **Regel für künftige Änderungen:** Strukturänderung nur mit neuer Schemaversion – **für beide Datenbanken
  gemeinsam**, auch wenn sich nur eine ändert (die andere bekommt dann eine Migration bzw. ein Update-Skript, das nur
  die Version setzt) –, Migration von der Vorversion und neuer Momentaufnahme. Ältere Programme lehnen die Datenbank
  danach ab – alle Benutzer gleichzeitig aktualisieren.

### 3.4 SQL Server (`SqlServerSchema.cs`)

Für den Mehrbenutzerbetrieb (bis 5 Benutzer, SQL Server ab 2019, Kompatibilitätsgrad 150). Schemaversion 8 (ab
0.9.0; gemeinsame Zählung mit SQLite, daher Sprung von 2 auf 7). Die IT stellt um mit Update-Skripten in
`installer/sqlserver/`: `ferdinand-update-v2.sql` (1 → 2, Bearbeitungsprotokoll), `ferdinand-update-v7.sql` (2 → 7)
und `ferdinand-update-v8.sql` (7 → 8: Spalten und Regeln für Angebote, Prüfung und Auftragsnummer, Sperr-Trigger und
Nummernindex neu, Sichten neu samt Leserechten), erzeugt aus `SqlServerSchema.UpdateScriptV2`/`V7`/`V8` über einen
gemeinsamen Aufbau (`UpdateScript`: prüft die Ausgangsversion, `XACT_ABORT`, setzt die Version nur bei Erfolg – bei
v8 geprüft über die neue Sicht `v_angebote` –, sonst vollständig zurückgenommen). `sqlcmd` ohne `-b` und Management
Studio führen nach einem Fehler die folgenden Batches trotzdem aus, dann einzeln und ohne Transaktion. Skripte, die
Vorhandenes entfernen oder ersetzen (ab v8: Sperr-Trigger, Sichten), haben deshalb nach jedem Änderungs-Batch einen
Wächter (`guarded`: ist die Transaktion weg, überspringt `SET NOEXEC ON` alle weiteren Schritte); v2 und v7 legen nur
an und bleiben wortgleich wie veröffentlicht. Getestet gegen die eingefrorenen
Einrichtungsskripte `tests/Ferdinand.Data.Tests/ferdinand-einrichtung-v1.sql`, `-v2.sql` und `-v7.sql` sowie deren
Momentaufnahmen (`sqlserver-schema-v1.txt`, `-v2.txt`, `-v7.txt`); auch die Kette 1 → 2 → 7 → 8. Die Sichten von
Schema 7 sind für `UpdateScriptV7` eingefroren (`ViewBatchesV7`). Trigger und Sichten ersetzt das Update per `DROP`
und `CREATE` (die Momentaufnahme vergleicht ihren Text). Installer (`SQL\`) und Release liefern alle Skripte aus.

- **Eigenes Schema `ferdinand`** in einer beliebigen, auch geteilten Datenbank; alle Abfragen nennen es ausdrücklich
  (`SqlDialect.Table`). Tabellen und Spalten wie bei SQLite, Beträge und Zeitpunkte als Text.
- **Einrichtung nur durch die IT:** `installer/sqlserver/ferdinand-einrichtung.sql` (wird aus `SqlServerSchema.SetupScript`
  erzeugt, ein Test vergleicht beide; UTF-8 mit BOM für `sqlcmd`). Das Skript bricht ab, wenn Schema oder Rolle schon
  existieren, und legt die Rolle `ferdinand_benutzer` an: Lesen/Schreiben im Schema, keine DDL, `schema_info`
  schreibgeschützt. Das Programm führt nie DDL aus; `SqlServerDatabase.EnsureCreated` prüft nur Schema und Version
  (`schema_info`) und meldet sonst „Einrichtungsskript“ bzw. „Update-Skript“ (`IncompatibleDatabaseException`).
- **Auswertungssichten** (ab Schema 7, nur SQL Server; `SqlServerSchema.ViewBatches`): `v_rechnungen`,
  `v_rechnungssummen`, `v_positionen` (ab Schema 8 nur Rechnungen; `v_rechnungen` mit `pruefstatus`, `auftragsnummer`
  und `angebot_id` am Ende), `v_empfaenger`, `v_absendefirmen`, ab Schema 8 `v_angebote` (mit `gueltig_bis`,
  `entscheidung` und abgeleitetem `abgerechnet`) und `v_angebotspositionen` – deutsche Spaltennamen, JSON-Inhalte als
  einzelne Spalten (`JSON_VALUE`), Datum/Zeitpunkt/Betrag per `TRY_CONVERT` als `date`, `datetimeoffset(7)`,
  `decimal`; Status, Art und Preisart als deutscher Text; Einheit als Bezeichnung (aus `Units.All`) und Code;
  Netto/USt aus `invoice_totals` (Entwürfe ohne). Korrekturen/Stornos positiv wie gespeichert. Rolle
  `ferdinand_auswertung`: nur `SELECT` auf die Sichten (Besitzverkettung, keine Rechte an den Tabellen). Die Sichten
  sind die stabile Schnittstelle für andere Anwendungen; Änderungen daran nur abwärtsverträglich (Spalten anfügen).
- **Sortierfolge je Spalte ausdrücklich**, unabhängig von der Datenbank: `Latin1_General_100_CS_AS`, nur Kundennummer
  und Ablagepfad `…_CI_AS` (wie `COLLATE NOCASE`). Suchen (`LIKE`) ohne Groß-/Kleinschreibung über `SearchText`.
- **Sperr-Trigger** als `AFTER`-Trigger mit `THROW 50001, 'invoice_locked'`; der Vergleich der gesperrten Spalten
  (`InvoiceMapping.LockedColumns`, gemeinsam mit SQLite) ist byteweise (`varbinary` + `INTERSECT`), sodass auch
  Groß-/Kleinschreibung, Leerzeichen am Ende und NULL ↔ Wert als Änderung gelten (`IS DISTINCT FROM` gibt es erst ab 2022).
- **PDFs** in `invoice_documents` (nur Einfügen, Ändern/Löschen sperrt ein Trigger), gespeichert in derselben
  Transaktion wie das Finalisieren (`MarkFinalized(…, pdf)`). Ohne Datei bleibt `pdf_path` leer; der eindeutige Index
  zählt NULL nicht mit. SQLite speichert keine PDFs. Der Fremdschlüssel auf `invoices` kaskadiert bewusst nicht: Eine
  Rechnung mit PDF lehnt SQL Server schon über den Fremdschlüssel ab (Fehler 547, geprüft vor den `AFTER`-Triggern),
  ohne PDF greift `trg_invoices_no_delete`. Ein `INSTEAD OF DELETE`-Trigger ist wegen der Kaskade von
  `invoice_lines` nicht möglich.
- **Schreiben:** `BeginWrite` nimmt eine exklusive Anwendungssperre (`sp_getapplock`, Ende der Transaktion, 5 s
  Wartezeit, danach `DatabaseBusyException`) – wie bei SQLite schreibt immer nur eine Sitzung, Deadlocks entfallen.
- Fehler: eindeutige Indizes über Fehler 2601/2627 und den Indexnamen (Meldungstext hängt von der Serversprache ab).
- Neue Id über `SCOPE_IDENTITY()` (`OUTPUT` ohne `INTO` ist bei Tabellen mit Triggern verboten); höchste Kundennummer
  mit `TRY_CAST`; Dezimaltexte ohne `RTRIM` mit Zeichenliste (erst ab 2022).
- **Bearbeitungsprotokoll** `audit_log`: Zeitpunkt (`SYSDATETIMEOFFSET`, UTC-Text), Benutzer (`ORIGINAL_LOGIN()`,
  auch unter `EXECUTE AS` der echte Login) und Rechner (`HOST_NAME()`) setzt der Server als Vorgabewert; ein Trigger
  lehnt Einträge mit anderem Benutzer ab (`THROW 50002, 'audit_log_locked'`), ein zweiter Ändern und Löschen. Die
  Rolle darf nur lesen und anfügen (`DENY UPDATE, DELETE`).
- Momentaufnahmen der Struktur: `tests/Ferdinand.Data.Tests/sqlserver-schema-v1.txt` (Stand 0.6.x, für den
  Update-Test), `…-v2.txt`, `…-v7.txt` und die aktuelle `…-v8.txt`. Neu schreiben (auch Einrichtungs- und Update-Skript) mit Umgebungsvariable
  `FERDINAND_UPDATE_SNAPSHOTS=1`.

### 3.5 Mehrbenutzerbetrieb

Gilt für beide Datenbanken gleich (bei SQLite verhindert die Sitzungssperre ohnehin eine zweite Sitzung).

- **Konfliktprüfung beim Speichern** (optimistisch, ohne Schemaänderung): Entwürfe über `InvoiceRepository.Fingerprint`
  des geladenen bzw. zuletzt gespeicherten Stands (`UpdateDraft(…, expectedFingerprint)` gibt den neuen zurück),
  Stammdaten über `updated_at` (`RowVersion` in `SenderCompany`/`Recipient`, nicht im JSON). Geprüft wird in der
  Schreibsperre. Absendefirmen: Stammdaten, Briefbogen und Layout teilen sich einen Stand.
- **Ausnahmen:** `ConcurrencyConflictException` (inzwischen geändert, nichts gespeichert), `RecordDeletedException`
  (gelöscht, erbt von `KeyNotFoundException`), `InvoiceLockedException` (inzwischen finalisiert).
- **Datenstand** (`DataLevel`, Schlüssel `program.data_level` in `settings`): wird nur erhöht, wenn eine Version Daten
  schreibt, die ältere nicht verstehen. Jedes Programm trägt beim Start seinen Stand ein, wenn er höher ist; Programme
  mit niedrigerem Stand werden abgelehnt („Bitte Ferdinand aktualisieren“). Unabhängig von der Schemaversion.
- **Finalisieren** prüft dreimal: die Maske vor der Rückfrage, `InvoiceWorkflow.Finalize(id, expectedFingerprint)` vor
  dem Erzeugen des PDFs und `MarkFinalized` in der Schreibsperre. Finalisiert wird nur der Stand, den die Maske gespeichert hat.
- **Empfänger aus der Rechnungsmaske:** Der Stamm wird nur aktualisiert, wenn die Maske gegenüber ihrem Ausgangsstand
  geändert wurde (dann mit Konfliktprüfung); die Rückfrage „umbenennen?“ nur bei einer Namensänderung in dieser Maske.
- **Einstellungen:** `AppSettings.DatabaseKind` (Standard SQLite) und `SqlServerConnectionString` (Dialog siehe 2.4);
  `OpenDatabase()` (Anlegen/Prüfen, dann Datenstand); Sitzungssperre und Notfall-Datei `pin-reset` nur bei SQLite.
  Statuszeile und Info-Fenster zeigen bei SQL Server „SQL Server Server / Datenbank“ statt des Datenordners.
- **Aktualisieren beim Aktivieren** des Hauptfensters: höchstens alle 2 s, nicht bei offenem modalem Fenster; Fehler
  dabei werden still übergangen (F5 meldet sie), damit keine Meldungsschleife entsteht.

### 3.6 Bearbeitungsprotokoll (`Audit.cs`)

Jede ändernde Aktion schreibt **in derselben Transaktion** wie die Änderung einen Eintrag in `audit_log`
(`AuditLog.Write`): scheitert die Änderung (Konflikt, Sperre, Fehler), gibt es keinen Eintrag; scheitert der Eintrag,
wird die Änderung zurückgenommen. Beide Datenbanken, gleicher Code.

- **Wer:** SQLite – `Database.Actor` (Standard `AuditActor.Current`: `DOMÄNE\Benutzer`, Rechner = RDP-Client aus
  `CLIENTNAME`, sonst Rechnername). SQL Server – der Server setzt Zeitpunkt, Login und Rechner (3.4); das Programm
  schreibt diese Spalten dort nicht (`SqlDialect.ServerSetsAuditActor`). Damit `HOST_NAME()` auf dem Terminal Server den
  RDP-Client liefert statt des Servers, setzt `SqlServerDatabase` die `WorkstationID` der Verbindung auf den Rechner
  von `AuditActor.Current` (sofern die Verbindungszeichenfolge keine eigene hat; der Wert kommt wie bei SQLite vom
  Client). Demodaten und Demo-Modus nutzen den erfundenen Bearbeiter `MUSTER\mmuster` (`DemoSeeder.DemoActor`), nie den
  echten Login.
- **Wann:** immer in UTC (SQLite `DbText.Time(UtcNow)`, SQL Server `SYSDATETIMEOFFSET` → Stil 127): als Text richtig
  sortiert, auch über die Zeitumstellung; die Anzeige rechnet in Ortszeit um.
- **Bezeichnung** höchstens 400 Zeichen (Spalte bei SQL Server), längere werden mit „…“ gekürzt – sonst würde der
  Eintrag und mit ihm die Änderung scheitern (z. B. Empfänger mit sehr langem Namen).
- **Was:** neutrale Feldschlüssel mit altem und neuem Wert als Text (`AuditChange`, JSON `[{f,o,n}]`), ermittelt aus
  der JSON-Form beider Stände (`AuditDiff`; Arrays mit Index, z. B. `Lines[0].Quantity`, `Recipient.Address.Name`).
  Übersetzung in deutsche Feldnamen erst in der Oberfläche (L3). Speichern ohne Unterschied: kein Eintrag.

| Art (`entity`) | Aktion (`action`) | Änderungen |
|---|---|---|
| `invoice` | `created`, `duplicated` (Feld `Source` = Vorlage), `cancellation_created`, `correction_created`, `external_correction_created` | alle gesetzten Felder (neu) |
| `invoice` | `updated` | geänderte Felder; ohne Status, Zeitstempel, Snapshot, PDF-Daten |
| `invoice` | `deleted` | alle Felder des gelöschten Entwurfs (alt) |
| `invoice` | `finalized` | `GrossTotal`, `PdfSha256`, `PdfPath`, `PdfInDatabase` |
| `invoice` | `sent`, `file_restored` | `SentAt` bzw. `PdfPath` |
| `sender` | `created`, `updated` | Stammdatenfelder |
| `sender` | `template_set`, `template_removed` | `Template.FileName`, `.Size`, `.Sha256` – nie der Inhalt |
| `sender` | `layout_changed` | `Layout.<Feld>` |
| `recipient` | `created` (mit vergebener Kundennummer), `updated`, `deleted` | Stammdatenfelder |
| `setting` | `setting_changed` (Bezeichnung = Schlüssel) | alter/neuer Wert; `admin_pin` nur als „•••“ |

Bezeichnung (`label`) zum Zeitpunkt der Aktion: Rechnungsnummer bzw. „Entwurf ohne Nummer“, Kürzel der Firma, Name
und Kundennummer des Empfängers. Interne Merker (höchste Kundennummer, Datenstand) und die interne Verknüpfung
`RecipientId` werden nicht protokolliert. Änderungen stehen in der Reihenfolge des Modells; bei Anlage und Löschen
entfallen leere Werte und „false“.

**Lesen:** `AuditRepository.ForEntity` (Historie), `Latest` (letzter Eintrag je Datensatz), `Search(AuditFilter)`
(Zeitraum als UTC-Text verglichen, Benutzer, Art, Text in Bezeichnung und Änderungen; neueste zuerst, höchstens 5000),
`Users`.

**Oberfläche** (`AuditTexts` übersetzt Aktionen, Feldschlüssel und Werte; unbekannte Schlüssel erscheinen roh):

- Rechnungsmaske, Absendefirmen, Empfänger: „Zuletzt bearbeitet von DOMÄNE\Benutzer am …“ und der aufklappbare Block
  „Bearbeitungshistorie (n Einträge)“ (`HistoryView`, `HistoryViewModel`; neueste zuerst, je Eintrag „Feld: alt → neu“).
  Aktualisiert nach Laden, Speichern, Neuladen bei Konflikt und bei Firmen nach Briefbogen/Layout. Ohne Einträge:
  „vor Einführung des Protokolls angelegt“. Die Historie zählt in der Maske nicht als ungespeicherte Änderung.
- Rechnungsliste: Spalte „Zuletzt bearbeitet“ (Benutzer ohne Domäne, Datum). Spalten je Benutzer wählbar (Kapitel 9).
- „Datei → Protokoll…“ (`AuditLogWindow`): Filter Zeitraum (vorbelegt: letzte 30 Tage), Benutzer, Art, Suche; Liste
  mit Kurzfassung der Änderungen, darunter alle Änderungen des markierten Eintrags; Excel-Export der gefilterten
  Einträge (`AuditLogExcel`, eine Zeile je Eintrag, Änderungen mehrzeilig). Lesend, ohne Admin-PIN.

## 4. Rechenlogik (`InvoiceCalculator`)

Kaufmännische Rundung (`MidpointRounding.AwayFromZero`) auf 2 Stellen; Preise im XML mit höchstens 4 Stellen.

### 4.1 Positionswert

```
Positionswert = round2(Menge × Einzelpreis)     (in der Preisart der Rechnung; Spalte „Gesamt“)
```

Menge und Preis beziehen sich auf die erfasste Einheit: Bei „1000 Stück“ zählt die Menge Tausender, der Preis gilt je
1000 Stück (25 Tsd. Stk à 12,50 € = 312,50 €).

### 4.2 Bruttopreise (Standard)

Je Steuergruppe (Kategorie + Satz) wird das Brutto summiert und zerlegt (`SplitGross`):

1. `Steuer₀ = round2(Brutto × Satz / (100 + Satz))`, `Netto₀ = Brutto − Steuer₀`.
2. Unter `Netto₀`, `Netto₀ − 0,01`, `Netto₀ + 0,01` wird eines gesucht mit `Netto + round2(Netto × Satz) = Brutto`.
3. Gibt es keins: `Netto₀` mit `Steuer = round2(Netto₀ × Satz)` (BR-CO-17); die Differenz gleicht der
   **Rundungsbetrag BT-114** aus. Der Zahlbetrag (BT-115) ist damit immer exakt das erfasste Brutto.

Beispiel 19 %, 1,22 € brutto: 1,03 + 0,20 = 1,23 und 1,02 + 0,19 = 1,21 – kein Kandidat geht auf. Ergebnis: Netto
1,03 €, USt 0,20 €, Summe 1,23 €, Rundungsbetrag −0,01 €, Zahlbetrag 1,22 €. Das betrifft etwa jeden sechsten
Bruttobetrag; die ausgewiesene USt liegt dann 1 Cent über der im Brutto enthaltenen (steuerliche Bewertung: Kapitel 13).

**Verteilung:** Das Gruppennetto wird anteilig zum Brutto auf die Positionen verteilt (BT-131), der Cent-Rest kommt
auf die größte Position. So gilt Σ Positionsnetto = BT-106 (BR-CO-10).

### 4.3 Nettopreise

```
Positionsnetto = round2(Menge × Nettopreis)                    (BT-131)
Gruppensteuer  = round2(Σ Positionsnetto der Gruppe × Satz)    (BT-117)
Zahlbetrag     = Σ Netto + Σ Steuer = BT-112 = BT-115           (kein Rundungsbetrag)
```

### 4.4 Einheiten und Preisbasis (BT-149)

| Schlüssel | `STK` | `TSD` | `STD` | `TAG` | `KG` | `M` | `M2` | `L` | `PAU` |
|---|---|---|---|---|---|---|---|---|---|
| Anzeige | Stk | Tsd. Stk | Std | Tag | kg | m | m² | l | pauschal |
| UN/ECE | H87 | H87 | HUR | DAY | KGM | MTR | MTK | LTR | LS |
| Faktor | 1 | 1000 | 1 | 1 | 1 | 1 | 1 | 1 | 1 |

Im XML steht die Menge in UN/ECE-Einheiten (25 Tsd. Stk → 25 000 H87). Bei **Bruttopreisen** bestimmt `PriceFor`
Nettopreis (BT-146) und Basismenge (BT-149) so, dass die Nachrechnung `round2(Preis × Menge / Basis)` beim Empfänger
exakt das Positionsnetto ergibt: ab der natürlichen Basis (1 bzw. 1000) bis zu sechsmal verzehnfacht, Rückfallebene
Basis = Menge und Preis = Positionsnetto. Beispiel: 12 500 Stk à 0,0279 € brutto – ein 4-stelliger Stückpreis wiche um
0,57 € ab, daher höhere Basis. Das PDF zeigt den erfassten Einzelpreis.

Bei **Nettopreisen** steht der erfasste Einzelpreis unverändert im XML (Basis 1 bzw. 1000): Die Nachrechnung geht per
Konstruktion auf, und XML und PDF zeigen denselben Preis. Ein zurückgerechneter Preis ginge oft ebenfalls auf, wiche
aber ab (57,556 Tsd. Stk à 12,35 € = 710,82 € ergäbe 12,3501) – Empfänger, die den Preis gegen die Bestellung prüfen,
sähen eine Differenz.

### 4.5 Grenzen

Menge > 0 und ≤ 999 999 999 (max. 4 Nachkommastellen); Einzelpreis ≥ 0 (max. 4 Stellen); Positionswert
≤ 999.999.999,99 €; Steuersatz bei S > 0 und < 100 % (max. 2 Stellen, über 30 % Hinweis); Zahlbetrag > 0. Negative
Mengen und Preise sind ausgeschlossen; ein Überlauf wird als Prüffehler gemeldet statt abzustürzen.

## 5. Steuerfälle

Die Kategorie wird je Position gewählt. Für alle Kategorien außer S ist ein Hinweistext vorbelegt (änderbar); er geht
als BT-120 ins XML und wird unter dem Summenblock gedruckt. Verschiedene Texte einer Gruppe werden mit „; “ verbunden.

| Fall | Kat. | Satz | VATEX (BT-121) | Zusätzliche Pflichten |
|---|---|---|---|---|
| Regel-/ermäßigter Satz | `S` | z. B. 19 / 7 | – | – |
| Steuerfrei (§ 4 UStG) | `E` | 0 | – | Hinweistext |
| Reverse Charge (§ 13b UStG) | `AE` | 0 | VATEX-EU-AE | USt-IdNr. des Empfängers |
| Innergemeinschaftliche Lieferung | `K` | 0 | VATEX-EU-IC | USt-IdNr. von Empfänger und Absendefirma; Lieferland anderer EU-Staat |
| Ausfuhr Drittland | `G` | 0 | VATEX-EU-G | Lieferland außerhalb der EU |
| Nicht steuerbar | `O` | 0 | VATEX-EU-O | nicht mit anderen Kategorien mischbar; Handelsregisternummer Pflicht; keine USt-IdNr. im XML (BR-O-02) |

**Allgemeine Pflichtangaben** (`InvoiceValidator`): Absendefirma mit USt-IdNr. oder Steuernummer (§ 14 Abs. 4 Nr. 2
UStG), mit USt-IdNr. oder Handelsregister (BR-CO-26) und gültiger IBAN (mod 97, auch bei Korrekturen); Leistungsdatum
oder vollständiger Leistungszeitraum (§ 14 Abs. 4 Nr. 6 UStG); vollständige Anschriften mit Ländercode nach ISO 3166
(„UK“ → Hinweis auf „GB“); USt-IdNr. im Format `^[A-Z]{2}[A-Z0-9]{2,12}$` (normalisiert, nur die Form, BR-CO-09).
Ein hinterlegtes Handelsregister wird immer als BT-30 geschrieben.

**Lieferanschrift:** Das XML enthält immer eine (BG-15, abweichende oder ersatzweise Rechnungsanschrift) – Pflicht bei
K (BR-IC-12) und Umgehung eines Fehlers in ZUGFeRD-csharp 18.0.1 bei reinem Leistungszeitraum. Im PDF steht sie nur,
wenn sie abweicht, als Zeile unter den Positionen.

**Zahlungsbedingung (BR-CO-25):** Fehlen Fälligkeit und Zahlungsbedingung, gilt in PDF und XML „Zahlbar sofort ohne
Abzug.“ bzw. bei Korrekturen der Erstattungshinweis; die gespeicherte Rechnung bleibt unverändert.

## 6. Storno und Rechnungskorrektur

Beide sind im XML **Typ 381** mit positiven Beträgen und Bezug auf die Ursprungsrechnung (BT-25/26). Auf dem PDF
steht „Stornorechnung“ bzw. „Rechnungskorrektur“ (Nummer: „Storno-Nr.“/„Korrektur-Nr.“). **„Gutschrift“ steht
nirgends** – das bedeutet im deutschen Umsatzsteuerrecht Self-Billing (`CorrectionTexts`).

| Art | Entstehung | Regeln |
|---|---|---|
| Storno | „Stornieren“ | nur ohne bisherige finalisierte Korrektur; alle Positionen und die Preisart unverändert; derselbe Empfänger (Name, Anschrift, USt-IdNr.) |
| Teilkorrektur | „Rechnungskorrektur“ | je Steuergruppe: Σ finalisierte Korrekturen (brutto) ≤ Brutto der Ursprungsrechnung; nur deren Steuergruppen; abweichender Empfängername → Hinweis |
| Korrektur Altrechnung | „Korrektur Altrechnung…“ | Nummer und Datum der Ursprungsrechnung frei und Pflicht; keine Betragsprüfung; Preisart der Absendefirma |

Für Korrekturen mit Bezug (`CorrectionRules`) gilt außerdem: Ursprung ist eine finalisierte Rechnung (keine Korrektur)
derselben Absendefirma mit derselben Preisart; das Korrekturdatum liegt nicht davor; BT-25/26 werden beim Finalisieren
aus der Ursprungsrechnung übernommen. Art, Bezug und Storno-Kennzeichen setzt nur das Anlegen (`UpdateDraft` ändert
sie nicht). Entwürfe zählen nirgends mit; nach einem Storno ist keine weitere Korrektur möglich; Korrekturen sind
weder duplizier- noch korrigierbar. Die Betragsgrenze wird live in der Maske und beim Sperren in derselben Transaktion
erneut geprüft.

- Korrekturen übernehmen weder Zahlungsziel noch Freitext; vorbelegt ist der Erstattungshinweis „Den Betrag
  erstatten wir Ihnen auf Ihr Konto bzw. verrechnen ihn mit offenen Rechnungen.“ Das XML enthält keine
  Zahlungsanweisung auf das eigene Konto.
- Korrekturen aktualisieren den Empfänger-Stamm nicht (sonst überschriebe ein Storno die aktuelle Anschrift).
- Ein Storno erhält eine eigene Nummer aus dem normalen Nummernkreis der Absendefirma.
- Nachberechnungen (höherer Betrag) sind keine Korrektur, sondern eine neue Rechnung mit Bezug im Freitext.
- **Korrekturstand** (`CorrectionRules.StateOf`): „storniert“, sobald ein Storno finalisiert ist; „vollständig
  korrigiert“, wenn die Korrekturen das Brutto erreichen; sonst „teilweise korrigiert“.

## 7. Workflow und Status

```
Entwurf ──Finalisieren──▶ Finalisiert ──als versendet markieren──▶ Versendet
   ▲ Vorschau jederzeit          │
   └── Duplizieren / Storno / Rechnungskorrektur erzeugen neue Entwürfe

mit Prüfung (Einstellung der Absendefirma):
Entwurf ──einreichen──▶ zur Prüfung ──freigeben──▶ freigegeben ──Finalisieren──▶ Finalisiert
   ▲                        │  ▲                        │
   └──── zurückweisen ──────┘  └──── Änderung ──────────┘   (zurückweisen auch aus „freigegeben“)
```

### 7.0 Prüfung vor dem Finalisieren (Vier-Augen-Prinzip)

Je Absendefirma einschaltbar (`SenderCompany.RequireReview`, Vorgabe aus; „Absendefirmen → Rechnungen“). Gilt für
Rechnungen, Korrekturen und Stornos, nicht für Angebote. Der Prüfstatus ist kein eigener Status: Die Rechnung bleibt
`Draft` und änderbar (Kapitel 3.1).

- **Einreichen** (`InvoiceRepository.SubmitForReview`, Maske „Zur Prüfung einreichen“, speichert vorher): nur ohne
  laufende Prüfung; entfernt einen früheren Vermerk.
- **Freigeben** (`Approve`, Maske „Freigeben…“ mit Bestätigung): nur aus „zur Prüfung“; speichert den
  Inhalts-Fingerabdruck (`ContentFingerprint`: ohne Prüf- und Entscheidungsfelder). Vorerst darf jeder freigeben, auch
  die eigene Einreichung – dann zeigt die Maske einen gelben Hinweis und die Bestätigung eine Warnung.
- **Zurückweisen** (`Reject`, Maske „Zurückweisen…“): Grund ist Pflicht, die Rechnung wird wieder normaler Entwurf;
  die Maske zeigt „Zurückgewiesen von … am …: Grund“. Auch eine Freigabe lässt sich zurückweisen.
- **Ändern:** in „zur Prüfung“ direkt erlaubt (Status bleibt). Speichern einer freigegebenen Rechnung mit anderem
  Inhalt setzt sie in derselben Transaktion zurück auf „zur Prüfung“ (`WithdrawStaleApproval`, im Protokoll als
  Feldänderung „Prüfstatus“).
- **Finalisieren** nur aus dem freigegebenen, seitdem unveränderten Stand: geprüft in der Maske, im Workflow und
  endgültig in `MarkFinalized(requireApproval)` innerhalb der Schreibsperre.
- Alle Schritte mit Konfliktprüfung (Fingerabdruck) und im Protokoll (`review_submitted`, `review_approved`,
  `review_rejected`); wer eingereicht hat, liest die Maske dort ab (`AuditRepository.CurrentUser` für den Vergleich:
  bei SQL Server `ORIGINAL_LOGIN()`).
- Rechnungsliste: Status „Zur Prüfung“ bzw. „Freigegeben“ statt „Entwurf“, beides auch als Filter.

### 7.1 Prüfen

`InvoiceValidator`, `CorrectionRules` und Nummernprüfung liefern **Fehler** (blockieren das Finalisieren) und
**Hinweise** (`IssueSeverity.Warning`, blockieren nicht; gelb in der Maske und in der Bestätigung vor dem
Finalisieren). Hinweise: Steuersatz über 30 %, Fälligkeit vor dem Rechnungsdatum, Rechnungsdatum mehr als ein Jahr
zurück oder mehr als 30 Tage voraus, Teilkorrektur an anderen Empfängernamen, Preisart nach Firmenwechsel.

- **Rechnungsnummer:** Pflicht beim Finalisieren, höchstens 40 Zeichen aus `A–Z a–z 0–9 - _ . /` und Leerzeichen,
  eindeutig je Absendefirma. Nummern, die denselben Dateinamen ergäben („A/1“ und „A_1“, „re-7“ und „RE-7“), meldet
  die Maske live.
- **Texte:** Steuerzeichen bereinigt die Maske still (`TextCleaner`: Tab → Leerzeichen, U+000B/U+000C →
  Zeilenumbruch, übrige entfallen); der Validator prüft zusätzlich jedes Feld auf gültige XML-Zeichen.
- **Vorschau als Prüfung:** Überlauf, Überlappung oder „Vorschau nicht möglich“ (z. B. defekter Briefbogen)
  blockieren das Finalisieren, nicht das Speichern.

### 7.2 Finalisieren (`InvoiceWorkflow.Finalize`)

1. **Prüfen** des gespeicherten Entwurfs (Absendefirma und Ursprungsrechnung werden einmal geladen).
2. **Erzeugen:** gespeicherten Briefbogen erneut prüfen (`TemplateInspector`), rendern (Überlauf/Überlappung →
   Abbruch), bereinigen, PDF/A-3 mit XML, SHA-256. Jede Ausnahme wird zur Meldung, bevor eine Datei geschrieben ist.
3. **Ablegen** nach `<Ablage>\<Firma>\<Jahr>\<Nummer>.pdf`. `<Firma>` = Kürzel (max. 20 Zeichen, in
   Ablage-Schreibweise eindeutig), ersatzweise Firmenname; Namensteile über `ArchiveNames.SafeName` (ungültige
   Zeichen → `_`, max. 60 Zeichen, reservierte Namen wie `NUL`/`COM1` mit `_` davor). Eigene Zwischendatei je
   Schreibvorgang (`<Ziel>.<zufällig>.tmp`, `CreateNew`, `Flush(true)`), `Move` ohne Überschreiben, schreibgeschützt,
   zurücklesen und Hash vergleichen. Fremde Zwischendateien werden nie angefasst (gleichzeitiges Finalisieren auf
   denselben Zielpfad); Reste nach einem Absturz bleiben liegen und entfernt bei Bedarf ein Administrator. **Die Ablage
   überschreibt nie:** Eine vorhandene Datei wird nur bei identischem Hash übernommen, sonst Abbruch mit Hinweis für
   den Administrator – hat eine andere Sitzung den Dateinamen gerade finalisiert, lautet die Meldung „bereits
   vergeben“ bzw. „derselbe Dateiname wie Rechnung …“.
4. **Sperren** (`MarkFinalized`, `BEGIN IMMEDIATE`): Prüfsumme des Entwurfsstands (`Fingerprint`) vergleichen – nur
   der Stand, aus dem das PDF erzeugt wurde, wird gesperrt; bei Korrekturen die Betragsgrenze erneut prüfen;
   relativen Pfad, Hash, Snapshot und Zeitpunkt speichern, bei SQL Server das PDF in `invoice_documents` (dieselbe
   Transaktion). Schlägt das fehl, wird die eben geschriebene Datei entfernt – bei unklarem Commit nur, wenn die
   Rechnung sicher noch Entwurf ist.

Der Pfad wird **relativ** gespeichert, damit die Ablage umziehen kann. `ResolveArchivePath` liefert nur Pfade
unterhalb der Ablage mit Endung `.pdf`; nur solche werden geöffnet oder gedruckt.

**PDF-Ablage** (`PdfStorage`, Schlüssel `pdf_storage` in `settings`, gilt für alle Benutzer, „Datei → PDF-Ablage (alle
Benutzer)…“ nur bei SQL Server sichtbar, Admin-PIN): SQLite immer **Datei**; SQL Server **Datenbank und Datei**
(Vorgabe) oder **nur Datenbank**. Bei „nur Datenbank“ entfällt Schritt 3, der relative Pfad wird trotzdem gespeichert
(eindeutige Dateinamen bleiben reserviert, eine spätere Datei landet an der richtigen Stelle); die Ablage ist dann in den
Einstellungen optional. Bei „Datenbank und Datei“ ohne Ablage bricht das Finalisieren mit Hinweis ab. Bei SQL Server
gilt nur die angegebene Ablage (kein Rückfall auf `<Datenordner>\Ablage`).

**Abbruch zwischen Ablegen und Sperren:** Die ZUGFeRD-Erzeugung ist nicht deterministisch (Zeitstempel), die
Übernahme bei gleichem Hash greift daher praktisch nie. Die Restdatei muss ein Administrator entfernen; danach erneut
finalisieren.

### 7.3 Nach dem Finalisieren

- **Maßgebliches PDF** (`InvoiceWorkflow.LoadPdf`): das PDF in der Datenbank, sonst (SQLite, vor M4b finalisiert) die
  Ablagedatei – jeweils nur bei unverändertem SHA-256. Ein verändertes PDF in der Datenbank wird nie verwendet, auch
  wenn die Datei noch stimmt.
- **PDF öffnen, Drucken:** aus der Datenbank als schreibgeschützte temporäre Kopie
  (`%TEMP%\Ferdinand\Kopien\<zufällig>\<Nummer>.pdf`, nach 12 h beim Start entfernt), sonst die Ablagedatei; gedruckt
  wird wie bisher eine weitere Kopie (Vorschauordner).
- **Im Explorer zeigen** (zum Ziehen in eine E-Mail): die Ablagedatei, wenn sie unverändert ist, sonst eine temporäre
  Kopie. **PDF speichern unter…** schreibt das maßgebliche PDF an einen gewählten Ort.
- **Unverändert prüfen** (`CheckArchive`): PDF in der Datenbank und Datei getrennt (unverändert, verändert, fehlt,
  Pfad ungültig, nicht vorgesehen). Fehlt die Datei oder wurde sie verändert und das PDF in der Datenbank ist
  unverändert, wird „Datei wiederherstellen“ angeboten (`RestoreFile`): die Bytes aus der Datenbank, nichts wird neu
  erzeugt; eine veränderte Datei wird vorher als `<Nummer>.abweichend-<JJJJMMTT-hhmmss>.pdf` beiseitegelegt.
- **Als versendet markieren:** Datum vom Tag der Finalisierung bis heute; heute = aktueller Zeitpunkt, früherer Tag =
  12 Uhr, nie vor der Finalisierung.

### 7.4 Angebote

```
Entwurf ──erstellen──▶ erstellt ──als versendet markieren──▶ versendet
                          │  Entscheidung des Kunden von Hand: angenommen / abgelehnt (änderbar)
                          └── Rechnung aus Angebot ──▶ Rechnungsentwurf ──Finalisieren──▶ Angebot gilt als „abgerechnet“
```

Ein Angebot ist ein Beleg der Art `Offer` in derselben Tabelle (Kapitel 3.1) und läuft durch dieselben Schritte wie
eine Rechnung (`InvoiceWorkflow.Finalize`): prüfen, erzeugen, ablegen, sperren – ohne Prüfung vor dem Erstellen und
ohne XML.

- **Prüfen:** dieselben Regeln wie für Rechnungen, damit aus dem Angebot später eine gültige Rechnung werden kann –
  ohne Leistungsdatum; „Gültig bis“ darf nicht vor dem Angebotsdatum liegen. Meldungen sprechen von Angebotsnummer,
  Angebotsdatum und Angebotsbetrag.
- **Nummer:** eigener Nummernkreis je Absendefirma, von Hand vergeben; `SuggestNumber` schlägt die zuletzt erstellte
  Nummer + 1 vor (letzte Zifferngruppe, Stellenzahl bleibt; vergebene Nummern werden übersprungen).
- **Ablage:** `<Ablage>\<Firma>\Angebote\<Jahr>\<Nummer>.pdf`; gleiche Nummern von Angebot und Rechnung stören sich
  nicht.
- **Entscheidung des Kunden** (`SetOfferDecision`): nur an erstellten Angeboten, änderbar und zurücknehmbar, jede
  Änderung im Protokoll (`offer_decision_changed`).
- **Rechnung aus Angebot** (`CreateInvoiceFromOffer`): nur aus erstellten oder versendeten Angeboten. Übernommen
  werden Empfänger, Positionen, Preisart, Referenzen und Zahlungsbedingungen; Einleitung, Schlusstext und Gültigkeit
  bleiben beim Angebot. Mehrere Rechnungen aus einem Angebot sind möglich, Beträge werden nicht abgeglichen. Im
  Protokoll der Rechnung steht die Nummer des Angebots (`invoice_from_offer_created`).
- **Bezug:** Die Rechnung kennt Nummer und Datum ihres Angebots (`Invoice.Offer`, beim Lesen über `offer_id` ergänzt,
  nicht gespeichert und nicht Teil des Fingerabdrucks). Auf dem PDF steht „Unser Angebot <Nr>“, im XML ein zugehöriges
  Dokument (BG-24, Typ 916). Verweist eine Rechnung auf einen Angebotsentwurf, wird sie nicht finalisiert.
- **Abgerechnet** (`IsOfferBilled`): sobald eine Rechnung aus dem Angebot finalisiert ist; abgeleitet, bleibt auch
  nach einem Storno.
- **Duplizieren:** bleibt ein Angebot, die Gültigkeit verschiebt sich mit dem Datum.
- **Oberfläche:** Angebote stehen in der gemeinsamen Rechnungsliste. Eine Spalte „Belegart“ (bis 0.8 „Art“) zeigt
  Rechnung, „Korrektur zu …“, „Storno zu …“ bzw. Angebot; Filter „Belegart“ Alle/Rechnungen (mit Korrekturen und
  Stornos)/Angebote, Vorgabe „Alle“.
  Status: Entwurf / Erstellt / Versendet, dazu ein zweites Etikett „angenommen“, „abgelehnt“ oder „abgerechnet“
  („abgerechnet“ geht der Entscheidung vor; der Statusfilter kennt dieselben drei Stände, „Finalisiert (nicht
  versendet)“ umfasst erstellte Angebote). Offene Summe und Summen im Export (Excel per `SUMIF` Belegart ≠ „Angebot“)
  zählen nur Rechnungen; die Statusleiste zählt „Belege“. Befehle: „Neues Angebot“ (Datei, Werkzeugleiste,
  Strg+Umschalt+N), „Rechnung aus Angebot“ (Rückfrage, wenn schon Rechnungen daraus angelegt sind oder das Angebot
  abgelehnt ist), „Angebot angenommen/abgelehnt“, „Entscheidung zurücknehmen“ (Menü Rechnung, Kontextmenü). Storno,
  Korrektur und Prüfung bleiben Rechnungen vorbehalten.
- **Maske** (`InvoiceEditorViewModel` mit Belegart): Angebotsnummer (Vorschlag aus `SuggestNumber`, beim Wechsel der
  Firma neu, solange unverändert), Angebotsdatum, Gültig bis (leer vorbelegt), Einleitung, Positionen,
  Zahlungsbedingungen, Schlusstext (`FreeText`), Bestellnummer, Referenz, eigene Auftragsnummer; ohne Leistungsdatum
  und Fälligkeit (beim Speichern leer, auch wenn ausgeblendete Felder Werte hätten), ohne Prüfbereich, Schaltfläche
  „Angebot erstellen…“. Eine Rechnung aus einem Angebot zeigt „Aus Angebot <Nr> vom <Datum>“ und führt `OfferId` und
  `Offer` beim Speichern mit.

## 8. Layout und PDF

### 8.1 Briefbogen (`TemplateInspector`)

Je Absendefirma ein einseitiges PDF als Hintergrund (verwendet wird Seite 1). Beim Hochladen prüft eine eigene
.NET-Prüfung (kein veraPDF/Ghostscript im Programm):

- **Abgelehnt:** nicht eingebettete Schriften; CMYK-Gerätefarben (Inhalt, Bilder, Verläufe, Sonderfarben mit
  CMYK-Ersatz, Transparenzgruppen von Grafiken); LZW in Grafiken/Bildern; Kennwortschutz.
- **Hinweis:** mehrere Seiten, nicht A4, gedreht, Links, `/Interpolate`.
- **Bewusst nicht geprüft** (laut veraPDF unkritisch): Transparenzgruppe der Seite, weiche Masken, Ebenen,
  Kompression des Seiteninhalts.

Die Regeln sind mit Mustang/veraPDF in beide Richtungen gegengeprüft (`TemplateCheckTests`); die Meldung lautet daher
„keine Hindernisse gefunden“, nicht „PDF/A-geprüft“. `CheckTemplate` erzeugt zusätzlich probeweise die
Beispielrechnung als PDF/A-3; scheitert die Probe auch ohne Briefbogen, verweist die Meldung auf die Stammdaten.
Gespeichert wird nur bei Erfolg. Die Grenze von 5 MB prüft die Oberfläche (`SendersViewModel`) vor dem Lesen.
Abhilfe für Druckerei-Briefbögen: als PDF/A bzw. mit RGB-Farben und eingebetteten Schriften exportieren lassen.

### 8.2 PDF/A-3-Bereinigung (`PdfASanitizer`)

Von jeder Seite bleiben nur die Schlüssel, die das Aussehen bestimmen (Whitelist) – Links, Annotationen,
Seitenaktionen (z. B. JavaScript) und Metadaten entfallen; bei Bildern wird `/Interpolate` entfernt. Gilt für Vorschau
und Endfassung; die PDF/A-3-Umwandlung der Rechnung übernimmt ZUGFeRD.PDF-csharp.

**Angebote** (`PdfADocument`) werden PDF/A-3b ohne eingebettete Datei: XMP-Metadaten und Ausgabeprofil sRGB wie bei der
Rechnung (das Profil stammt aus den Ressourcen von ZUGFeRD.PDF-csharp), ohne Anhang und ohne Factur-X-Angaben. veraPDF
(über Mustang) bestätigt die Konformität; als E-Rechnung meldet Mustang das Dokument erwartungsgemäß als ungültig
(„XML could not be extracted“). Seite: Titel „Angebot“, Angebotsnummer und -datum, „Gültig bis“ statt Leistungsdatum
und Fälligkeit, Einleitung über den Positionen, Endbetrag immer „Gesamtbetrag“, keine Vorgabe „Zahlbar sofort“.

### 8.3 Layout (`LayoutConfig`, Layout-Editor)

Blöcke in mm (Standard DIN 5008 Form B): Absenderzeile, Anschriftfeld, Informationsblock (Nummer, Datum,
Kundennummer, Leistungsdatum, Bestellnr., Referenz, Ansprechpartner, eigene USt-IdNr./Steuernummer), Inhalt mit
unterer Grenze; Schrift (Arial, Calibri, Segoe UI, Georgia, Verdana, Tahoma – eingebettet), 7–12 pt.

**Aufbau** (`LayoutKind`, ab 0.9): *Informationsblock rechts* (bisher, Vorgabe) oder *Bezugszeile* – im
Informationsblock steht dann nur das Rechnungsdatum (rechtsbündig), die übrigen Angaben stehen in einer Bezugszeile
zwischen zwei Linien unter dem Titel (links Bezeichnung und Wert ab dem Einzug: Nummer, Kundennummer, Bestellung,
Referenz; Mitte „Bezeichnung: Wert“: Leistungsdatum, Fälligkeit; rechts rechtsbündig und unten ausgerichtet: USt-IdNr.).
Die Tabelle hat dann kleine Spaltenköpfe ohne Linien, der Endbetrag steht über die volle Breite zwischen einfacher und
doppelter Linie, Netto und Steuer darunter rechts. Die Spaltenbreiten der Bezugszeile skalieren mit der Schrift
(Maße bei 11 pt).

**Gestaltung** (alle mit Vorgabewerten, die das Layout vor 0.9 ergeben – ältere Layouts bleiben unverändert; beim Umbau
einmalig mit 66 Referenz-PDFs Wort für Wort geprüft, kein dauerhafter Test): Größe der kleinen Schrift, des Titels und des Endbetrags (leer = abgeleitet:
−1,5 / +5 / Grundschrift; die kleine Schrift höchstens so groß wie die Grundschrift, weil sich die Spaltenbreiten nach
dieser richten), Endbetrag fett, Netto und Steuer klein, Zeilenabstand (1–1,6), Titel in Großbuchstaben und
Farbe, Nummer hinter dem Titel (dann nicht im Informationsblock bzw. in der Bezugszeile; Einzug in mm, mindestens hinter
dem Titel), Linienfarbe, Währungszeichen („€“/„EUR“), Bezeichnung fett, Datum ausgeschrieben; ausblendbar: Kundennummer,
Fälligkeit, Hinweis zur Preisart, Spalte USt (nur bei einheitlichem Steuersatz – sonst erscheint sie trotzdem); „1000
Stück“ als Stückzahl ohne Einheit; Zahlungsbedingungen am unteren Rand (Unterkante = untere Grenze; der übrige Inhalt
muss 2 mm darüber enden).

**Beschriftungen** (`LayoutLabels`, `null` = Vorgabe): Bestellnummer, Referenz, Leistungsdatum (auch in der
Rechnungsmaske), eigene Auftragsnummer, „Unser Angebot“ (auf Rechnungen aus einem Angebot), eigene USt-IdNr., „z. Hd.“ (leer erlaubt), Spaltenköpfe (leer erlaubt), Endbetrag, Nettobetrag,
Steuerzeile (mit `{Satz}`). Nur der Text auf dem PDF ändert sich, im XML bleiben BT-13/BT-10. Der eigene Endbetrag
gilt nur für Rechnungen mit genau einem Steuersatz ohne Rundungsdifferenz; Korrekturen und Stornos behalten
„Korrekturbetrag“/„Stornobetrag“, der Titel bleibt „Rechnung“/„Rechnungskorrektur“/„Stornorechnung“. Beschriftungen
sind einzeilig, höchstens 60 Zeichen.

**Vorlagen:** „Standard wiederherstellen“ (DIN 5008) und „Vorlage Bezugszeile“ (nach einer Beispielrechnung des Kunden,
Arial 11/8 pt, waagerecht bis 0,6 mm Abweichung); beide behalten die Beschriftungen von Bestellnummer, Referenz und
Leistungsdatum, die Vorlage „Bezugszeile“ zusätzlich die untere Grenze des Inhalts (hängt vom Briefbogen ab). Berechnete Werte stehen nicht im JSON; das Protokoll vergleicht mit dem in die aktuelle Form gebrachten
alten Stand (`LayoutConfig.Normalize`), damit neue Eigenschaften nicht als Änderung erscheinen.

Der Layout-Editor bietet Zahlenfelder und Ziehen am Seitenbild (Raster 0,5 mm, gerendert mit `Windows.Data.Pdf`;
fällt das aus, bleiben die Zahlenfelder). Vorschau wahlweise mit der Beispielrechnung „ungünstigster Fall“
(`LayoutSample`: 7-zeilige Anschrift, 3 lange Positionen, große Beträge, 19/7 % mit Rundungszeile, Lieferanschrift,
eigene Auftragsnummer, lange Texte) oder der letzten Rechnung der Firma. **Überlappung mit der Beispielrechnung
verhindert das Speichern; Überlauf ist nur ein Hinweis.**

**Nicht verwendbares gespeichertes Layout** (defektes JSON, unbekannter Aufbau – etwa von einer neueren
Programmversion gespeichert –, Werte außerhalb der Prüfregeln): `LayoutConfig.FromJson` wirft nie, liefert dann das
Standardlayout und nennt den Grund. Die Rechnungsmaske zeigt ihn als Fehler, und Finalisieren wird abgelehnt – es
entsteht keine unveränderliche Rechnung im Standardlayout statt in dem der Firma. Der Layout-Editor öffnet mit dem
Standardlayout und einem Hinweis; Speichern ersetzt das gespeicherte Layout.

### 8.4 Inhalt und Summenblock

Die Positionstabelle bricht Text um; die Zeilenhöhe ist das Maximum über alle Zellen – ebenso im Informationsblock
(Beschriftung und Wert; „Unsere Auftragsnummer“ ist breiter als die Beschriftungsspalte und steht zweizeilig). Ist eine
Spalte schmaler als ein Zeichen, steht je Zeile ein Zeichen. Über der Tabelle steht bei Positionen
der Kategorie S „Alle Beträge in Euro inkl. Umsatzsteuer.“ bzw. „Einzelpreise und Positionswerte in Euro zzgl.
Umsatzsteuer.“, die Spalte
heißt „Einzelpreis brutto/netto“. Der Renderer misst die tatsächlichen Unterkanten aller Blöcke; Überlauf über die
untere Grenze und Überlappungen blockieren das Finalisieren.

Die Zeilen des Summenblocks liefert `TotalsBlock` (Core) – die einzige Quelle für PDF und Maske:

| Fall | Zeilen |
|---|---|
| Brutto ohne Rundung | **Gesamtbetrag** – darin enthalten x % USt (je Satz) – Nettobetrag |
| Brutto mit Rundung (BT-114 ≠ 0) | Nettobetrag – zzgl. x % USt – Summe – Rundungsdifferenz – **Zahlbetrag** |
| Netto | Nettobetrag – zzgl. x % USt (je Satz) – **Gesamtbetrag** |

Die Zeilen tragen eine Art (`TotalLineKind`: Netto, Steuer, Summe, Rundung, Endbetrag), nach der der Renderer
Beschriftungen und Gestaltung wählt (8.3); beim Aufbau „Bezugszeile“ steht der Endbetrag zuerst, darunter Netto vor den
Steuerzeilen. Steuerzeilen und „Nettobetrag“ gibt es nur bei Positionen der Kategorie S; ohne sie bleibt nur der Endbetrag. Bei
Korrekturen heißt der Endbetrag „Korrekturbetrag“, bei Stornos „Stornobetrag“. Hinweise zu Steuerbefreiungen
(BT-120) stehen darunter.

### 8.5 Wasserzeichen

„ENTWURF“ halbtransparent über dem Inhalt – nur in der Vorschau (kein PDF/A). „DEMO“ im Demo-Modus auf allen PDFs,
deckend und **unter** dem Inhalt, ohne Transparenz – damit PDF/A-tauglich (Mustang prüft Demo-PDFs als gültig).

## 9. Oberfläche

### 9.1 Hauptfenster

Menü Datei / Rechnung / Stammdaten / Hilfe mit Werkzeugleiste und Kontextmenü (Einzelheiten:
Bedienungsanleitung). Die Rechnungsliste filtert nach Status, Firma, Empfänger (Stammsatz über `recipient_id`;
Rechnungen ohne Stammsatz nur über die Suche) und Suche (`InvoiceSearch`: Wörter an Leerzeichen getrennt, höchstens 8,
alle müssen vorkommen; je Wort Kopfdaten, Empfänger- und Lieferadresse aus dem JSON, Positionen per `EXISTS`;
zusätzlich als Datum `TT.MM.JJJJ`/`TT.MM.JJ`/`TT.MM.`/`MM.JJJJ`/`JJJJ` per `LIKE` auf die ISO-Datumsspalten bzw.
als Betrag `1.234,50` gegen `TrimDecimal(gross_total)`; `%`, `_`, `\` gelten wörtlich), zeigt höchstens 500 Zeilen, Statusetiketten, die Spalte
„Art“ mit Bezug und in der Statusleiste die offene Summe (Korrekturen negativ).

**Datenzugriff in Bindungen:** Filter, Suche und die Auswahl in Listen laufen im Setter einer Bindung, wo WPF
Ausnahmen still abfängt. Scheitert dort der Zugriff auf Datenbank oder Netzlaufwerk (`DatabaseMessages.IsAccessFailure`),
wird er gemeldet, und die Anzeige bleibt stimmig: Die Rechnungsliste behält ihren Inhalt (erst lesen, dann tauschen),
die Rechnungsmaske bleibt bei der bisherigen Absendefirma, in den Stammdaten bleibt beim Speichern der bisherige
Datensatz mit seinen Eingaben bzw. ist nach einem gescheiterten Laden nichts ausgewählt.

**Spalten der Rechnungsliste je Benutzer** (ab 0.8.0): Katalog `InvoiceListColumns` (21 Spalten, Schlüssel wie
`number`, `due_date`; Standard = Ansicht bis 0.7.x, Nummer und Status Pflicht). Die Spalten im XAML tragen den
Schlüssel als angehängte Eigenschaft `ListColumn.Key`. Gespeichert wird die vollständige Liste (Reihenfolge,
sichtbar, Breite nur bei von Hand gesetzter fester Breite) in `user_settings` (`UiPreferences.ListColumns`);
`Normalize` verwirft unbekannte Schlüssel und setzt fehlende (neue) Spalten hinter ihren Vorgänger im Katalog.
Änderungen über den Dialog „Spalten auswählen…“ (`ColumnsWindow`/`ColumnsViewModel`, Kontextmenü der
Spaltenköpfe und Menü „Rechnung“), durch Ziehen der Spaltenköpfe (`ColumnReordered`) und Breitenänderung (verzögert
1 s); das Fenster schreibt nur bei echter Änderung. Ohne gespeicherten Wert gilt einmalig `%APPDATA%\Ferdinand\ui.json`
(ausgeblendete Spalte „Zuletzt bearbeitet“ bis 0.7.x). Datenbankfehler beim Lesen/Schreiben: still Standard. Die
Listenabfrage liefert dafür weitere Kopfdaten (`InvoiceListDetails`). Excel/PDF-Export bleibt fest. Keine Stern-Breiten
(Startbreiten fest oder Auto): Breitenänderungen ändern die Gesamtbreite, die Liste scrollt waagerecht; Mindestbreite
jeder Spalte 32 px (Innenabstand + ein Zeichen), die Überschrift darf abgeschnitten sein (Testrückmeldung 0.8.0).

**Export** (Datei → Rechnungsliste): aktueller Filter ohne die 500er-Grenze, in der Sortierung der Ansicht. Excel
`.xlsx` (Open XML SDK) mit echten Datums- und Zahlenwerten, Autofilter und Summenformeln; PDF A4 quer mit
Seitenzahlen; Druck über das Druckfenster. Netto/USt aus den Positionen, Korrekturen negativ.

### 9.2 Rechnungsmaske

- Neue Rechnungen zeigen Position 1; „+ Weitere Position“ bis drei. „Leeren“/„Entfernen“ lässt nachfolgende
  Positionen nachrücken. Beim Storno sind die Positionen gesperrt.
- **Deutsche Zahleneingabe; ein Punkt gilt nur als Tausendertrenner** („1.234,56“). „9.99“ oder „7.0“ werden mit
  Hinweis auf das Komma abgelehnt – ebenso in den mm-Feldern des Layout-Editors.
- Live: Summen (`TotalsBlock`), Fehler und Hinweise, Vorschau; Vorschau und Nummernprüfung um 700 ms entprellt.
  Vorschläge: frühere Positionen derselben Preisart, Zahlungsbedingungen, Freitexte.
- Eingebettete PDF-Vorschau (WebView2); ohne WebView2 bleibt „Vorschau extern öffnen“. „Drucken…“ druckt die
  Vorschau mit „ENTWURF“. Ungespeicherte Änderungen werden abgefragt (auch in den Stammdaten-Fenstern).
- **Preisart:** neue Rechnung und Wechsel der Absendefirma → Preisart der Firma (Hinweis, wenn schon Preise
  eingetragen sind); Entwürfe behalten ihre; Duplikate übernehmen die der Quelle, Korrekturen die der Ursprungsrechnung.

### 9.3 Empfänger und Kundennummer

Die Rechnung ist über den Stammsatz verknüpft, nicht über den Namen. Bei **deutlich** geändertem Namen
(Levenshtein-Abstand > max(2, Länge/4) nach Vereinheitlichung) fragt die Maske: umbenennen / neuer Kunde / abbrechen;
ein Tippfehler fragt nicht. „Neuer Kunde“ löst die Verknüpfung.

- **Kundennummer:** ein Nummernkreis für die Gruppe, automatisch ab 10001; eigene Nummern als Text bis 20 Zeichen,
  eindeutig ohne Groß-/Kleinschreibung. Neue Nummer = höchste **je vergebene** numerische Nummer (bis 9 Stellen) + 1;
  der Höchstwert steht in `settings` und bleibt nach Löschen oder Umnummerieren erhalten, damit keine Nummer zweimal
  vergeben wird (sonst geriete ein alter Entwurf an einen neuen Kunden).
- Umnummeriert wird nur im Empfänger-Stamm; eine unbekannte Nummer in der Maske wird bei verknüpftem Kunden
  abgelehnt. Die Nummer steht im Infoblock und als Käuferkennung BT-46 im XML.
- Beim Kundenwechsel werden Ansprechpartner (wenn leer oder Standard des alten Kunden) und Lieferanschrift
  zurückgesetzt. Dubletten werden nicht zusammengeführt, sondern im Stamm gelöscht.

### 9.4 Admin-PIN

Ohne PIN ist nichts gesperrt. Mit PIN gesperrt: Absendefirmen anlegen/ändern (inkl. Preisart), Briefbogen
hochladen/entfernen, Layout-Editor. Frei bleiben Empfänger-Stamm und Speicherorte. Entsperrung gilt bis Programmende.
PIN 4–64 Zeichen, gespeichert als PBKDF2-SHA256 (310 000 Iterationen, 16 Byte Salz) in `settings` – gilt für alle
Benutzer. Notfall: Datei `pin-reset` bzw. `pin-reset.txt` im Datenordner entfernt die PIN beim Start und wird
gelöscht. Die PIN schützt nur innerhalb von Ferdinand (kein Schutz gegen Durchprobieren oder gegen Schreibrechte auf
den Datenordner).

## 10. Sicherheit und Betrieb

- SQL nur über Dapper-Parameter, LIKE-Muster maskiert; kein XML-Parsing (keine XXE-Gefahr).
- Eingaben bereinigt und Überläufe abgefangen (7.1); Pfade aus der Datenbank nur innerhalb der Ablage und als `.pdf`
  (7.2); der Explorer-Aufruf baut keine eigene Befehlszeile.
- **WebView2 eingeschränkt** (`PdfWebView`): keine DevTools, kein Kontextmenü, keine Skripte, keine Downloads, keine
  neuen Fenster, Navigation nur zur Vorschaudatei.
- Vorschaudateien (Kundendaten) werden beim Schließen der Maske und beim Start (älter als 12 h) gelöscht – ebenso
  Druckkopien abgelegter Rechnungen (die Kopie verliert den Schreibschutz der Ablagedatei, sonst bliebe sie liegen).
- `tools/validator/get-mustang.ps1` prüft den festen SHA-256 des Validators.

**Grenzen:** Prüfsumme, Schreibschutz und Trigger schützen vor Fehlbedienung, nicht vor jemandem mit Schreibrecht auf
das Netzlaufwerk. Eine Hash-Kette mit externem Kettenkopf wird bewusst nicht gebaut (Kapitel 12).

**Empfehlungen für den Betrieb** (nicht Teil des Programms):

- NTFS-Rechte: Ablage für Benutzer nur Erstellen/Lesen; Datenordner nur für die Gruppe der Programmbenutzer;
  Programmordner und Vorgabedateien nur lesend. Mit diesen Rechten stellt „Datei wiederherstellen“ (7.3) eine
  fehlende Datei wieder her; eine veränderte Datei kann es nicht beiseitelegen (Umbenennen braucht Löschrecht) – das
  erledigt dann ein Administrator, die Meldung sagt es.
- Versionierte Sicherung (Schattenkopien/Snapshots) von Datenbank und Ablage.
- Server und WebView2-Runtime aktuell halten; nach WebView2-Updates die PDF-Anzeige ohne Skripte prüfen.
- Vor jeder Auslieferung `dotnet list package --vulnerable --include-transitive`.
- Bei AppLocker prüfen, ob die Ausführung aus `%LOCALAPPDATA%` erlaubt ist.

## 11. Qualitätssicherung

| Projekt | Schwerpunkt |
|---|---|
| `Ferdinand.Core.Tests` | Rechenkern (u. a. alle Cent-Beträge bei 19/7 % gegen Vergleichsrechnung, EN-Regeln, Mischfälle, Kleinstpreise, Bruchmengen, netto), Validator, Korrekturregeln, Summenblock, Namen |
| `Ferdinand.Data.Tests` | gegen **SQLite und SQL Server** (je Testklasse `+Sqlite`/`+SqlServer`, `TestStore`): verlustfreie Beträge unter de-DE, Sperr-Trigger gegen direktes SQL, Eindeutigkeit, Kundennummern, Finalisieren und Kundennummern unter Konkurrenz; `SchemaCompatibilityTests` (SQLite); `SqlServerTests`: Einrichtungsskript, Struktur, Versionsprüfung, byteweise Sperre, PDF-Tabelle, Rechte der Rolle, Schreibsperre |
| `Ferdinand.Output.Tests` | XML je Steuerfall, Nachrechnung der Positionen aus dem XML, Überlauf/Überlappung, Bereinigung, Briefbogen-Prüfung, Listen (Excel gegen das Open-XML-Schema) |
| `Ferdinand.Integration.Tests` | alle Beispielrechnungen (`Samples`) und Demo-PDFs gegen **Mustang** (EN 16931 + veraPDF), Gegenproben ohne Bereinigung, Briefbogen-Regeln, Ablauf mit Datenbank und Ablage, Sperre, Einstellungen |
| `Ferdinand.App.Tests` | ViewModels: Maske, Liste, Stammdaten, Layout-Editor, PIN, Demo-Modus |
| `Ferdinand.TestSupport` | gemeinsame Beispielrechnungen, Test-Briefbögen, Pfade, Temp-Ordner |

Testframework xUnit 2.9. Data-, Integrations- und App-Tests brauchen **SQL Server LocalDB 2019**
(`docs/ENTWICKLUNGSUMGEBUNG.md`); jede Testdatenbank wird mit dem Einrichtungsskript, binärer Standard-Sortierfolge und
Kompatibilitätsgrad 150 angelegt (Instanz per `FERDINAND_LOCALDB` wählbar, in CI eine eigene 2019-Instanz). Tests von
Daten und Sperren nutzen einen Pool je Testprozess (`LocalDb.Rent`): nach dem Test werden alle Tabellen geleert,
Zähler und `schema_info` zurückgesetzt (`PooledDatabase_AfterReset_EqualsFreshOne` sichert die Gleichheit mit einer
frischen Datenbank); nur Tests von Schema, Rollen und Benutzern legen eine eigene an. Anlegen/Löschen laufen über einen
prozessübergreifenden Mutex nacheinander. Die Integrationstests brauchen Java 17+ und die Mustang-CLI 2.26.0
(`tools/validator/get-mustang.ps1`; Jar nicht eingecheckt; gestartet mit `-XX:TieredStopAtLevel=1`, halbiert die Zeit). **Fallstrick:** Mustang meldet auch bei verletztem PDF/A
den Gesamtstatus „valid“ – die Tests verlangen `isCompliant=true` aus dem veraPDF-Teil **und** null Fehler/Warnungen
im gesamten Bericht. Validierungswerkzeuge laufen nur in Entwicklung und Test, nie im Programm. Nach UI-Änderungen
Bildschirmfotos mit `tools/DocBuild/screenshots.ps1` erneuern und die Anleitungen per `tools/DocBuild` bauen.

## 12. Entscheidungen

| Datum | Entscheidung | Begründung |
|---|---|---|
| 2026-11-21 | Desktop-App (WPF), self-contained | kein Portkonflikt auf dem Terminal Server, keine Laufzeit-Installation |
| 2026-11-21 | Bruttorundung Variante (b): Ausgleich über BT-114 | Zahlbetrag = erfasstes Brutto, BR-CO-17 erfüllt, Mustang ohne Warnung; Variante (a) (1 Cent Abweichung) erzeugt Rechenwarnungen |
| 2026-11-21 | Korrektur/Storno als Typ 381 mit positiven Beträgen, nie „Gutschrift“ | mit Mustang gültig; „Gutschrift“ meint im UStG Self-Billing |
| 2026-11-21 | ZUGFeRD-csharp 18.0.1 einfrieren hinter `IEInvoiceWriter` | Support-Ende 30.11.2026; Validator-Tests sichern das Verhalten; Austausch bei Normänderungen |
| 2026-11-21 | Beträge als TEXT, kein WAL | keine Rundung über `double`; WAL auf Netzlaufwerken unzuverlässig |
| 2026-11-22 | Eigene Briefbogen-Prüfung in .NET, kein veraPDF/Ghostscript im Programm; untaugliche Briefbögen werden abgelehnt | kein Java beim Kunden, keine AGPL; Regeln mit veraPDF gegengeprüft |
| 2026-11-22 | Überlappung blockiert das Finalisieren wie ein Überlauf | überdeckter Inhalt darf nicht in eine unveränderliche Rechnung |
| 2026-11-22 | Keine Hash-Kette; Schutz über Betrieb (NTFS, Snapshots) | Aufwand ohne echten Schutz gegen Admins; Fehlbedienung decken Trigger und Hash ab |
| 2026-11-22 | Hinweise als eigene, nicht blockierende Stufe | Plausibilitätsprüfung ohne Zwang zur Umgehung |
| 2026-11-23 | Kundennummer als Verknüpfung, ein Nummernkreis ab 10001 | keine Dubletten durch Namensänderungen |
| 2026-11-23 | Admin-PIN für Firmenstammdaten, Briefbogen, Layout | Schutz vor versehentlicher Änderung, kein Sicherheitsversprechen |
| 2026-11-23 | Preisart je Absendefirma, gespeichert je Rechnung | Netto-Firmen unterstützen, ohne bestehende Rechnungen zu verändern |
| 2026-11-23 | Excel-Export mit Open XML SDK statt ClosedXML | Lizenz der Abhängigkeit SixLabors.Fonts unklar |
| 2026-11-23 | Demo-Modus nur per `--demo`, Wasserzeichen auf allen PDFs | Vorführen ohne Risiko für echte Daten |
| 2026-11-24 | Schemaversion 5 strukturgleich zur laufenden Datenbank; einzige Migration 4 → 5 (0.3.0, seit 0.5.1); andere Versionen und WAL werden abgelehnt | die Datenbank auf dem Terminal Server läuft weiter; saubere Namen nur im C#-Code |
| 2026-11-24 | Neue Kundennummer = höchste je vergebene + 1 (Merker in `settings`) | keine Wiedervergabe nach Löschen |
| 2026-11-24 | Keine Authenticode-Signatur | Entscheidung des Nutzers; SmartScreen-Warnung wird in Kauf genommen |
| 2026-11-24 | Tags v0.1.0–v0.4.0 bleiben; nächste Version 0.5.0, 1.0.0 bei Auslieferung | Historie bleibt nachvollziehbar |
| 2026-11-24 | Mehrbenutzerbetrieb (bis 5 Benutzer) über SQL Server; SQLite bleibt, Auswahl per Einstellung | SQLite mit mehreren Schreibern über SMB unzuverlässig; Demo, Tests und Einzelplatz brauchen SQLite weiter |
| 2026-11-24 | SQL Server: Windows-Anmeldung (AD-Gruppe), eigenes Datenbankschema `ferdinand`, Einrichtung per Skript durch die IT | kein gespeichertes Passwort; Datenbank mit anderen Anwendungen teilbar; Programm erhält keine DDL-Rechte |
| 2026-11-24 | Gleichzeitiges Bearbeiten: Konfliktprüfung beim Speichern und „Aktualisieren“, keine Live-Aktualisierung | bei höchstens 5 Benutzern ausreichend |
| 2026-11-24 | Umstellung vor Auslieferung von 1.0.0 | noch keine Kundendaten zu übernehmen |
| 2026-11-24 | SQL Server: Schema fest `ferdinand`; Verbindung in den Einstellungen (Vorgabedatei möglich); Beträge als Text; Programmrolle ohne DDL-Rechte, Schema-Updates per Skript der IT; kein Datenordner, PIN-Notfall per SQL | einheitliche Abfragen; zentral einrichtbar; Trigger nicht vom Programm abschaltbar |
| 2026-11-24 | Ablage der Rechnungs-PDFs bei SQL Server wählbar: nur in der Datenbank oder zusätzlich im Dateisystem; Einstellung für alle Benutzer in der Datenbank, mit Admin-PIN geschützt; SQLite bleibt beim Dateisystem | manueller Versand per Outlook braucht Dateien |
| 2026-11-24 | Maßgeblich ist das PDF in der Datenbank (Prüfen, Drucken, Öffnen); die Datei wird beim Finalisieren geschrieben, zusätzlich gegen den Hash geprüft und bei Bedarf auf Knopfdruck neu erzeugt | eine Quelle der Wahrheit; Datei nur für den Versand |
| 2026-11-24 | Zielsystem SQL Server 2019 (Kompatibilitätsgrad 150); Tests gegen LocalDB, Pflicht in der Entwicklungsumgebung | keine Sprachmittel ab 2022 (`IS DISTINCT FROM`, `RTRIM` mit Zeichenliste) |
| 2026-11-24 | Verschlüsselung der SQL-Server-Verbindung in den Einstellungen wählbar (z. B. verschlüsselt mit geprüftem Zertifikat, verschlüsselt ohne Zertifikatsprüfung, unverschlüsselt) | der Produktivserver hat kein Zertifikat; andere Kunden können eines haben |
| 2026-11-24 | Konflikterkennung ohne Schemaänderung: Entwürfe über `Fingerprint`, Stammdaten über `updated_at` | keine Migration nötig; wer geändert hat, wird nicht gespeichert |
| 2026-11-24 | Bei Konflikt nur „neu laden (eigene Änderungen verwerfen)“ oder „weiter bearbeiten“, kein Überschreiben | keine still verlorenen Änderungen anderer |
| 2026-11-24 | Entwurf in anderer Sitzung gelöscht → Angebot, als neuen Entwurf zu speichern; finalisiert → Hinweis, Maske schließen | eigene Eingaben gehen nicht verloren; finalisierte Rechnungen bleiben unveränderlich |
| 2026-11-24 | Doppelte Rechnungsnummer beim Finalisieren → Eingabe einer neuen Nummer (vorbelegt: Ziffern am Ende hochgezählt bis frei), danach normales Finalisieren | Rechnungsnummern werden manuell vergeben |
| 2026-11-24 | Hauptfenster lädt die Liste beim Aktivieren neu (zusätzlich F5), keine Live-Aktualisierung | vermeidet die meisten Konflikte ohne Aufwand |
| 2026-11-24 | Ältere Programmversionen über einen Datenstand ablehnen, nicht bei jeder neuen Version | gemischte Versionen nur blockieren, wo es nötig ist |
| 2026-11-24 | Sitzungssperre nur bei SQLite | SQL Server ist für mehrere Sitzungen gebaut |
| 2026-11-25 | M4 in zwei Teilphasen (M4a Einstellungen, M4b PDF in der Datenbank), jeweils mit Bericht und Freigabe | überschaubare Schritte |
| 2026-11-25 | Keine Datenübernahme SQLite → SQL Server | Entscheidung des Nutzers; wer umstellt, beginnt mit leerer SQL-Server-Datenbank |
| 2026-11-25 | Verbindung nur über Felder (Server, Datenbank, Verschlüsselung), immer Windows-Anmeldung; freie Verbindungszeichenfolge nur über die Vorgabedatei | keine Fehleingaben im Dialog; Sonderfälle bleiben möglich |
| 2026-11-25 | Vorgabe der PDF-Ablage bei SQL Server: Datenbank plus Datei | Versand per Outlook braucht Dateien |
| 2026-11-25 | SQL Server beim Start nicht erreichbar → eigene Meldung mit „Erneut versuchen“, „Einstellungen ändern“, „Beenden“ | Ausfall verständlich und ohne allgemeine Startfehlermeldung |
| 2026-11-25 | PDF-Ablage als eigener Menüpunkt (nur SQL Server, Admin-PIN, sofort wirksam), nicht im Dialog „Datenbank und Speicherorte“ | gilt für alle Benutzer, der Dialog pro Benutzer und erst nach Neustart |
| 2026-11-25 | Ablage bei SQL Server optional; kein Rückfall auf `<Datenordner>\Ablage` | „nur Datenbank“ braucht kein Netzlaufwerk; ein alter Datenordner soll nicht unbemerkt als Ablage wirken |
| 2026-11-25 | Versand über „Im Explorer zeigen“ (Datei bzw. temporäre Kopie) und „PDF speichern unter…“, keine Outlook-Anbindung | ohne Abhängigkeit von Outlook; Drag & Drop in die E-Mail |
| 2026-11-25 | Datei fehlt/verändert → „Datei wiederherstellen“ aus dem PDF der Datenbank, veränderte Datei wird beiseitegelegt | eine Quelle der Wahrheit; nichts wird stillschweigend überschrieben |
| 2026-11-25 | Rechnungen ohne PDF in der Datenbank: Rückfall auf die Datei, kein Nachimport | es gibt noch keinen SQL-Server-Bestand |
| 2026-11-25 | Relativer Ablagepfad auch bei „nur Datenbank“ | Dateinamen bleiben eindeutig, spätere Dateien an der richtigen Stelle |
| 2026-11-25 | Sichtbarer Programmname „FERDInAND“, technische Namen bleiben „Ferdinand“; alte Verknüpfung „Ferdinand“ wird beim Update ersetzt | Akronym-Schreibweise; Updates finden die Installation, Einstellungen und IT-Skripte bleiben gültig |
| 2026-11-25 | SQL-Einrichtungsskript im Installer (`SQL\`) und als Datei im Release; SQL-Server-Kapitel in der Anleitung „Einrichtung“ | die IT findet es ohne Repo; ein Dokument weniger |
| 2026-11-26 | Bearbeitungsprotokoll: eine Tabelle `audit_log`, keine neuen Spalten an den Datentabellen; Eintrag in derselben Transaktion wie die Änderung | GoBD-Trigger der Rechnungen bleiben unberührt; keine Änderung ohne Eintrag |
| 2026-11-26 | Protokolliert werden nur ändernde Aktionen, feldgenau (alt → neu); auch im Einzelplatzbetrieb | nachvollziehbar ohne Aufblähen; ein Code für beide Datenbanken |
| 2026-11-26 | Benutzer, Zeitpunkt und Rechner bei SQL Server serverseitig (Vorgabewerte; Benutzer `ORIGINAL_LOGIN()` statt `SUSER_SNAME()`, per Trigger erzwungen), bei SQLite Windows-Anmeldename und Rechner | nicht vom Programm fälschbar; `ORIGINAL_LOGIN()` bleibt auch unter `EXECUTE AS` der echte Login |
| 2026-11-26 | Protokoll per Trigger unveränderbar, ohne Löschfrist; Gesamtprotokoll „Datei → Protokoll“ mit Excel-Export; Spalte „Zuletzt bearbeitet von“ in der Liste | Nachvollziehbarkeit auch gelöschter Entwürfe; Datenmenge bei 5 Benutzern gering |
| 2026-11-26 | Eindeutige Zwischendatei je Schreibvorgang in der Ablage, fremde nie löschen; kein eigenes Bugfix-Release (kommt mit 0.7.0) | Hinweis aus statischer Prüfung (Codex): gleichzeitiges Finalisieren auf denselben Zielpfad teilte sich `<Ziel>.tmp`; nur irreführende Meldungen, keine Datenschäden |
| 2026-11-26 | Auswertung über Sichten mit deutschen Spaltennamen und echten Typen (Variante A) statt Umbau der Tabellen; Umbau (Variante B) erst nach Bedarf | sofort nutzbare Schnittstelle für Auswertung/zentrale Anwendung ohne Risiko für GoBD-Sperren und Bestandsdaten vor 1.0.0 |
| 2026-11-26 | Netto/USt für Auswertungen aus einer Tabelle `invoice_totals`, geschrieben vom Rechenkern (beim Finalisieren, ältere beim Start), nicht in SQL nachgerechnet; Sichten enthalten Entwürfe; Rolle `ferdinand_auswertung` liest nur die Sichten; nur SQL Server | dieselben Zahlen wie auf der Rechnung (Rundung je Steuergruppe); Zugriff für Auswertungen ohne Schreib- oder Tabellenrechte |
| 2026-11-26 | Globale Suche: alle Textfelder der Kopfdaten und Positionen, Datum gegen alle drei Datumsfelder, alle Suchwörter müssen zutreffen, keine Trefferstelle | „irgendwas vom 26.11.“ finden; treffsicher bei mehreren Wörtern; ohne Schemaänderung |
| 2026-11-26 | Eine gemeinsame Schemaversion für SQLite und SQL Server, ab 7 (SQL Server springt von 2 auf 7) | getrennte Zählung (SQLite 6, SQL Server 2) führt zu Verwechslungen bei IT, Support und Update-Skripten |
| 2026-11-26 | Filter Empfänger in der Rechnungsliste (Auswahlliste „Kundennummer – Name“) | häufigster Einstieg „alle Rechnungen von Kunde X“ |
| 2026-11-26 | Spaltenauswahl und -reihenfolge je Benutzer in der Datenbank (ersetzt `ui.json`) | gleiche Ansicht an jedem Arbeitsplatz des Terminal Servers bzw. nach Neuanmeldung |
| 2026-11-27 | Tutorial-Video „Der Rechnungsablauf“ automatisch aus einem Drehbuch (`docs/tutorial/drehbuch.yaml`, Werkzeug `tools/TutorialBuild`): Standbilder und ab V2 echte Aufnahmen per UI-Automation (Variante C), vertonte Sprechtexte, Untertitel und Kapitelmarken | bei jeder Oberflächen- oder Textänderung neu erzeugbar statt von Hand nachzudrehen |
| 2026-11-27 | Vertonung über ElevenLabs (`eleven_v4`, Stimme „Carla Blum“, nach Hörprobe; Konto vorhanden), Anbieter austauschbar; OpenAI bleibt als Alternative bis zur Abschaltung, Windows-Stimme nur für Probeläufe | Entscheidung des Nutzers; OpenAI schaltet seine Sprachmodelle am 2027-01-06 ab, Claude hat keine Sprachausgabe |
| 2026-11-27 | Zunächst nur ein Hauptvideo (Überblick, neue Rechnung, Positionen, Vorschau/Prüfhinweise, Finalisieren, PDF und Versand, versendet markieren, Korrektur/Storno, Suche); Video nur lokal unter `artifacts/tutorial`, nicht im Repo und nicht im Release | Umfang klein halten; große Binärdatei, die sich bei jeder Änderung neu ergibt |
| 2026-11-27 | Aufnahmen im Demo-Modus, Hinweisband, „(Demo)“ im Titel und Wasserzeichen „DEMO“ bleiben sichtbar; Temp-Ordner der App per `subst` auf ein neutrales Laufwerk | keine Änderung am Programm, ehrlich, lädt zum Ausprobieren ein; kein Benutzername in der Statusleiste |
| 2026-11-27 | Aufnahme in C# in `TutorialBuild` statt PowerShell; echte, gleitende Mausbewegungen, echte Klicks, Tippen Zeichen für Zeichen; Elemente über Name oder Beschriftung | Aktionen prüft schon `pruefen`, ein Werkzeug; viele Felder haben nur eine Beschriftung; Klick-Markierung erst in V4 |
| 2026-11-27 | Aufnahmen werden nur neu gemacht, wenn sich Aktionen, Einstellungen oder die App ändern – nicht bei Textänderungen (längerer Ton hält das letzte Bild) | eine Textkorrektur soll nicht minutenlang Maus und Tastatur belegen |
| 2026-11-29 | Tutorial-Video pausiert nach V2 | Kundenfeedback (Angebot, Prüfstatus, Layout) hat Vorrang |
| 2026-11-29 | Layout-Editor: feste Blöcke bleiben; konfigurierbar werden Textarten (Größe relativ zur Grundschrift, fett), Schalter und Beschriftungen je Absendefirma, dazu Vorlagen; kein frei gestaltbarer Editor. Ausgangspunkt ist eine Beispielrechnung des Kunden | Überlappungs-/Überlaufprüfung mit dem ungünstigsten Fall und testbarer Renderer bleiben erhalten; neue Wünsche meist als weitere Textart oder Beschriftung |
| 2026-11-29 | Rechnungsnummer wahlweise hinter dem Titel in Titelschrift; dann nicht mehr im Informationsblock | Kundenwunsch; keine doppelte Angabe |
| 2026-11-29 | Beschriftungen „Ihre Bestellung“ und „Ihre Referenz“ je Absendefirma umbenennbar – nur auf PDF und in der Maske, im XML bleiben BT-13/BT-10 | Kundenwunsch; die Bedeutung der XML-Felder (BT-10 = Leitweg-ID bei Behörden) ändert sich nicht |
| 2026-11-29 | Zwei wählbare Layoutarten je Absendefirma: bisheriges Layout (Informationsblock rechts) und eine neutral benannte Vorlage „Bezugszeile“ nach der Beispielrechnung des Kunden, möglichst exakt: Datum rechtsbündig neben der Anschrift (wahlweise ausgeschrieben), Titel mit Nummer in Farbe/Großbuchstaben, Bezugszeile zwischen Linien unter dem Titel, eigene Größe der kleinen Schrift, Spaltenköpfe umbenennbar, USt-Spalte ausblendbar, Endbetrag über volle Breite mit Linien und Beschriftung mit Steuersatz, Netto/USt klein darunter, Zahlungsbedingungen am unteren Rand, Linienfarbe | Kunde erwartet sein gewohntes Rechnungsbild; das bisherige Layout bleibt als Rückfall |
| 2026-11-29 | Kundennummer, Fälligkeitsdatum und der Hinweis „Alle Beträge in Euro inkl. Umsatzsteuer“ im PDF ausblendbar (Vorgabe: angezeigt); XML unverändert | keine Pflichtangaben auf dem PDF; Steuersatz kann in der Endbetragszeile stehen |
| 2026-11-29 | Einheit „1000 Stück“ wahlweise als Menge in Stück ohne Einheit anzeigen (Preis je 1000), nur PDF | gewohnte Darstellung „Auflage 57.556 / Preis o/oo“; Rechnung und XML unverändert |
| 2026-11-29 | Neues Rechnungsfeld „Unsere Auftragsnummer“ (Beschriftung umbenennbar, XML BT-14), Spalte mit Schemaversion 8 (F2); F1 bereitet das Layout vor | Beispielrechnung „Unsere Jobnummer“ |
| 2026-11-29 | Prüfstatus als eigene Spalte `review_status`; die Rechnung bleibt dabei `Draft`. „Freigegeben“ ist an den Inhalt gebunden (`approved_fingerprint`) | `status` unverändert: keine Neuanlage der Tabelle in SQLite, alle Abfragen, Indizes und Sperr-Trigger bleiben richtig; jede Änderung nach der Freigabe fällt automatisch auf „zur Prüfung“ zurück |
| 2026-11-29 | „Abgerechnet“ eines Angebots wird abgeleitet (finalisierte Rechnung mit `offer_id`), nicht gespeichert; die Entscheidung des Kunden ist nach dem Erstellen die einzige änderbare Spalte, auch nachträglich änderbar und zurücknehmbar (Protokoll hält jede Änderung fest) | gesperrte Angebote nicht anfassen; Fehlbedienung bei der Entscheidung korrigierbar |
| 2026-11-29 | Ein Angebot bleibt „abgerechnet“, auch wenn die daraus erzeugte Rechnung storniert wird; für eine neue Rechnung wird aus dem Angebot erneut eine angelegt | es zählt, dass aus dem Angebot eine Rechnung entstanden ist |
| 2026-11-29 | Ablage der Angebote: `<Ablage>\<Firma>\Angebote\<Jahr>\<Nummer>.pdf` | getrennt von den Rechnungen; Pfade bleiben über beide Belegarten eindeutig |
| 2026-11-29 | Test von 0.8 auf dem Terminal Server entfällt; getestet wird 0.9.0 nach F5 mit einem Update 7 → 8 | eine Umstellung für die IT statt zwei |
| 2026-11-29 | Angebote im Protokoll als Art `invoice` (Belegart steht in den Feldern) | die CHECK-Regel von `audit_log` bliebe sonst nur über eine Neuanlage der unveränderlichen Tabelle änderbar |
| 2026-11-29 | Auswertungssichten: `v_rechnungen`, `v_rechnungssummen`, `v_positionen` nur mit Rechnungen (Spalten nur angefügt), neue Sichten `v_angebote`, `v_angebotspositionen` | Auswertungen sollen keine Angebote als Umsatz zählen; Schnittstelle bleibt abwärtsverträglich |
| 2026-11-29 | Schemaversion 8 für Prüfung, Angebot und Auftragsnummer in einem Schritt (F2); bis zum Release von 0.9.0 darf Version 8 noch ergänzt werden | eine Umstellung für die IT; F3/F4 können noch Kleinigkeiten nachziehen |
| 2026-11-29 | Reihenfolge: zuerst Layout (ohne Schemaänderung), dann Prüfstatus und Angebot gemeinsam mit Schemaversion 8 | Layout schnell vorzeigbar; nur eine Schemaänderung für beide Datenbanken |
| 2026-11-29 | Prüfablauf: Entwurf → zur Prüfung → freigegeben → finalisiert; eigener Status „freigegeben“; jede Änderung an einer Rechnung „zur Prüfung“ oder „freigegeben“ setzt sie auf „zur Prüfung“; Zurückweisen mit Begründung → Entwurf; Prüfung je Absendefirma einschaltbar (Vorgabe aus), gilt auch für Storno und Korrekturen, nicht für Angebote | Vier-Augen-Prinzip des Kunden; finalisiert wird nur der freigegebene Stand |
| 2026-11-29 | In „zur Prüfung“ darf direkt geändert werden (Status bleibt, Protokoll); eigene Rechnungen dürfen freigegeben werden, mit gelbem Hinweis „von Ihnen selbst eingereicht“ | kleine Korrekturen ohne Umweg über den Entwurf; Regel „anderer Benutzer“ später an einer Stelle nachrüstbar |
| 2026-11-29 | Berechtigungen im Prüfablauf vorerst „jeder darf alles“; wer eingereicht und freigegeben hat, steht im Protokoll | Entscheidung des Kunden steht noch aus; eine spätere Regel (anderer Benutzer, Rolle) soll ohne Umbau nachrüstbar sein |
| 2026-11-29 | Angebot als eigener Dokumenttyp in der Tabelle `invoices` (Spalte `document_type`), eigener manueller Nummernkreis je Absendefirma mit Vorschlag „letzte + 1“, PDF/A ohne XML, gesperrt ab „erstellt“ | Maske, Rechenkern, Renderer und Repositories beider Datenbanken wiederverwendet; versendete Angebote sind aufbewahrungspflichtige Handelsbriefe |
| 2026-11-29 | Angebotsstatus: Entwurf → erstellt → versendet; „angenommen“/„abgelehnt“ von Hand (optional); „abgerechnet“ automatisch, sobald eine daraus erzeugte Rechnung finalisiert ist; zunächst keine Teilabrechnung | einfacher Ablauf; Rechnung entsteht als neuer Entwurf mit Bezug auf das Angebot |
| 2026-11-30 | Angebote erscheinen in der Rechnungsliste: eine gemeinsame Liste mit Spalte „Belegart“ (kein Umschalter, kein eigenes Fenster) | Wunsch des Nutzers; Summen, Export und Befehle müssen dabei die Belegart beachten |
| 2026-11-30 | Angebotsmaske: Gültig bis, Einleitung, Positionen, Zahlungsbedingungen, Schlusstext (bisheriges Freitextfeld), Bestellnummer, Referenz, eigene Auftragsnummer; ohne Leistungsdatum und Fälligkeit | ein Angebot nennt keine Leistung und fordert keine Zahlung; die Bestellnummer wünscht der Nutzer auch im Angebot |
| 2026-11-30 | „Rechnung aus Angebot“ nur aus erstellten bzw. versendeten Angeboten, nicht aus Entwürfen; mehrere Rechnungen aus einem Angebot bleiben möglich | der Bezug zeigt immer auf ein gesperrtes Angebot mit fester Nummer |
| 2026-11-30 | Bezug auf das Angebot auf der Rechnung: Zeile „Unser Angebot“ mit der Nummer auf dem PDF (Beschriftung je Firma änderbar) und im XML als zugehöriges Dokument (BG-24, Typ 916, Beschreibung „Angebot vom …“); mit Mustang geprüft. Nummer und Datum werden über `offer_id` gelesen, nicht in der Rechnung gespeichert | EN 16931 hat kein eigenes Feld für das Angebot (erst das Profil EXTENDED); keine weitere Schemaänderung |
| 2026-11-30 | Angebots-PDF als PDF/A-3b ohne eingebettete Datei (`PdfADocument`), Aufbau wie beim Einbetten des XML durch ZUGFeRD-csharp, Farbprofil aus dessen Ressourcen | derselbe Weg wie die Rechnung; Angebote sind aufbewahrungspflichtig |
| 2026-11-30 | Zur Freigabe gehören Bankverbindung und Steuerdaten der Absendefirma: Ändern sie sich beim Speichern der Firma, fallen ihre freigegebenen Rechnungen auf „zur Prüfung“ zurück (mit Protokolleintrag). Umsetzung nach F4 mit Paket B | sonst ließe sich nach der Freigabe z. B. die IBAN ändern; Liste und Auswertungssicht zeigen so weiter den richtigen Prüfstatus |
| 2026-11-30 | Vorgabedatei unter `%ProgramData%` (Review-Befund 4): Prüfung im Programm – sie gilt nur, wenn sie Administratoren oder SYSTEM gehört und für andere nicht beschreibbar ist. Umsetzung mit Paket B | auf dem Terminal Server dürfen „Benutzer“ unter `C:\ProgramData` Ordner und darin Dateien anlegen (`icacls`: `(CI)(WD,AD,WEA,WA)`); wirkt auch bei Installation pro Benutzer |
| 2026-11-30 | Reihenfolge: Paket A der Review-Befunde, dann F4 in zwei Schritten (F4a Workflow und PDF, F4b Oberfläche), dann Paket B vor F5 | F4 baut auf den in Paket A korrigierten Stellen auf; Bericht zwischen den Schritten |
| 2026-11-30 | Liste mit Angeboten (F4b): Filter „Belegart“ (Alle/Rechnungen/Angebote, Vorgabe Alle); Status der Angebote Entwurf/Erstellt/Versendet mit zweitem Etikett angenommen/abgelehnt/abgerechnet („abgerechnet“ vor der Entscheidung, auch im Statusfilter); offene Summe und Exportsummen nur aus Rechnungen, Zähler „Belege“; Export mit Angeboten und Spalte „Belegart“; Befehle Neues Angebot, Rechnung aus Angebot, Angenommen/Abgelehnt/Entscheidung zurücknehmen; Storno, Korrektur und Prüfung nur für Rechnungen; drei Demo-Angebote | Rückfragen 1–6 vor F4b, Empfehlungen übernommen |
| 2026-12-01 | Release-Pipeline (Review-Befund 10) wird nicht gehärtet | vom Nutzer als überflüssig bewertet |
| 2026-12-01 | Beträge auf der Rechnung brechen nie um; passt einer nicht in seine Spalte, blockiert das das Finalisieren (im Layout-Editor Hinweis) | eine Zahl über zwei Zeilen ist missverständlich; lieber das Layout anpassen |
| 2026-12-01 | Briefbogen mit unlesbarem Inhalt wird abgelehnt | ungeprüft könnte die Rechnung kein gültiges PDF/A werden |
| 2026-12-01 | Vorgabedatei unter `%ProgramData%` gilt nur, wenn sie Administratoren/SYSTEM gehört und von anderen nicht änderbar ist; sonst Meldung beim Start | Benutzer dürfen dort Dateien anlegen (Befund 4) |
| 2026-12-01 | Geänderte Bankverbindung oder Steuerdaten der Absendefirma: Rückfrage vor dem Speichern, danach fallen ihre freigegebenen Rechnungen auf „zur Prüfung“ | beide stehen auf der Rechnung und gehören zur Freigabe |
| 2026-12-01 | Nach einem Datenbankfehler beim Filtern springen Auswahlfelder auf den bisherigen Wert zurück, die Suche behält den Text | Filter und Liste passen zusammen; Getipptes geht nicht verloren |
| 2026-12-01 | Nur eine Spalte „Belegart“ (Rechnung, Korrektur zu …, Storno zu …, Angebot) statt „Belegart“ und „Art“; Kurzform „Korrektur“ bleibt | beide zeigten meist dasselbe und verwirrten (Test des Nutzers); Korrektur und Storno sind eigene Belegarten |

## 13. Offene Punkte und nächste Schritte

**Offen: Befunde des Code-Reviews vom 2026-11-29** (Stand F3). Behoben sind die beiden hohen Befunde (Update-Skript v8,
Kapitel 3.4; Schließen mit „Jetzt speichern?“) und seit 2026-11-30 fünf mittlere (Paket A: überdruckte Beschriftung
„Unsere Auftragsnummer“, Hänger im Umbruch und nicht lesbares Layout, Einzelpreis bei Nettopreisen im XML,
liegenbleibende Druckkopien, stille Datenbankfehler in Bindungen – Kapitel 4.4, 8.3, 8.4, 9.1, 10). Die übrigen – vier
mittlere, darunter die Vorgabedatei unter `%ProgramData%`, sowie die niedrigen – stehen mit Fundstelle, Nachweis und
Abhilfe in `docs/REVIEW-BEFUNDE.md`; vor F5 (Release) durchgehen.

**Geplant: Kundenfeedback nach der Präsentation – Layout, Prüfstatus, Angebot** (Entscheidungen 2026-11-29 in Kapitel 12;
Schätzung 11–17 PT). Das Tutorial-Video pausiert so lange.

| Phase | Inhalt | Aufwand |
|---|---|---|
| F1 | **Layout** (ohne Schemaänderung, Layout-JSON mit Vorgabewerten, bestehende Layouts unverändert): Layoutart „Informationsblock rechts“ (bisher) oder „Bezugszeile“ (nach der Beispielrechnung, Entscheidungen 2026-11-29); Textarten (Titel, Informationsblock, Tabelle, Steuerzeilen, Endbetrag, Hinweise, eigene kleine Schrift); „Nummer hinter dem Titel“ (dann nicht im Informationsblock); Beschriftungen je Firma (Bestellnummer, Referenz, Leistungsdatum, Spaltenköpfe, Endbetrag; Maske zeigt sie ebenfalls); Ausblenden von Kundennummer, Fälligkeit und Preis-Hinweis; Menge in Stück bei „1000 Stück“; Vorlagen „Standard“ und „Bezugszeile“; Platz für „Unsere Auftragsnummer“; Version 0.9.0 | 4–5 PT |
| F2 | **Schemaversion 8** für beide Datenbanken: `document_type`, Status „zur Prüfung“/„freigegeben“ (Rechnung) und Angebotsstatus, „gültig bis“, Bezug Rechnung → Angebot, Nummern-Index je Firma und Dokumenttyp; Sperr-Trigger (änderbar bis „freigegeben“, gesperrt ab finalisiert bzw. erstellt); Sichten und `invoice_totals` nur für Rechnungen; Migration SQLite 7 → 8 (Fixture `schema-v7.db` vorher anlegen), `ferdinand-update-v8.sql` (Einrichtungsskript v7 einfrieren), Momentaufnahmen | 2–3 PT |
| F3 | **Prüfablauf**: Einstellung je Firma, Einreichen/Freigeben/Zurückweisen (mit Begründung), Rückfall auf „zur Prüfung“ bei Änderung, Finalisieren nur aus „freigegeben“ (wenn aktiv), Protokoll, Liste und Filter, Tests | 2–3 PT |
| F4 | **Angebot**: Anlegen, Maske (Gültig bis, Einleitung/Schluss, kein Leistungsdatum), PDF/A ohne XML im selben Layout, Ablage, Status, „Rechnung aus Angebot“, „abgerechnet“ beim Finalisieren der Rechnung, Liste/Filter/Suche/Export, Tests – in zwei Schritten: F4a Abläufe und PDF, F4b Oberfläche (beide erledigt) | 4–6 PT |
| F5 | Anleitungen, Bildschirmfotos, Version, Prüfliste Terminal Server (erledigt, Version 0.9.0) | 1–2 PT |

**Stand 2026-12-01 (F5):** Bedienungs- und Einrichtungsanleitung auf 0.9.0 nachgezogen (Angebote, Prüfung vor dem
Finalisieren, Belegart, Auftragsnummer, Layout mit Aufbau/Gestaltung/Beschriftungen und Betragsgrenzen, Update
0.8 → 0.9 mit `ferdinand-update-v8.sql`, geschützte Vorgabedatei, neue Sichten), alle Bildschirmfotos neu, zusätzlich
„Prüfbereich“ (`b20`, im Demo-Modus) und „Angebotsmaske“ (`b21`). Auf Wunsch des Nutzers wird 0.9.0 ausgeliefert, um
auf dem Terminal Server weiter zu testen; Tutorial-Videos bis 1.0.0 zurückgestellt.

**Prüfliste für 0.9.0 auf dem Terminal Server** (nach dem Test entfernen, Befunde als offene Punkte übernehmen):

1. **Update SQLite 0.8.x → 0.9.0**: Programm beenden, Installer ausführen; beim ersten Start entsteht
   `ferdinand.db.v7.bak`, Rechnungen, Spalteneinstellungen und Protokoll sind unverändert da. Die Spalte „Art“ heißt
   „Belegart“.
2. **Update SQL Server 7 → 8**: `ferdinand-update-v8.sql` mit `db_owner` ausführen („Update auf Schemaversion 8
   abgeschlossen“), ein zweiter Lauf bricht ohne Änderung ab; ein Arbeitsplatz mit 0.8.x meldet danach „Bitte
   FERDInAND aktualisieren“, 0.9.0 startet. Auswertungskonto liest `v_rechnungen` und `v_angebote`.
3. **Vorgabedatei** `C:\ProgramData\Ferdinand\ferdinand.settings.json`: von einem Administrator angelegt → gilt;
   von einem Benutzer angelegt (vorher Datei entfernen) → Meldung beim Start, eigene Einstellungen gelten.
   `icacls` des Ordners notieren.
4. **Angebote** (zwei Benutzer, SQL Server): Angebot anlegen (Nummernvorschlag), erstellen (Ablage
   `Angebote\<Jahr>`), als versendet markieren, angenommen; Rechnung aus Angebot, finalisieren → „abgerechnet“;
   „Unser Angebot“ auf dem PDF; Excel-Export mit Summe ohne Angebote.
5. **Prüfung vor dem Finalisieren** (zwei Benutzer): bei einer Firma einschalten, Benutzer A reicht ein, B gibt frei,
   A finalisiert; Zurückweisen mit Begründung; Änderung nach Freigabe → „Zur Prüfung“; IBAN der Firma ändern →
   Rückfrage, Freigabe fällt zurück, Protokoll zeigt „Freigabe zurückgenommen“.
6. **Layout**: Firma auf „Bezugszeile“ umstellen, Rechnung finalisieren, PDF mit Mustang bzw. im PDF-Programm ansehen;
   „Informationsblock rechts“ mit 12 pt und einem Betrag ≥ 10.000 € → Finalisieren wird abgelehnt.
7. **Bisherige Punkte aus 0.8** (dort nicht getestet): Suche, Spalten je Benutzer mit zwei Benutzern, Auswertungen.
8. **Gleichzeitig**: dieselbe Rechnung in zwei Sitzungen als versendet markieren → Hinweis statt Fehler; Datenbank
   kurz nicht erreichbar (z. B. Netzwerk trennen) → Filter springt nach der Meldung zurück.

**Stand 2026-12-01 (Paket B, Schritt B3):** niedrige Review-Befunde erledigt (Liste in `docs/REVIEW-BEFUNDE.md`),
ohne Schemaänderung; neu sind u. a. die Prüfung „Leistungsdatum oder Leistungszeitraum, nicht beides“, die
Zusatzzeile der Lieferanschrift in PDF und XML und der Hinweis bei ersetzter Schrift. Zurückgestellt bleiben u. a. die
Datenbankzugriffe auf dem UI-Thread. Damit ist Paket B abgeschlossen; nächster Schritt **F5** (Anleitungen,
Bildschirmfotos, Version, Prüfliste Terminal Server).

**Stand 2026-12-01 (Paket B, Schritt B1):** Review-Befunde 4, 9, 11 und die Freigabe mit Stammdaten erledigt, dazu
die Punkte 7/8 aus F4b und das Nachspiel aus Paket A (Einzelheiten in `docs/REVIEW-BEFUNDE.md`); Befund 10 entfällt.
Nächster Schritt **B3** (niedrige Befunde, Umfang wie am 2026-11-30 vorgeschlagen), danach F5.

**Stand 2026-11-30 (F4b):** Oberfläche für Angebote erledigt (Kapitel 7.4 „Oberfläche“ und „Maske“), ohne
Schemaänderung: `InvoiceRepository.List` mit `documentType: null` für alle Belege und Filter nach Angebotsstand
(`OfferListState`, „abgerechnet“ per Unterabfrage), `InvoiceSummary` mit Belegart, Entscheidung, „abgerechnet“ und
„Gültig bis“, Suche auch in Einleitung und „Gültig bis“; Spalte „Art“ heißt „Belegart“ und zeigt auch „Angebot“
(zunächst als eigene Spalte, nach dem Test am 2026-12-01 zusammengelegt), neue Spalte „Gültig bis“ (ausgeblendet);
Export mit Spalte „Belegart“ und „Vermerk“ (statt „Korrektur“, auch Stand des Angebots); drei
Demo-Angebote (abgerechnet mit RE-…-0106, erstellt, Entwurf). Anleitungen und Bildschirmfotos folgen in F5. Danach
Paket B der Review-Befunde. Vom Nutzer entschieden, mit Paket B umzusetzen: (1) der Nummernvorschlag für Angebote
überspringt auch Nummern von Entwürfen (nur der Vorschlag; eindeutig bleibt die Nummer erst beim Erstellen); (2) das
Protokoll zeigt Einträge von Angeboten als „Angebot“, „erstellt“ und „Angebotsnummer“ (nur Anzeige, keine
Schemaänderung).

**Stand 2026-11-30 (F4a):** Abläufe und PDF für Angebote erledigt (Kapitel 7.4, 8.2), ohne Schemaänderung:
Prüfregeln und Bezeichnungen, Angebots-PDF ohne XML, Ablage im Unterordner `Angebote`, „Rechnung aus Angebot“ mit
Bezug auf PDF und im XML, Entscheidung des Kunden, „abgerechnet“, Nummernvorschlag; Tests für beide Datenbanken und mit
Mustang. Es fehlt die Oberfläche (**F4b**): gemeinsame Liste mit Spalte „Belegart“ und Filter, Maske für Angebote,
Befehle (Neues Angebot, Rechnung aus Angebot, Entscheidung), Export, Demodaten. Bis dahin lassen sich Angebote im
Programm nicht anlegen. Für F4b: `MainViewModel` listet nur Rechnungen (`List(documentType: …)` kennt bisher keine
gemischte Abfrage); die Maske muss `OfferId` und `Offer` aus dem geladenen Beleg in `BuildInvoice` übernehmen, sonst
fehlt die Zeile „Unser Angebot“ in der Vorschau; offene Summe, Korrektur- und Prüfbefehle nur für Rechnungen. Der in F2
notierte Fall „Angebotsentwurf löschen, auf den ein Rechnungsentwurf verweist“ entsteht über das Programm nicht mehr
(Rechnung nur aus erstellten Angeboten); eine eigene Meldung dafür gibt es nicht.

**Stand 2026-11-29 (F3):** Prüfablauf erledigt (Kapitel 7.0): Einstellung je Firma, Einreichen/Freigeben/Zurückweisen
in der Maske, Rückfall auf „zur Prüfung“ bei Änderung, Finalisieren nur freigegeben (Maske, Workflow, Datenbank-
Transaktion), Status und Filter in der Liste, Protokoll. Ohne Schemaänderung.

**Stand 2026-11-29 (F2):** Schemaversion 8 für beide Datenbanken erledigt (Kapitel 3.1–3.4): Spalten für Angebote,
Prüfung und eigene Auftragsnummer, Sperr-Trigger mit Angebotsentscheidung, Nummern je Belegart, Migration SQLite 7 → 8
(Fixture `schema-v7.db`), `ferdinand-update-v8.sql` (eingefrorenes Einrichtungsskript v7), Sichten, Momentaufnahmen.
Rechnungslisten, -suche, Nummernprüfung, Summen und Korrekturen schließen Angebote aus. „Unsere Auftragsnummer“
(BT-14) durchgängig: Maske, PDF (Informationsblock bzw. Bezugszeile, Beschriftung änderbar), Suche, Listenspalte,
Protokoll, XML (mit Mustang geprüft); damit gibt die Vorlage „Bezugszeile“ die Beispielrechnung auch senkrecht genau
wieder. Noch ohne Oberfläche für Prüfung und Angebote (F3/F4).

Regeln für F3 (aus F2): Der Fingerabdruck der Freigabe wird über den Inhalt ohne `ReviewStatus`,
`ApprovedFingerprint`, `ReviewNote` und `OfferDecision` gebildet (sonst änderte das Setzen der Freigabe den Wert, mit
dem verglichen wird). Speichern einer freigegebenen Rechnung mit anderem Inhalt setzt `review_status` zurück auf
`InReview` (die Sicht `v_rechnungen.pruefstatus` liest nur die Spalte); Finalisieren prüft zusätzlich den
Fingerabdruck. Für F4: Ablage unter `<Ablage>\<Firma>\Angebote\<Jahr>\`; Löschen eines Angebotsentwurfs, auf den ein Rechnungsentwurf verweist (Fremdschlüssel →
verständliche Meldung); beim Finalisieren eines Angebots kein XML erzeugen.

**Stand 2026-11-29:** F1 erledigt (Kapitel 8.3/8.4, Version 0.9.0); Anleitung und Bildschirmfotos folgen später (auf Wunsch des Nutzers zurückgestellt). Die Vorlage „Bezugszeile“
gibt die Beispielrechnung des Kunden waagerecht mit bis zu 0,6 mm Abweichung wieder, senkrecht bis zur Bezugszeile
genau; ab der Bezugszeile steht alles 3,9 mm höher, weil die Zeile „Unsere Jobnummer“ fehlt (Feld kommt mit F2). Nicht
nachgebildet: Trennzeichen „*“ in der Absenderzeile (FERDInAND: „·“). Bekannte Grenze: In der Spalte „Auflage“
(17 mm bei 11 pt) bricht eine Stückzahl ab 1.000.000 innerhalb der Zahl um. Bestehende Layouts sind unverändert
(einmaliger Vergleich von 66 Referenz-PDFs vor/nach dem Umbau).

**Geplant vor 1.0.0: Suche, Spaltenauswahl, Auswertungssichten** (Entscheidungen 2026-11-26 in Kapitel 12; Schätzung
6,5–9 Personentage). Möglichst vor der Präsentation; die Entscheidung über 1.0.0 fällt danach.

| Phase | Inhalt | Aufwand |
|---|---|---|
| S1 | **Globale Suche** in der Rechnungsliste (ohne Schemaänderung): zusätzlich Bestellnummer, Ihre Referenz, Ansprechpartner, Freitext, Zahlungsbedingungen, Bezug der Korrektur, Straße/Ort des Empfängers, Name der Lieferadresse, Bezeichnung und Beschreibung der Positionen (`EXISTS`); Datumseingaben (`TT.MM.JJJJ`, `MM.JJJJ`, `JJJJ`) gegen Rechnungs-, Leistungs- und Fälligkeitsdatum; Beträge (`348,75`) gegen den Gesamtbetrag; mehrere Suchwörter müssen alle zutreffen; keine Anzeige, wo der Treffer lag. **Filter Empfänger** als Auswahlliste neben Status und Absendefirma („Kundennummer – Name“, sortiert nach Name, mit Eingabe zum Suchen), filtert über `recipient_id`; Tests für beide Datenbanken | 1,5–2 PT |
| S2 | **Spaltenauswahl der Liste je Benutzer in der Datenbank**: alle Kopfdaten einer Rechnung einblendbar, Reihenfolge änderbar (Dialog mit Liste zum An-/Abhaken und Verschieben, zusätzlich Ziehen der Spaltenköpfe), Vorgabe wie heute; neue Tabelle `user_settings` (Benutzer, Schlüssel, Wert) – Benutzer bei SQL Server serverseitig (`ORIGINAL_LOGIN()`), bei SQLite der Windows-Anmeldename; `ui.json` wird beim ersten Start übernommen; Listenabfrage liefert die zusätzlichen Kopfdaten | 2,5–3,5 PT |
| S3 | **Auswertungssichten** (nur SQL Server, Variante A): `ferdinand.v_rechnungen`, `v_positionen`, `v_empfaenger`, `v_absendefirmen` mit deutschen Spaltennamen und echten Typen (`date`, `datetimeoffset`, `decimal`) über `JSON_VALUE`/`TRY_CONVERT`; Leserecht für eine eigene Rolle (z. B. `ferdinand_auswertung`) | 1–1,5 PT |
| S4 | **Gemeinsame Schemaversion 7** für beide Datenbanken (Tabelle aus S2, Sichten aus S3): SQLite 6 → 7 (Migration mit Sicherung), SQL Server 2 → 7 (Update-Skript `ferdinand-update-v7.sql`, prüft auf Version 2); ab dann erhöht jede Schemaänderung die Version beider Datenbanken (ggf. Migration ohne Strukturänderung). Momentaufnahmen und Dateinamen nach der gemeinsamen Nummer; Anleitungen, Bildschirmfotos, Version 0.8.0, Prüfliste Terminal Server | 1,5–2 PT |

**Stand 2026-11-26:** S1 erledigt (Suche und Empfängerfilter, Export nennt den Filter; Bedienungsanleitung angepasst,
Bildschirmfotos folgen mit S4). S2 erledigt einschließlich der gemeinsamen **Schemaversion 7** aus S4 (SQLite 6 → 7
mit Sicherung `v6.bak`, SQL Server 2 → 7 mit `ferdinand-update-v7.sql`, Momentaufnahmen, Anleitungen). S3 erledigt
(ebenfalls in Version 7): `invoice_totals` in beiden Datenbanken, fünf Auswertungssichten und Rolle
`ferdinand_auswertung` bei SQL Server, Abschnitt „Auswertungen“ in der Einrichtung. S4 erledigt: alle
Bildschirmfotos neu (zusätzlich „Spalten auswählen“), Version 0.8.0. Der Test von 0.8 auf dem Terminal Server
entfällt (Entscheidung 2026-11-29); seine Inhalte (Suche, Spalten mit zwei Benutzern, Auswertungen) gehen in die
Prüfliste für 0.9.0 (F5) ein.

**Tutorial-Video** (Entscheidungen 2026-11-27 in Kapitel 12; Schätzung 4,5–5 PT):

| Phase | Inhalt | Aufwand |
|---|---|---|
| V1 | Drehbuchformat, Vertonung (Anbieter austauschbar, Zwischenspeicher), Untertitel, Kapitelmarken, Zusammenschnitt aus Standbildern; erstes Video mit den Bildern der Bedienungsanleitung | 1,5 PT |
| V2 | Bewegte Szenen: Aufnahme mit ffmpeg im Demo-Modus (keine echten Anmeldenamen oder Pfade im Bild), echte Maus- und Tastatureingabe, Dauer nach Tonlänge; Aufnahme in C# in `TutorialBuild` (nicht in `screenshots.ps1`); Zoom auf feste Ausschnitte | 1,5–2 PT |
| V3 | Vollständiges Drehbuch zum Rechnungsablauf (5–8 min), Text und Aussprache abstimmen | 1 PT |
| V4 | Doku, Feinschliff, ggf. Klick-Markierung am Mauszeiger | 0,5 PT |

**Stand 2026-11-27:** V1 erledigt – `tools/TutorialBuild`, `docs/tutorial/`; erstes Video (4:53 min) mit ElevenLabs
gebaut und geprüft (Bild und Ton gleich lang, Untertitel, 9 Kapitel, −16 LUFS). Ursprünglich war OpenAI vorgesehen; da
OpenAI die Sprachmodelle von `/v1/audio/speech` am 6. Januar 2027 abschaltet, vertont jetzt ElevenLabs. V2 erledigt
(2026-11-27): Aufnahmen im Demo-Modus mit echter Maus- und Tastatureingabe (C# in `TutorialBuild`, Elemente über Name
oder Beschriftung), Temp-Ordner per `subst` auf neutralem Laufwerk; Kapitel 2 und 3 werden live aufgenommen, die
übrigen bleiben bis V3 Standbilder. Ohne Änderung am Programm.

Offen nach der Präsentation: **Variante B** – Stammdaten und Rechnungskopien als einzelne Spalten statt JSON, echte
Datums- und Zahlentypen in den Tabellen (7–10 PT, Eingriff in Sperr-Trigger, Konflikterkennung und Bestandsdaten;
SQLite bliebe bei Text). Nur, wenn die Sichten aus S3 für Auswertung bzw. die zentrale Anwendung nicht reichen; ein
Import in FERDInAND wäre ein eigenes Vorhaben (Kundennummern, Protokoll).

Idee, vorerst zurückgestellt (2026-11-27): **Datenbank schon im Installer einrichten.** Nur bei „Für alle Benutzer“:
eigene Seite nach dem Kopieren der Dateien (Einzelplatz mit Datenordner oder SQL Server mit Server, Datenbank,
Verschlüsselung, PDF-Ablage), „Verbindung testen“ über das installierte Programm (neuer Schalter, z. B.
`Ferdinand.exe --check-database …`, gleiche Prüfung wie beim Start inkl. Schemaversion), schreibt
`%ProgramData%\Ferdinand\ferdinand.settings.json`; bei Updates vorhandene Werte anzeigen. Optional Parameter für die
unbeaufsichtigte Installation (`/DBMODE=sqlserver /SERVER=… /DATABASE=…`). Einschränkung: Der Test läuft mit dem
installierenden Konto (meist Admin) und beweist nicht die Rechte der Benutzer (Rolle `ferdinand_benutzer`).
Schätzung 1,5–2,5 PT.

**Geplant vor 1.0.0: Bearbeitungsprotokoll** (Entscheidungen 2026-11-26 in Kapitel 12; Schätzung 8–11,5 Personentage inkl.
Gesamtprotokoll). Wer wann was geändert hat, an jeder Rechnung, jedem Stammdatensatz und jeder ändernden Aktion
(Rechnungen: angelegt/dupliziert/Storno/Korrektur, gespeichert, gelöscht, finalisiert, versendet, Datei
wiederhergestellt; Absendefirmen inkl. Briefbogen und Layout; Empfänger inkl. Kundennummer; Admin-PIN, PDF-Ablage).
Rechnungen, die vor der Einführung entstanden sind, haben keine Historie.

| Phase | Inhalt |
|---|---|
| L1 | Datenmodell: `audit_log` mit Sperr-Triggern in beiden Datenbanken; SQLite Schema 6 mit Migration 5 → 6 (Sicherung vorher), SQL Server Schema 2 mit erstem Update-Skript für die IT; Momentaufnahmen, Tests |
| L2 | Protokollierung in allen ändernden Abläufen (Repositories, Workflow) in derselben Transaktion; feldgenaue Unterschiede mit deutschen Feldnamen; Benutzerermittlung; Tests inkl. Mehrbenutzer |
| L3 | Oberfläche: Rechnungsmaske („Zuletzt bearbeitet von …“, aufklappbare Bearbeitungshistorie), Absendefirmen und Empfänger ebenso, Spalte „Zuletzt bearbeitet von“ in der Liste, Fenster „Datei → Protokoll“ mit Filtern und Excel-Export |
| L4 | Anleitungen, Bildschirmfotos, Konzept, Version 0.7.0, Prüfliste für den Terminal Server |

**Stand 2026-11-26:** L1 bis L3 erledigt (Schema 6 bzw. 2 mit `audit_log`, Migration SQLite 5 → 6, Update-Skript SQL Server
1 → 2; Protokollierung aller ändernden Abläufe und Anzeige in der Oberfläche, Kapitel 3.6). L4 erledigt: Anleitungen
(„Bearbeitungshistorie und Protokoll“ in „Bedienung“, Update auf 0.7.0 und „Bearbeitungsprotokoll“ in „Einrichtung“),
alle Bildschirmfotos neu (zusätzlich Historie und Protokollfenster), Version 0.7.0. **Test auf dem Terminal Server**
mit v0.7.0 am 2026-11-26 erfolgreich (Update von 0.6.0 mit SQLite und SQL Server, Protokoll mit zwei Benutzern);
Prüfliste entfernt. Damit ist das Bearbeitungsprotokoll abgeschlossen; nächster Schritt ist die Auslieferung als 1.0.0.

**Geplant: Mehrbenutzerbetrieb mit SQL Server** (Entscheidungen in Kapitel 12; Schätzung 17–28 Personentage inkl. PDF-Ablage in der Datenbank):

| Phase | Inhalt |
|---|---|
| M1 | Datenschicht für zwei Datenbanken vorbereiten (Verbindung, SQL-Dialekt, Fehlerübersetzung); reines Umbauen, SQLite-Verhalten und Schema 5 unverändert |
| M2 | SQL-Server-Schema im Schema `ferdinand` (Tabellen, gefilterte Indizes, GoBD-Trigger als `AFTER` mit `THROW`, Versionstabelle, Tabelle für Rechnungs-PDFs), Repositories für SQL Server, Einrichtungsskript mit Rolle ohne DDL-Rechte, Data-Tests gegen beide Datenbanken (LocalDB, Kompatibilitätsgrad 150) |
| M3 | Mehrbenutzer-Logik: Sitzungssperre nur bei SQLite; Konfliktprüfung beim Speichern (Rechnungen über `Fingerprint`, Stammdaten über `updated_at`); Kundennummer atomar; verständliche Meldung bei doppelter Rechnungsnummer; „Aktualisieren“; Ablehnung älterer Programmversionen; Konkurrenztests |
| M4a | Datenbank-Einstellungen (Datenbankart; Server, Datenbank und Verschlüsselung als Felder, immer Windows-Anmeldung), Verbindungstest, Statuszeile und Info-Fenster, eigene Meldung bei nicht erreichbarem SQL Server |
| M4b | PDF in der Datenbank: Wahl der Ablage (Vorgabe Datenbank plus Datei), PDF aus der Datenbank öffnen, drucken und für den Versand bereitstellen, Datei neu erzeugen |
| M5 | Anleitungen, Konzept, Installer, Bildschirmfotos; Test auf dem Terminal Server |

**Stand 2026-11-25:** M1 bis M4 erledigt; von M5 Anleitungen (SQL-Server-Kapitel in „Einrichtung“, „Mit mehreren
Personen arbeiten“ in „Bedienung“), Bildschirmfotos (`screenshots.ps1` erzeugt die SQL-Server-Bilder mit einer
temporären LocalDB-Datenbank), Installer (Einrichtungsskript unter `SQL\`, auch im Release) und Programmname
„FERDInAND“ erledigt. **Test auf dem Terminal Server** mit v0.6.0 nach `docs/TESTPLAN-SQLSERVER.md` am 2026-11-26
ohne Auffälligkeiten abgeschlossen; damit ist M5 erledigt (Prüfliste entfernt). 1.0.0 bei Auslieferung, nach dem
Bearbeitungsprotokoll (L1–L4).

Release-Probelauf mit M4b grün (2026-11-25, Tests 13:49 min). Danach Testlaufzeit verkürzt (Pool von
Testdatenbanken, Mustang-JIT): lokal 8 min → 1,5 min, auf dem Runner 13:49 → 3:37 min (gesamte Action 17:23 → 6:41 min).
**Fachlich mit der Steuerberatung zu bestätigen:**

- Variante (b) weist in etwa jedem sechsten Fall eine USt aus, die 1 Cent über der im Brutto enthaltenen liegt
  (1,22 € enthalten 0,1948 €, ausgewiesen 0,20 €). Formal ein möglicher überhöhter Steuerausweis (§ 14c UStG),
  betragsmäßig unbedeutend. Der Validator akzeptiert es; eine steuerliche Freigabe ist nicht dokumentiert.
- Kumulierte Teilkorrekturen können in der USt um 1 Cent über der Ursprungsrechnung liegen (Grenze auf Brutto je
  Steuergruppe, Steuer je Beleg herausgerechnet). Bleibt vorerst so.
- Der Pflichthinweis bei AE/K (§ 14a UStG) ist änderbar; der VATEX-Code wird immer geschrieben.

**Bekannte Einschränkungen (Stand Code):**

- Hinweise erscheinen beim Finalisieren zweimal (Bestätigung und Erfolgsmeldung).
- Eine *getrennte*, nicht abgemeldete RDP-Sitzung hält die Sitzungssperre weiter („wird verwendet von …“).
- „Stornieren“, „Rechnungskorrektur“ und „Korrektur Altrechnung…“ legen den Entwurf sofort an; bei Abbruch bleibt er
  in der Liste (zählt nirgends mit, lässt sich löschen).
- Ein eigener Nummernkreis für Stornos/Korrekturen (z. B. „ST-…“) wird nicht erzwungen.
- Firmen mit reserviertem oder sehr langem Ordnernamen legen neue Rechnungen ggf. in einem anderen Ordner ab als
  ältere; alte bleiben über den relativen Pfad erreichbar.
- Jeder Benutzer installiert selbst; die Programmversionen können auseinanderlaufen. Eine neue Schemaversion
  erzwingt dann das gleichzeitige Update aller.

**Fortschreibung:** Neue Entwicklungsschritte werden hier eingearbeitet, nicht als Protokoll angehängt: neue Regeln
ins passende Kapitel, neue Entscheidungen mit Datum und Begründung in Kapitel 12, Erledigtes verschwindet aus
Kapitel 13. Vor einem Schritt werden offene Fragen als nummerierte Rückfragen mit Empfehlung geklärt (`CLAUDE.md`).
