# Review vom 2026-11-29 – offene Befunde

Arbeitsliste für die nächste Session. Geprüft wurde der Stand `3aa6fa7` (F3, Version 0.9.0, nicht ausgeliefert). Die
Befunde 1 und 2 sind mit `1b9526c` behoben, die Befunde 3, 5, 6, 7 und 8 am 2026-11-30 (Paket A), 4, 9, 11 und die
Freigabe mit Stammdaten am 2026-12-01 (B1), die niedrigen am 2026-12-01 (B3); Befund 10 wird nicht umgesetzt.
**Offen sind nur noch die zurückgestellten Punkte** (siehe unten). Erledigte Befunde hier streichen; ist die Liste leer, die Datei löschen und die Verweise in `CLAUDE.md` und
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
- Befund 10 (Release-Pipeline): wird nicht umgesetzt (entschieden 2026-11-30, Nutzer hält ihn für überflüssig).
- Paket B (2026-11-30): B1 = Befunde 11, 9, 4, Freigabe mit Stammdaten (mit Rückfrage vor dem Speichern), Punkte 7/8
  aus F4b (Nummernvorschlag ohne Entwurfsnummern, Protokoll zeigt Angebote), Nachspiel Paket A mit angehaltener
  LocalDB; danach B3 = niedrige Befunde (Umfang siehe Konzept, Kapitel 12). Ein Commit je Schritt.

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

## Erledigt am 2026-12-01 (Paket B, Schritt B1)

Alle Tests grün (1.190, mit Mustang und LocalDB).

- **4. Vorgabedatei unter `%ProgramData%`:** gilt nur, wenn sie Administratoren, SYSTEM oder TrustedInstaller gehört und
  kein anderes Konto sie ändern darf (`ProtectedFile`); sonst übergangen mit Meldung beim Start, es gelten die eigenen
  Einstellungen. Die Vorgabe im Programmordner wird nicht geprüft. Offen für F5: Hinweis in der Einrichtungsanleitung.
- **9. Briefbogen mit unlesbarem Inhalt:** wird abgelehnt. Dabei gefunden: Eine nicht geschlossene Zeichenkette im
  Inhalt ließ PDFsharp endlos lesen (`OutOfMemoryException`, Programmende) – eigene Vorprüfung
  (`TemplateInspector.HasUnterminatedString`, überspringt Kommentare und Inline-Bilddaten).
- **11a. Letzte Eingabe beim Schließen:** `WindowClosing.MayClose` übernimmt vor der Rückfrage die Eingabe im
  fokussierten Feld (Text, bearbeitbare Auswahl, getipptes Datum im DatePicker) – für alle Fenster mit Rückfrage.
- **11b. Beträge umbrechen:** nie mehr; passt ein Betrag nicht in seine Spalte, blockiert das das Finalisieren
  (`RenderResult.TooWideAmounts`), im Layout-Editor nur Hinweis. Grenzen beim Aufbau „Informationsblock rechts“:
  9–10 pt bis 999.999,99 €, 11 pt bis 99.999,99 €, 12 pt bis 9.999,99 €; die Bezugszeile skaliert ihre Spalten.
- **Freigabe mit Stammdaten:** Ändern sich IBAN, BIC, Bank, USt-IdNr. oder Steuernummer (IBAN/BIC ohne Leerzeichen und
  Groß-/Kleinschreibung verglichen), fragt das Fenster Absendefirmen vorher nach; beim Speichern fallen freigegebene
  Rechnungen der Firma in derselben Transaktion auf „zur Prüfung“ (Protokoll `review_withdrawn`, Hinweis im
  Prüfbereich der Maske).
- **Aus Paket A (Befund 6):** im laufenden Programm mit offline genommener LocalDB-Datenbank nachgestellt – die Liste
  blieb, die Filterauswahl zeigte aber den neuen Wert. Jetzt springen die Auswahlfelder nach der Meldung zurück
  (`UiLater`, Leerlauf-Priorität; mit normaler Priorität kam die Benachrichtigung zu früh); die Suche behält den Text.
