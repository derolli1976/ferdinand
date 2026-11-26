# Prüfliste: FERDInAND 0.8.0 auf dem Terminal Server (Suche, Spalten, Auswertungen)

Vorübergehende Prüfliste für den Test vor 1.0.0 – wird nach dem Test wieder entfernt (Ergebnisse ins Konzept,
Kapitel 13). Abhaken mit `[x]`; Auffälligkeiten mit Bildschirmfoto notieren.

Benötigt: Installer `Ferdinand-Setup-0.8.0.exe` und `ferdinand-update-v7.sql` aus dem GitHub-Release v0.8.0, die
installierte Version 0.7.0 mit vorhandenen Daten (SQLite **und** SQL Server), zwei Benutzerkonten auf dem Terminal
Server, ein Konto für Auswertungen (oder SQL Server Management Studio), Adminrechte.

## 1. Vorher sichern

- [ ] SQLite: Datenordner (mit `ferdinand.db`) kopieren.
- [ ] SQL Server: Sicherung der Datenbank (z. B. `BACKUP DATABASE`).

## 2. Update SQL Server (IT, vor dem Update der Arbeitsplätze)

- [ ] `ferdinand-update-v7.sql` mit `db_owner` ausführen, z. B.
      `sqlcmd -S <Server> -d Ferdinand -E -i ferdinand-update-v7.sql` – meldet „Update auf Schemaversion 7
      abgeschlossen“.
- [ ] Skript ein zweites Mal ausführen – bricht mit „nicht auf Schemaversion 2“ ab, ändert nichts.
- [ ] Gegenprobe: FERDInAND **0.7.0** gegen die aktualisierte Datenbank starten – wird mit verständlicher Meldung
      (neuere Programmversion) abgelehnt.

## 3. Update der Arbeitsplätze

- [ ] Installer 0.8.0 „Für alle Benutzer“ ausführen; Programmordner enthält `SQL\ferdinand-update-v7.sql`.
- [ ] Start mit SQL Server: Titel „FERDInAND 0.8.0“, alle bisherigen Rechnungen und Stammdaten sind da.
- [ ] Start mit SQLite: Umstellung ohne Rückfrage, im Datenordner liegt `ferdinand.db.v6.bak`; Daten vollständig.
- [ ] Wer in 0.7 die Spalte „Zuletzt bearbeitet“ ausgeblendet hatte: bleibt ausgeblendet.

## 4. Suche und Empfängerfilter

- [ ] Suche nach Bestellnummer, Ihre Referenz, Positionstext (z. B. „Etiketten“), PLZ oder Ort des Empfängers.
- [ ] Suche nach Datum: `TT.MM.JJJJ`, `TT.MM.`, `MM.JJJJ`, `JJJJ`; nach Betrag: `348,75`.
- [ ] Mehrere Wörter (z. B. Kunde und Monat) – nur Rechnungen, die alle enthalten.
- [ ] Auswahl **Empfänger**: „Kundennummer – Name“, nach Name sortiert; bei geöffneter Liste springt Tippen zum Namen;
      kombiniert mit Status, Firma und Suche.
- [ ] Excel-/PDF-Export der Liste nennt den Empfängerfilter in der Kopfzeile.

## 5. Spalten je Benutzer (SQL Server, zwei Benutzer)

- [ ] Benutzer A: **Rechtsklick auf Spaltenkopf → Spalten auswählen…**: Kundennummer und Fällig am einblenden, Art
      ausblenden, Betrag nach oben schieben, OK – Liste entsprechend.
- [ ] Benutzer A: einen Spaltenkopf mit der Maus verschieben, eine Breite ändern; FERDInAND beenden und neu starten –
      alles wie eingestellt.
- [ ] Benutzer A an einem **anderen** Arbeitsplatz/RDP-Client anmelden – dieselbe Ansicht.
- [ ] Benutzer B sieht weiterhin die Standardansicht; „Standard“ im Dialog stellt sie wieder her.

## 6. Auswertungen (SQL Server)

- [ ] Nach dem ersten Start von 0.8.0: `SELECT COUNT(*) FROM ferdinand.v_rechnungen WHERE status <> N'Entwurf' AND
      betrag_netto IS NULL;` ergibt 0 (Summen der alten Rechnungen ergänzt).
- [ ] Stichprobe: Netto, USt und Brutto einer Rechnung in `v_rechnungen` bzw. `v_rechnungssummen` stimmen mit der PDF
      überein (auch eine Rechnung mit 7 % und eine mit Nettopreisen).
- [ ] `v_positionen`, `v_empfaenger`, `v_absendefirmen` liefern lesbare Werte (Datum, Beträge, Umlaute).
- [ ] Auswertungskonto in `ferdinand_auswertung` aufnehmen (Anleitung „Einrichtung“, Abschnitt „Auswertungen“): liest
      die Sichten, `SELECT * FROM ferdinand.invoices` wird abgelehnt.
- [ ] Optional: Abfrage aus Excel („Daten → Aus SQL Server“) auf `v_rechnungen`.

## 7. Einzelplatz (SQLite)

- [ ] Suche, Empfängerfilter und Spaltenauswahl wie oben; Einstellung bleibt nach Neustart erhalten.
