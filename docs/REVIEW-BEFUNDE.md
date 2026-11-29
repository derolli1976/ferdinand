# Review vom 2026-11-29 – offene Befunde

Arbeitsliste für die nächste Session. Geprüft wurde der Stand `3aa6fa7` (F3, Version 0.9.0, nicht ausgeliefert). Die
Befunde 1 und 2 sind mit `1b9526c` behoben; alles Weitere ist **offen** und noch nicht mit dem Nutzer priorisiert.
Erledigte Befunde hier streichen; ist die Liste leer, die Datei löschen und die Verweise in `CLAUDE.md` und
`docs/KONZEPT.md` (Kapitel 13) entfernen.

## Wie geprüft wurde

- Core, Application und Data: vollständig gelesen. App sowie Output, Tools, Installer und Release-Workflow: von zwei
  Review-Agenten gelesen; ihre hohen und mittleren Befunde wurden am Code gegengeprüft.
- Build und alle Tests waren vor und nach den Korrekturen grün (zuletzt 1.125 Tests).
- Jeder Befund trägt eine Angabe, wie sicher er ist:
  - **belegt** – per Versuch nachgestellt (Werte stehen beim Befund),
  - **am Code geprüft** – die Stelle wurde gelesen, das Verhalten folgt daraus, ist aber nicht nachgestellt,
  - **gemeldet** – vom Review-Agenten gemeldet, nicht gegengeprüft. Vor dem Beheben erst nachstellen.
- Zeilennummern gelten für den Stand `3aa6fa7` und können um einige Zeilen abweichen.

## Entscheidungen des Nutzers (2026-11-29)

- Die Update-Skripte v2 und v7 bekommen **keinen** Wächter (bleiben wortgleich wie veröffentlicht).
- Die Befunde ab 3 werden nicht am 2026-11-29 behoben. Reihenfolge und Umfang vor Beginn mit dem Nutzer klären
  (nummerierte Rückfragen mit Empfehlung, wie in `CLAUDE.md`).
- Offen zu Befund 4: wo die Vorgabedatei unter `%ProgramData%` abgesichert wird (siehe dort).

## Erledigt (`1b9526c`)

1. **Update-Skript v8** führte nach einem Fehler die folgenden Batches einzeln aus (`sqlcmd` ohne `-b`, Management
   Studio) und entfernte so den Sperr-Trigger. Jetzt Wächter nach jedem Änderungs-Batch (`UpdateScript(guarded: true)`),
   Tests mit `RunScriptContinuing`.
2. **„Jetzt speichern?“ beim Schließen**: Eine Ausnahme schloss das Fenster trotzdem. Jetzt `WindowClosing.MayClose`
   in Rechnungsmaske, Layout-Editor, Absendefirmen und Empfänger. Noch nicht im laufenden Programm mit getrennter
   Datenbank durchgespielt; `WindowClosingTests` ist der erste Test, der ein Fenster öffnet, und lief noch nicht auf
   dem GitHub-Runner.

## Mittel

### 3. „Unsere Auftragsnummer“ wird im Standardlayout überdruckt – belegt (Messung), nicht im PDF angesehen

- Stelle: `src/Ferdinand.Output/Pdf/InvoicePdfRenderer.cs:197` – `w.Text(label, w.Small, l.Info.X, y, labelWidth);`
  Der Rückgabewert (Höhe) wird verworfen; die Zeilenhöhe kommt nur aus dem Wert.
- Messung (Arial 7,5 pt, WPF-Textmessung): Beschriftungsspalte 27,3 mm (65 mm × 0,42). „Unsere Auftragsnummer“ ist
  28,7 mm breit und bricht um; alle anderen Vorgabetexte passen (längster: „Rechnungsnummer“ 23,1 mm).
- Folge: Die zweite Zeile „Auftragsnummer“ wird von der nächsten Beschriftung überdruckt; steht sie zuletzt, ist die
  Unterkante des Blocks zu klein. Gilt ebenso für eigene Beschriftungen (bis 60 Zeichen) und größere Schrift.
- Abhilfe: `y += Max(LineHeight, Höhe der Beschriftung, Höhe des Werts)`, wie es die Bezugszeile schon macht.
- Dazu gehört: `LayoutSample.WorstCase` (`src/Ferdinand.Output/Layout/LayoutSample.cs`) setzt
  `SellerOrderReference` nicht – der Layout-Editor prüft Überlappung also ohne die neue Zeile. Feld ergänzen; danach
  können bestehende Layouts im Editor neue Hinweise zeigen.

