# Review vom 2026-11-29 – offene Befunde

Arbeitsliste für die nächste Session. Geprüft wurde der Stand `3aa6fa7` (F3, Version 0.9.0, nicht ausgeliefert). Die
Befunde 1 und 2 sind mit `1b9526c` behoben, die Befunde 3, 5, 6, 7 und 8 am 2026-11-30 (Paket A); alles Weitere ist
**offen**. Erledigte Befunde hier streichen; ist die Liste leer, die Datei löschen und die Verweise in `CLAUDE.md` und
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
- Befund 4: Prüfung im Programm (entschieden 2026-11-30, siehe dort).

## Reihenfolge (2026-11-30, vom Nutzer bestätigt)

- Erledigt: **Paket A** vor F4 (Befunde 3, 5, 6, 7, 8 – Stellen, auf denen F4 aufbaut), Commit `7e0217a`.
- Danach F4 in zwei Schritten (F4a Abläufe und PDF, F4b Oberfläche), dann **Paket B** vor F5: Befunde 11 (erst
  nachstellen), 9, 10, 4, die Freigabe mit Stammdaten (siehe „Niedrig“) und die übrigen niedrigen. Die Punkte zu
  `TutorialBuild` bis V3 zurückstellen.
- Probelauf der Release-Action auf `7e0217a` war grün (Lauf 46415693425, 7:41 min) – damit liefen F1–F3, die
  Korrekturen und `WindowClosingTests` erstmals auf dem GitHub-Runner.

## Erledigt (`1b9526c`)

1. **Update-Skript v8** führte nach einem Fehler die folgenden Batches einzeln aus (`sqlcmd` ohne `-b`, Management
   Studio) und entfernte so den Sperr-Trigger. Jetzt Wächter nach jedem Änderungs-Batch (`UpdateScript(guarded: true)`),
   Tests mit `RunScriptContinuing`.
2. **„Jetzt speichern?“ beim Schließen**: Eine Ausnahme schloss das Fenster trotzdem. Jetzt `WindowClosing.MayClose`
   in Rechnungsmaske, Layout-Editor, Absendefirmen und Empfänger. Noch nicht im laufenden Programm mit getrennter
   Datenbank durchgespielt; `WindowClosingTests` ist der erste Test, der ein Fenster öffnet, und lief noch nicht auf
   dem GitHub-Runner.

## Erledigt am 2026-11-30 (Paket A)

Alle Tests grün (1.137, mit Mustang und LocalDB). Nicht im laufenden Programm durchgespielt – siehe jeweils „Offen“.

3. **„Unsere Auftragsnummer“ im Informationsblock überdruckt.** Die Zeilenhöhe ist jetzt die höhere von Beschriftung
   und Wert (`InvoicePdfRenderer.DrawHeader`). `LayoutSample.WorstCase` hat eine eigene Auftragsnummer – der
   Layout-Editor prüft Überlappung also mit der Zeile; bestehende Layouts können dort neue Hinweise zeigen. Im PDF
   angesehen (Standardlayout, Beispielrechnung).
5. **Druckkopien blieben in `%TEMP%\Ferdinand`.** `PreviewFiles.Copy` nimmt der Kopie den Schreibschutz; `TryDelete`
   und `DeleteOld` löschen auch schreibgeschützte Reste früherer Versionen (beim nächsten Start, älter als 12 h).
   Wird das Druckfenster während des Kopierens geschlossen, wird die Kopie gelöscht. Offen: dieser Zweig im Fenster
   ist nicht getestet (nur das Dateiverhalten).
6. **Datenbankfehler in Bindungen verschwanden still.** Filter und Suche der Rechnungsliste, Suche und Auswahl in den
   Stammdaten und der Wechsel der Absendefirma in der Maske fangen gescheiterte Zugriffe
   (`DatabaseMessages.IsAccessFailure`) und melden sie. Die Rechnungsliste liest erst und tauscht dann (auch die
   Filterauswahlen in `Refresh`); die Maske bleibt bei der bisherigen Firma; in den Stammdaten bleibt beim Speichern
   der bisherige Datensatz mit seinen Eingaben, nach einem gescheiterten Laden ist nichts ausgewählt (Felder leer).
   Die drei gemeldeten Stellen sind mit Tests nachgestellt (unlesbare SQLite-Datei). Offen: im laufenden Programm mit
   getrennter Datenbank ansehen, ob Liste bzw. Auswahlfeld sichtbar zurückspringen (verzögerte Benachrichtigung wie
   bei `UnsavedChanges.Revert`).
7. **Nettopreise: Einzelpreis im XML wich vom PDF ab.** Bei Nettopreisen steht der erfasste Preis im XML (Basis 1
   bzw. 1000); zurückgerechnet wird nur noch bei Bruttopreisen (Konzept 4.4). Mustang prüft das mit den vorhandenen
   Netto-Beispielen (`netto_kg_bruch`: 8,39 statt bisher 8,3881).
