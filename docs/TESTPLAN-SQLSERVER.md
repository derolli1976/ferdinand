# Prüfliste: FERDInAND 0.6.0 auf dem Terminal Server (SQL Server)

Vorübergehende Prüfliste für den Test vor 1.0.0 – wird nach dem Test wieder entfernt (Ergebnisse ins Konzept,
Kapitel 13). Abhaken mit `[x]`; Auffälligkeiten mit Bildschirmfoto notieren.

Benötigt: Installer `Ferdinand-Setup-0.6.0.exe` und `ferdinand-einrichtung.sql` aus dem GitHub-Release v0.6.0,
SQL Server 2019 (Produktivserver, ohne Zertifikat), zwei Benutzerkonten auf dem Terminal Server, Adminrechte.

## 1. Installation und Update

- [ ] Vorhandene Version (0.5.x) ist installiert; Installer 0.6.0 „Für alle Benutzer“ ausführen – Seite „Update“
      zeigt die vorhandene Installation, Ordner bleibt `C:\Program Files\Ferdinand`.
- [ ] Startmenü-Eintrag heißt jetzt **FERDInAND** (kein zusätzlicher alter Eintrag „Ferdinand“), ebenso ggf. das
      Desktop-Symbol; unter *Einstellungen → Apps* steht „FERDInAND“.
- [ ] Programmordner enthält `SQL\ferdinand-einrichtung.sql` und `Hilfe\Ferdinand-Bedienung.pdf`/`-Einrichtung.pdf`.
- [ ] Start: Titel „FERDInAND 0.6.0“, Startbild „FERDInAND“; **Hilfe → Über FERDInAND…** zeigt „Einzelplatz (SQLite)“
      und den bisherigen Datenordner. Die bestehenden Rechnungen sind da (SQLite unverändert).
- [ ] **Hilfe → Bedienungsanleitung / Einrichtung** öffnen die neuen PDFs (Kapitel „Mehrbenutzerbetrieb mit SQL Server“).

## 2. Datenbank einrichten (IT)

- [ ] Datenbank anlegen (z. B. `Ferdinand`) und `ferdinand-einrichtung.sql` mit `db_owner` ausführen – ohne Fehler.
- [ ] Skript ein zweites Mal ausführen – bricht mit „existiert bereits“ ab, ändert nichts.
- [ ] Windows-Gruppe der Benutzer als Login/User anlegen und der Rolle `ferdinand_benutzer` hinzufügen (Kommentar am
      Ende des Skripts). Benutzer **nicht** in `db_owner`.

## 3. Einstellen (erster Benutzer)

- [ ] **Datei → Datenbank und Speicherorte…** → „Mehrbenutzer (SQL Server)“, Server, Datenbank, Verschlüsselung
      „Verschlüsselt, ohne Zertifikatsprüfung“ eintragen → **Verbindung testen**: „Die Verbindung … funktioniert“.
- [ ] Gegenproben mit **Verbindung testen**: falscher Servername („nicht erreichbar“), falsche Datenbank (Name wird
      genannt), Verschlüsselung „Zertifikat wird geprüft“ (Meldung zum Zertifikat).
- [ ] Ablage auf dem Netzlaufwerk eintragen, **Übernehmen** – Rückfrage zum Wechsel der Datenbankart („Daten werden
      nicht übernommen“) bestätigen; Neustart.
- [ ] Statuszeile „Datenbank: SQL Server … / …“, Liste leer; **Über FERDInAND…** zeigt Verbindung und Verschlüsselung.
- [ ] Alternative für alle Benutzer: `C:\ProgramData\Ferdinand\ferdinand.settings.json` nach Anleitung anlegen;
      zweiter Benutzer startet ohne Dialog direkt mit SQL Server.

## 4. Grundfunktionen mit SQL Server

- [ ] Absendefirma mit Briefbogen und Layout anlegen, Empfänger anlegen (Kundennummer 10001).
- [ ] Rechnung schreiben, Vorschau, **finalisieren** – Meldung mit Pfad in der Ablage; PDF öffnet sich.
- [ ] **PDF öffnen**, **Drucken**, **Im Explorer zeigen** (Datei markiert, in Outlook-Mail ziehen),
      **PDF speichern unter…**, **Als versendet markieren**.
- [ ] Storno und Teilkorrektur einer finalisierten Rechnung; Excel-Export der Liste.
- [ ] Admin-PIN festlegen; nach Neustart sind Absendefirmen gesperrt.

## 5. Zwei Benutzer gleichzeitig

- [ ] Beide Benutzer haben FERDInAND offen; neue Rechnung bei A erscheint bei B nach Rückkehr ins Fenster bzw. F5.
- [ ] Denselben Entwurf bei A und B öffnen, bei A ändern und speichern, bei B ändern und speichern → Rückfrage
      „inzwischen in einer anderen Sitzung geändert“; „Ja“ lädt den Stand von A, „Nein“ lässt die Eingaben stehen.
- [ ] Entwurf bei A öffnen, bei B löschen, bei A speichern → Angebot „als neuen Entwurf speichern“.
- [ ] Entwurf bei A öffnen, bei B finalisieren, bei A speichern → Hinweis, Maske schließt.
- [ ] Bei A und B je einen Entwurf mit **derselben Nummer** finalisieren → beim zweiten Fenster
      „Rechnungsnummer vergeben“ mit Vorschlag der nächsten freien Nummer.
- [ ] Dieselbe Absendefirma bzw. denselben Empfänger bei A und B bearbeiten → Konfliktrückfrage beim zweiten Speichern.
- [ ] Bei A und B gleichzeitig einen neuen Empfänger anlegen → unterschiedliche Kundennummern.

## 6. PDF-Ablage

- [ ] **Datei → PDF-Ablage (alle Benutzer)…** fragt die Admin-PIN ab; „Nur Datenbank“ wählen.
- [ ] Neue Rechnung finalisieren – Meldung „das PDF ist in der Datenbank gespeichert“, keine Datei in der Ablage;
      Öffnen, Drucken, Im Explorer zeigen funktionieren (vorübergehende Kopie).
- [ ] Zurück auf „Datenbank und Datei“. Bei einer älteren Rechnung die Datei in der Ablage als Administrator löschen
      → **Unverändert prüfen** meldet „Datei fehlt“, **Ja** stellt sie wieder her.
- [ ] Datei als Administrator verändern (z. B. ein Zeichen anhängen) → Prüfung meldet „verändert“; Wiederherstellen
      als normaler Benutzer (mit „nur Anlegen/Lesen“) meldet fehlende Berechtigung; als Administrator gelingt es, die
      alte Datei liegt als `….abweichend-<Zeitpunkt>.pdf` daneben.

## 7. Ausfall und Rückweg

- [ ] Netzwerk zum SQL Server kurz trennen (oder SQL-Dienst stoppen) und eine Aktion auslösen → „Die Datenbank … ist
      gerade nicht erreichbar. Die Aktion wurde nicht ausgeführt.“; nach Wiederherstellung funktioniert die Aktion.
- [ ] Programm bei gestopptem Dienst starten → Meldung mit **Erneut versuchen / Einstellungen ändern / Beenden**.
- [ ] Zurück auf „Einzelplatz (Datenordner)“ wechseln (Rückfrage), Neustart → der alte SQLite-Bestand ist unverändert
      da. Danach wieder auf SQL Server, falls weiter getestet wird.
- [ ] Demo-Modus (`Ferdinand.exe --demo`) startet unabhängig von SQL Server.

## Ergebnis

| Datum | Wer | Ergebnis / Auffälligkeiten |
|---|---|---|
| | | |