### 4. Vorgabedatei unter `%ProgramData%` kann jeder Benutzer anlegen – am Code geprüft, Windows-Rechte nicht getestet

- Stelle: `src/Ferdinand.Application/AppSettings.cs` (`SettingsStore.Load`): Reihenfolge Programmordner →
  `%ProgramData%\Ferdinand\ferdinand.settings.json` → Benutzereinstellungen; die erste vollständige Datei gilt.
  `installer/Ferdinand.iss` legt den Ordner nicht an.
- Szenario: Unter `C:\ProgramData` dürfen Benutzer nach Windows-Standard Unterordner anlegen. Wer auf dem Terminal
  Server `Ferdinand\ferdinand.settings.json` anlegt, lenkt alle Benutzer ohne Vorgabedatei im Programmordner auf eine
  fremde Datenbank und Ablage um.
- Entscheidung offen. Zwei Wege:
  - Installer legt `{commonappdata}\Ferdinand` mit Schreibrecht nur für Administratoren an. Greift nur bei
    Installation „für alle Benutzer“; laut Konzept 2.4 ist die Datei aber gerade für die Installation **pro Benutzer**
    gedacht, bei der der Installer keine Adminrechte hat.
  - Programm akzeptiert die Datei nur, wenn Ordner und Datei einem Administrator bzw. SYSTEM gehören und für normale
    Benutzer nicht beschreibbar sind; sonst überspringen mit Meldung. Wirkt in beiden Installationsarten.
- Im Chat wurde zunächst der Installer empfohlen; wegen der Installation pro Benutzer ist die Prüfung im Programm
  (ggf. zusätzlich der Installer) die robustere Wahl. Vor der Umsetzung die Standardrechte auf dem Terminal Server
  prüfen.

### 5. Druckkopien finalisierter Rechnungen bleiben in `%TEMP%\Ferdinand` – belegt (Dateiverhalten)

- Stellen: `src/Ferdinand.App/Views/PrintWindow.xaml.cs:41` (`File.Copy(_source, _copy, overwrite: true)`),
  `src/Ferdinand.App/Services/PreviewFiles.cs` (`TryDelete`, `DeleteOld`).
- Belegt: Die Kopie einer schreibgeschützten Datei ist `ReadOnly, Archive`; `File.Delete` wirft
  `UnauthorizedAccessException`. Beide Löschwege schlucken die Ausnahme. Quelle ist immer schreibgeschützt (Ablage
  bzw. `PdfCopies.Write`).
- Folge: Jede gedruckte Rechnung hinterlässt dauerhaft eine `vorschau-<guid>.pdf` mit Kundendaten (Konzept
  Kapitel 10 verspricht das Aufräumen).
- Nebenfall: Wird das Fenster während des Kopierens geschlossen (`if (_closed) return;`), wird die Kopie nicht
  gelöscht.
- Abhilfe: nach dem Kopieren Attribute auf `Normal` setzen oder in `TryDelete`/`DeleteOld` vor dem Löschen
  zurücksetzen (so macht es `PdfCopies.DeleteOld`); im `_closed`-Zweig löschen. Test in `PreviewFilesTests`.

### 6. Datenbankfehler beim Filtern und Suchen verschwinden still – am Code geprüft

- Stelle: `src/Ferdinand.App/ViewModels/MainViewModel.cs:102–105` (`OnSearchChanged` usw. rufen `LoadInvoices`),
  `:165` (`Invoices.Clear();` vor den Abfragen).
- Szenario: Die Methoden laufen im Setter einer WPF-Bindung; WPF fängt dort Ausnahmen ab und zeigt nichts. Scheitert
  die Abfrage, bleibt ein leeres Gitter ohne Meldung, die Statuszeile nennt die alte Anzahl.
- Weitere Stellen (gemeldet): Datensatzwechsel mit „Ja, speichern“ in den Stammdaten
  (`MasterDetailViewModel.cs:56`) – Liste zeigt B, Felder zeigen A; Wechsel der Absendefirma in der Maske
  (`OnSelectedSenderChanged`) – Briefbogen und Layout bleiben die der alten Firma.