8. **Hänger im Umbruch, `FromJson` ohne Fehlerbehandlung.** `Wrap` lässt ein einzelnes Zeichen stehen, auch wenn es
   breiter ist als die Spalte; das Layout aus dem Befund rendert jetzt (einmalig nachgestellt). `FromJson` wirft nie:
   defektes JSON, unbekannter Aufbau, fehlende Angaben oder Werte außerhalb der Prüfregeln ergeben das Standardlayout
   mit Begründung – die Maske zeigt sie als Fehler, Finalisieren wird abgelehnt, der Layout-Editor öffnet mit Hinweis
   (Konzept 8.3). **Neue Prüfregel:** die kleine Schrift höchstens so groß wie die Grundschrift (in 0.9 neu, also in
   keinem ausgelieferten Layout). Titel und Endbetrag sind nicht gekoppelt – große Beträge können weiter in der Zahl
   umbrechen (Befund 11).

Mit F4a (2026-11-30) erledigt, aus „Niedrig“: `InvoiceValidator.ValidateTexts` prüft jetzt auch die eigene
Auftragsnummer (BT-14), die Kundennummer (BT-46) und die Einleitung auf XML-Steuerzeichen.

## Mittel

### 4. Vorgabedatei unter `%ProgramData%` kann jeder Benutzer anlegen – am Code geprüft, Windows-Rechte nicht getestet

- Stelle: `src/Ferdinand.Application/AppSettings.cs` (`SettingsStore.Load`): Reihenfolge Programmordner →
  `%ProgramData%\Ferdinand\ferdinand.settings.json` → Benutzereinstellungen; die erste vollständige Datei gilt.
  `installer/Ferdinand.iss` legt den Ordner nicht an.
- Szenario: Unter `C:\ProgramData` dürfen Benutzer nach Windows-Standard Unterordner anlegen. Wer auf dem Terminal
  Server `Ferdinand\ferdinand.settings.json` anlegt, lenkt alle Benutzer ohne Vorgabedatei im Programmordner auf eine
  fremde Datenbank und Ablage um.
- **Entschieden (2026-11-30): Prüfung im Programm.** Die Datei gilt nur, wenn Ordner und Datei einem Administrator
  bzw. SYSTEM gehören und für normale Benutzer nicht beschreibbar sind; sonst überspringen mit Meldung. Wirkt in
  beiden Installationsarten (der Installer hat bei der Installation pro Benutzer keine Adminrechte).
- Rechte auf dem Terminal Server (`icacls C:\ProgramData`, 2026-11-30): SYSTEM und Administratoren Vollzugriff,
  ERSTELLER-BESITZER Vollzugriff (nur vererbt), Benutzer `(OI)(CI)(RX)` und `(CI)(WD,AD,WEA,WA)`. Benutzer dürfen also
  Unterordner anlegen und – weil der zweite Eintrag auf Ordner vererbt wird – auch in einem vom Administrator
  angelegten `Ferdinand`-Ordner Dateien anlegen, solange die Datei dort fehlt. Eine vom Administrator abgelegte Datei
  können sie nicht ändern. Der Besitzer der Datei ist deshalb das entscheidende Merkmal; die Einrichtungsanleitung
  sollte zusätzlich empfehlen, die Datei immer anzulegen oder dem Ordner das Schreibrecht für Benutzer zu nehmen.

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
  (ohne Admin-PIN durch jeden Benutzer möglich). **Entschieden (2026-11-30):** Bankverbindung und Steuerdaten gehören
  zur Freigabe. Umsetzung mit Paket B: Ändern sich IBAN, BIC, Bank, USt-IdNr. oder Steuernummer beim Speichern der
  Absendefirma, fallen ihre freigegebenen Rechnungen in derselben Transaktion auf „zur Prüfung“ zurück (mit
  Protokolleintrag) – so stimmen auch Liste und Auswertungssicht. Layout und Briefbogen gehören nicht dazu.
- **Fingerabdruck über das ganze Modell.** `Fingerprint` ist der Hash der JSON-Form von `Invoice`. Kommt in einer
  späteren Version eine Eigenschaft hinzu, gelten alle zuvor erteilten Freigaben als verfallen; die
  Liste zeigt weiter „Freigegeben“, Finalisieren meldet „nach der Freigabe geändert“. Fehlrichtung ist sicher, aber
  verwirrend – beim Erweitern des Modells bedenken (Hinweis in der Update-Prüfliste oder versionierter
  Fingerabdruck). F4a hat keine gespeicherte Eigenschaft ergänzt (`Invoice.Offer` ist `JsonIgnore`).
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
- **Befunde 3, 5, 7, 8:** jetzt durch Tests abgedeckt (`RendererTests`, `PreviewFilesTests`, `NetPriceCalculatorTests`,
  `LayoutOptionsTests`). Für weitere Versuche: kleines Konsolenprojekt (`net10.0-windows10.0.19041.0`, `UseWPF`) mit
  Verweis auf `Ferdinand.Core` und `Ferdinand.Output`.
- **Datenbankausfall in App-Tests:** `AppTestContext.BreakDatabase()` überschreibt die SQLite-Datei (sie wird nicht
  offen gehalten) – jede weitere Abfrage scheitert.