- **Aus F4b:** Nummernvorschlag für Angebote übergeht auch Nummern von Entwürfen; Protokoll und Historie zeigen bei
  Angeboten „Angebot“, „erstellt“, „Angebotsnummer“.

## Nicht umgesetzt (Entscheidung 2026-11-30)

- **10. Release-Pipeline** (Rechte des Jobs, Inno Setup ungeprüft aus Chocolatey, keine Prüfung der ausgelieferten
  EXE): vom Nutzer als überflüssig bewertet.

## Erledigt am 2026-12-01 (Paket B, Schritt B3: niedrige Befunde)

Alle Tests grün (1.195, mit Mustang und LocalDB).

- **Sicherung vor der SQLite-Migration** über eine Zwischendatei (`SqliteDatabase.CopyBackup`) – ein Abbruch hinterlässt
  keine unvollständige `.bak`.
- **Fingerabdruck über das ganze Modell:** als Fallstrick in `CLAUDE.md` (neue gespeicherte Eigenschaft an `Invoice`).
- **„Als versendet markieren“ gleichzeitig:** Hinweis „inzwischen in einer anderen Sitzung …“ und neu laden statt
  „Unerwarteter Fehler“.
- **„Neuer Empfänger“** leert die Felder auch, wenn nichts markiert war.
- **`DemoTitles`** meldet die Titelbeobachtung beim Schließen ab (kein Fensterleck im Demo-Modus).
- **Vorschau:** scheitert die Anzeige, wird die neue Datei gelöscht und die bisherige bleibt gemerkt; die Momentaufnahme
  (`PreviewInput`) enthält Firma, Briefbogen und Layout.
- **„Schließen“ der Maske:** fragte nach „Abbrechen“ ein zweites Mal (nachgestellt: zwei Rückfragen) – der zusätzliche
  `Close()`-Handler ist entfernt, `IsCancel` schließt das modale Fenster selbst.
- **Leistungsdatum und Leistungszeitraum zugleich** ist ein Fehler (`InvoiceValidator`).
- **Kategorie O:** das PDF druckt die USt-IdNr. des Empfängers nicht mehr (wie das XML, BR-O-02).
- **Zusatzzeile der Lieferanschrift** im Vergleich, im PDF und im XML (`ShipTo`, `LineThree`). Die Maske bietet das
  Feld nicht an.
- **Defekter Briefbogen:** `TemplateInspector.Inspect` wirft nie mehr; unerwarteter Aufbau → „kann nicht geprüft
  werden“ (abgelehnt).
- **Fehlende Schrift:** Hinweis nach dem Finalisieren, welche Schrift statt der eingestellten verwendet wurde.
- **ZUGFeRD-Bibliothek, am erzeugten XML geklärt:** reine Fälligkeit ergibt keine leere Beschreibung; die Zusatzzeile
  der Anschrift steht in `LineThree` (zulässig, von Mustang als gültig geprüft) – bleibt so.
- **Installer:** `[InstallDelete]` nur, wenn `{app}\Ferdinand.exe` schon existiert (Skript übersetzt, nicht installiert).
- **`DemoData --sqlserver…`:** nur `(localdb)\…` und Namen aus Buchstaben, Ziffern und `_`.

## Zurückgestellt (Entscheidung 2026-11-30)

- Datenbankzugriffe auf dem UI-Thread (`MainViewModel`, Entprellung der Maske): großer Umbau.
- „Menge in Stück“ bei gemischten Einheiten (Preisbasis je Zeile im PDF nicht erkennbar; XML richtig).
- Rechnungsliste: Netto + USt ≠ Brutto bei Bruttorechnungen mit Rundung (±0,01 €).
- `PdfDocument` ohne `using` (nur Idiomatik).
- `tools/DocBuild/screenshots.ps1` beendet laufende Instanzen ohne Rückfrage.
- `tools/TutorialBuild` (Strg+C, Vordergrundfenster, Fehlertexte des Dienstes, ungeprüfte Pfade, ffmpeg ohne
  Zeitlimit): bis V3.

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