- Abhilfe: erst in eine lokale Liste lesen, dann tauschen; in den Settern Ausnahmen fangen und über `_ui.Error`
  melden, in den Stammdaten zusätzlich die Auswahl zurücksetzen.

### 7. Nettopreise: Einzelpreis im XML weicht vom PDF ab – belegt

- Stelle: `src/Ferdinand.Core/Calculation/InvoiceCalculator.cs:98` – `PriceFor(net[i], billed, unit.Factor)` rechnet
  den Preis aus dem Positionsnetto zurück, auch wenn der erfasste Preis schon netto ist.
- Belegt (Preisart netto): 57,556 Tsd. Stk à 12,35 € → Netto 710,82 €, XML-Preis **12,3501** je 1000; 3 Std à
  33,335 € → Netto 100,01 €, XML-Preis **33,3367**. In beiden Fällen ginge der erfasste Preis ebenfalls auf. Bei
  glatten Werten (10 Stk à 12,35 €) stimmen beide überein.
- Folge: Das XML ist in sich gültig, zeigt aber einen anderen Einzelpreis (BT-146) als das PDF. Empfänger, die den
  Preis gegen die Bestellung prüfen, sehen eine Abweichung.
- Abhilfe: bei `PriceMode.Net` zuerst `(l.UnitPrice, unit.Factor)` verwenden – die Nachrechnung geht per Konstruktion
  auf (Positionsnetto = round(Menge × Preis)); `PriceFor` bleibt für Bruttopreise. Der vorhandene Test
  `NetPrices_SimplePrice_IsWrittenUnchanged` deckt nur den glatten Fall. Konzept 4.4 anpassen, mit Mustang prüfen.

### 8. Layout-Robustheit: Hänger im Umbruch, `FromJson` ohne Fehlerbehandlung – belegt bzw. am Code geprüft

- **Hänger – belegt.** `src/Ferdinand.Output/Pdf/InvoicePdfRenderer.cs:549` (`Wrap`): Ist ein einzelnes Zeichen
  breiter als die Spalte, ist `n = 0`, es wird endlos `""` angehängt. Nachgestellt mit einem laut `Validate()`
  gültigen Layout: `LayoutConfig.ReferenceLineTemplate with { FontSize = 7, SmallFontSize = 24, ShowTaxColumn = true,
  Labels = … with { TaxHeader = "W", PositionHeader = "W" } }` und `LayoutSample.WorstCase` – die Vorschau war nach
  6 s nicht fertig und hatte 3 GB belegt. **Nur mit Zeitlimit in eigenem Prozess nachstellen.**
  Abhilfe: mindestens ein Zeichen je Zeile übernehmen (`n = Math.Max(1, …)`); zusätzlich in `Validate` die
  abgeleiteten Schriftgrößen an die Grundschrift koppeln.
- **`FromJson` – am Code geprüft.** `src/Ferdinand.Output/Layout/LayoutConfig.cs:310`: defektes JSON oder ein
  unbekannter Enum-Text wirft `JsonException`. Dann scheitern Vorschau und Finalisieren der Firma, und der
  Layout-Editor öffnet nicht mehr („Standard wiederherstellen“ ist unerreichbar). Werte werden beim Laden nicht
  geprüft (`"LineSpacing": 0`, Blockbreite 0, `"Kind": 5`). Heute nur über direkte Datenbankänderung erreichbar;
  wird real, sobald eine neuere Version ohne Schemawechsel einen neuen `LayoutKind` einführt und ein Arbeitsplatz
  noch nicht aktualisiert ist.
  Abhilfe: `JsonException` fangen, `Enum.IsDefined` und `Validate()` prüfen, mit Hinweis auf `Default`
  zurückfallen; `Normalize` darf nie werfen.

### 9. Briefbogen-Prüfung überspringt unlesbare Inhaltsströme – am Code geprüft

- Stelle: `src/Ferdinand.Output/Pdf/TemplateInspector.cs:184` –
  `catch (Exception ex) when (ex is not OutOfMemoryException) { return; }`
- Folge: Scheitert das Lesen eines Seiten- oder Formularinhalts, entfällt für ihn die CMYK-Suche; der Briefbogen wird
  angenommen, spätere Rechnungen sind eventuell kein gültiges PDF/A-3. Welche PDFs den Parser scheitern lassen, ist
  nicht ermittelt.
- Abhilfe: unlesbaren Inhalt als Fehler werten, mindestens als Hinweis „Inhalt konnte nicht geprüft werden“.

### 10. Release-Pipeline prüft nicht, was sie ausliefert – am Code geprüft

Stelle: `.github/workflows/release.yml`.

- `permissions: contents: write` gilt für den ganzen (einzigen) Job, auch bei `workflow_dispatch`; `checkout` ohne
  `persist-credentials: false`. Abhilfe: Job `build` mit `contents: read`, Job `release` nur bei Tags.
- `choco install innosetup` ohne Version und Prüfsumme – der Compiler des Installers kommt ungeprüft aus dem
  Community-Feed. Abhilfe: feste Version mit Prüfsumme oder Download mit SHA-256- bzw. Authenticode-Prüfung (wie bei
  LocalDB).
- Getestet wird der Release-Build der Solution; `dotnet publish … -r win-x64 --self-contained` ist ein eigener Build.
  Weder die veröffentlichte EXE noch der Installer werden gestartet. Abhilfe: EXE mit `--demo` und Zeitlimit starten,
  Dateiversion gegen den Tag prüfen, Installer still installieren; `dotnet list package --vulnerable
  --include-transitive` (steht schon in Konzept 10).
- Niedrig dazu: Actions per Major-Tag statt Commit-SHA, kein `packages.lock.json`; die `.sha256` entsteht im selben
  Lauf wie der Installer (schützt vor Übertragungsfehlern, nicht vor Austausch).
- Unauffällig: keine Script-Injection (Version per Regex geprüft, Tag über `$env:`); LocalDB-MSI per Authenticode,
  Mustang per SHA-256 geprüft.

### 11. Gemeldet, nicht gegengeprüft

- **Stammdatenfenster: letzte Eingabe geht bei Esc, X oder Alt+F4 verloren.** `SendersWindow.xaml` und
  `RecipientsWindow.xaml` binden ohne `UpdateSourceTrigger` (also erst beim Verlassen des Feldes). Steht der Cursor
  noch im geänderten Feld, bleibt `IsDirty` falsch und das Fenster schließt ohne Rückfrage; bei „Ja“ wird ohne das
  letzte Feld gespeichert. Die Rechnungsmaske behebt das nur für die Kundennummer; getippte Datumswerte in den
  `DatePicker`-Feldern sind dort ebenso betroffen. Abhilfe: `UpdateSourceTrigger=PropertyChanged` oder in
  `WindowClosing.MayClose` vor der Rückfrage die Bindung des fokussierten Elements aktualisieren.
- **Beträge werden mitten in der Zahl umbrochen, ohne Layoutbefund.** `InvoicePdfRenderer.cs:278`, `:330`; feste
  Spalten in `LayoutConfig.ColumnWidths` (Einzelpreis 22 mm, Gesamt 24 mm). Bei 12 pt soll ein Positionswert ab
  1.000.000,00 € umbrechen, bei Endbetrag 18 pt schon „12.345,67 €“. Das Konzept nennt diese Grenze nur für die
  Spalte „Auflage“. Abhilfe: Zahlenzellen nie hart umbrechen; passt ein Betrag nicht, blockierender Layoutbefund.

## Niedrig

### Core, Application, Data (selbst gelesen)

- **Freigabe bindet nur den Rechnungsinhalt.** `InvoiceRepository.ContentFingerprint` enthält weder Stammdaten der
  Absendefirma noch Layout und Briefbogen. Eine nach der Freigabe geänderte IBAN wird ohne neue Prüfung finalisiert
  (ohne Admin-PIN durch jeden Benutzer möglich). Mit dem Nutzer klären, ob das zum Vier-Augen-Prinzip gehören soll.
- **Fingerabdruck über das ganze Modell.** `Fingerprint` ist der Hash der JSON-Form von `Invoice`. Kommt in einer
  späteren Version eine Eigenschaft hinzu (z. B. mit F4), gelten alle zuvor erteilten Freigaben als verfallen; die
  Liste zeigt weiter „Freigegeben“, Finalisieren meldet „nach der Freigabe geändert“. Fehlrichtung ist sicher, aber
  verwirrend – beim Erweitern des Modells bedenken (Hinweis in der Update-Prüfliste oder versionierter
  Fingerabdruck).
- **`InvoiceValidator.ValidateTexts`** prüft `SellerOrderReference` (BT-14) und `Recipient.CustomerNumber` (BT-46)
  nicht auf XML-Steuerzeichen (`src/Ferdinand.Core/Validation/InvoiceValidator.cs`, Liste ab ca. Zeile 232). Die
  Maske bereinigt beide Felder; es fehlt nur das Sicherheitsnetz. Mit F4 auch `IntroText` aufnehmen.
- **Sicherung vor der SQLite-Migration.** `SqliteDatabase.EnsureCreated` kopiert nur, wenn
  `ferdinand.db.v<alt>.bak` noch nicht existiert. Bricht das Kopieren ab (Netzlaufwerk), bleibt eine unvollständige
  Datei, und der nächste Start migriert ohne gültige Sicherung. Abhilfe: in eine Zwischendatei kopieren und
  umbenennen. Nur gelesen.

### App (gemeldet)

- Datenbankzugriffe auf dem UI-Thread an häufigen Stellen (`MainViewModel.cs:111–125`, `:166`;
  `InvoiceEditorWindow.xaml.cs:35–40`): Ist SQL Server nicht erreichbar, friert jedes Aktivieren des Hauptfensters
  bis zum Verbindungs-Zeitlimit ein; `Audit.Latest` wird bei jeder Suchänderung neu gelesen.
- „Als versendet markieren“ (`MainViewModel.cs:320`): Markieren zwei Benutzer dieselbe Rechnung, sieht der zweite
  „Unerwarteter Fehler“, die Liste wird nicht neu geladen. Abhilfe: Ausnahme fangen, Hinweis, `Refresh()`.
- „Neuer Empfänger“ (`RecipientsViewModel.cs:81–86`): Ist nichts markiert, leert ein zweites „Neu“ nach „Nein“ die
  Felder nicht; verworfene Werte können im nächsten Empfänger landen. Abhilfe: Felder ausdrücklich leeren wie in
  `SendersViewModel.New`.
- `Services/DemoTitles.cs:34`: `AddValueChanged` hält jedes Fenster am Leben (nur Demo-Modus).
- `InvoiceEditorWindow.xaml.cs:98–101`: Wirft `PdfWebView.ShowAsync`, wird die vorige Vorschaudatei erst beim
  nächsten Start gelöscht.
- `InvoiceEditorViewModel.Preview.cs` (`RenderPreview`): Der Hintergrund-Thread liest `SelectedSender`, `_template`
  und `_layout` live statt aus der Momentaufnahme; bei gleichzeitigem Firmenwechsel kurz falsche Layoutmeldungen.
- Am laufenden Programm prüfen: Schaltfläche „Schließen“ der Rechnungsmaske hat `IsCancel="True"` und
  `Click="CloseClick"` zugleich – nach „Abbrechen“ in der Rückfrage vermutlich eine zweite Rückfrage.

### Output (gemeldet)

- Leistungsdatum und Leistungszeitraum zugleich: Der Validator schließt es nicht aus; das PDF zeigt dann nur das
  Datum, das XML beides (`InvoicePdfRenderer.cs:137`, `ZugferdWriter.cs:88`).
- „Menge in Stück“ bei gemischten Einheiten (`InvoicePdfRenderer.cs:484`): Die Preisbasis je Zeile ist im PDF nicht
  erkennbar; das XML ist richtig.
- Zusatzzeile (`Line2`) der Lieferanschrift erscheint weder im XML noch im PDF; unterscheidet sich die
  Lieferanschrift nur darin, gilt sie als gleich (`ZugferdWriter.cs:87`, `InvoicePdfRenderer.cs:452`). Ob die Maske
  das Feld anbietet, ist nicht geprüft.
- Kategorie O: Das XML lässt die USt-IdNr. des Empfängers weg (BR-O-02), das PDF druckt sie weiter
  (`InvoicePdfRenderer.cs:147`).
- Ausnahmen bei defektem Briefbogen laufen am Meldungsweg vorbei: `TemplateInspector.Inspect` sichert nur das
  Öffnen ab; in `InvoiceWorkflow.CreateDocument` stehen `LoadTemplate` und `Inspect` vor dem `try`.
- Stiller Schriftersatz (`Pdf/Fonts.cs:36`): Fehlt die eingestellte Schrift auf einem Rechner, wird ohne Hinweis mit
  Arial gerendert und finalisiert.
- `PdfDocument` ohne `using` (`InvoicePdfRenderer.cs:51`, `:60`; `PdfASanitizer.cs:29`; `TemplateInspector.cs:38`) –
  kein Leck, nur Idiomatik.
- Rechnungsliste: Netto und USt kommen aus dem Rechenkern, Brutto aus der Zusammenfassung; bei Bruttorechnungen mit
  Rundungsbetrag ist Netto + USt ≠ Brutto (±0,01 €), die Liste hat dafür keine Spalte
  (`MainViewModel.InvoiceList.cs:33`).
- Nicht prüfbar ohne Bibliotheksquellen: ob `AddTradePaymentTerms("", due)` bei reiner Fälligkeit ein leeres
  `ram:Description` erzeugt (`ZugferdWriter.cs:106`); ob `addressLine3: s.Line2` in `LineThree` statt `LineTwo`
  landet (`:58`).

### Tools und Installer (gemeldet)

- `installer/Ferdinand.iss:107`: `[InstallDelete]` mit `{app}\*.dll` löscht bei Neuinstallation in einen vorhandenen
  Ordner alle DLLs. Abhilfe: nur, wenn `{app}\Ferdinand.exe` schon existiert.
- `tools/TutorialBuild/Aufnahme.cs`: Bei Strg+C läuft `finally` nicht – Demo-App, `subst`-Zuordnung und der
  ffmpeg-Rekorder bleiben. Abhilfe: `Console.CancelKeyPress`/`ProcessExit`, Kindprozesse in ein Job-Objekt.
- `tools/TutorialBuild/Bediener.cs:239`, `:89`: Tastatureingaben ohne Prüfung des Vordergrundfensters.
- `tools/TutorialBuild/Stimmen.cs:65`: Der Fehlertext des Dienstes wird ungefiltert ausgegeben; bei 401/403 besser
  eine feste Meldung. Der eigene Code gibt den Schlüssel nirgends aus.
- `tools/TutorialBuild`: Pfade aus Drehbuch, Kommandozeile und `sitzung.json` ungeprüft (`Program.cs:91`,
  `Schnitt.cs:100`, `Drehbuch.cs:98`, `Aufnahme.cs:36`); ffmpeg ohne `-nostdin` und Zeitlimit (`Umgebung.cs:45–58`).
- `tools/DemoData/Program.cs:37`, `:86`: `--sqlserver` legt eine Datenbank an und löscht sie ohne Schutz vor einem
  Tippfehler. Abhilfe: nur `(localdb)\…` zulassen, Namen prüfen.
- `tools/DocBuild/screenshots.ps1:116`: beendet jede laufende `Ferdinand`-Instanz ohne Rückfrage.

## Ohne Befund

Rechenkern (Brutto → Netto, Rundung, BR-CO-10/17), Finalisieren mit Ablage und Sperre, Konfliktprüfung per
Fingerabdruck, Prüfablauf (Einreichen, Freigeben, Zurückweisen, Rückfall bei Änderung), Sperr-Trigger beider
Datenbanken, SQLite-Migrationen, Suche (Platzhalter maskiert, alles parametrisiert), Admin-PIN (PBKDF2, nichts im
Protokoll), Sitzungssperre, Excel-Export (Texte als `InlineString`, keine Formel-Injektion), `PdfASanitizer`,
Wasserzeichen, alle XAML-Bindungspfade.

## Nachstellen

Die Versuche liegen nicht im Repo. Das Wesentliche zum Wiederholen:

- **Update-Skript:** Datenbank mit `tests/Ferdinand.Data.Tests/ferdinand-einrichtung-v7.sql` einrichten, ein
  Hindernis anlegen (`CREATE TABLE ferdinand.ck_invoices_document_type (x int);`), dann das Skript Batch für Batch
  ausführen und nach Fehlern weitermachen – so arbeitet `LocalDb.TestDatabase.RunScriptContinuing`.
- **WPF-Closing:** Fenster mit `Closing`-Behandlung, die wirft; `Close()` – `Closed` wird trotzdem ausgelöst.
- **Befunde 3, 5, 7, 8:** kleines Konsolenprojekt (`net10.0-windows10.0.19041.0`, `UseWPF`) mit Verweis auf
  `Ferdinand.Core` und `Ferdinand.Output`; Werte und Layout stehen beim jeweiligen Befund.
