# Prüfliste: FERDInAND 0.7.0 auf dem Terminal Server (Bearbeitungsprotokoll)

Vorübergehende Prüfliste für den Test vor 1.0.0 – wird nach dem Test wieder entfernt (Ergebnisse ins Konzept,
Kapitel 13). Abhaken mit `[x]`; Auffälligkeiten mit Bildschirmfoto notieren.

Benötigt: Installer `Ferdinand-Setup-0.7.0.exe` und `ferdinand-update-v2.sql` aus dem GitHub-Release v0.7.0, die
installierte Version 0.6.0 mit vorhandenen Daten (SQLite **und** SQL Server), zwei Benutzerkonten auf dem Terminal
Server, Adminrechte.

## 1. Vorher sichern

- [ ] SQLite: Datenordner (mit `ferdinand.db`) kopieren.
- [ ] SQL Server: Sicherung der Datenbank (z. B. `BACKUP DATABASE`).

## 2. Update SQL Server (IT, vor dem Update der Arbeitsplätze)

- [ ] `ferdinand-update-v2.sql` mit `db_owner` ausführen, z. B.
      `sqlcmd -S <Server> -d Ferdinand -E -i ferdinand-update-v2.sql` – ohne Fehler.
- [ ] Skript ein zweites Mal ausführen – bricht mit einer Meldung zur Schemaversion ab, ändert nichts.
- [ ] Gegenprobe: FERDInAND **0.6.0** gegen die aktualisierte Datenbank starten – wird mit verständlicher Meldung
      (neuere Programmversion) abgelehnt, nichts wird geändert.

## 3. Update der Arbeitsplätze

- [ ] Installer 0.7.0 „Für alle Benutzer“ ausführen; Programmordner enthält `SQL\ferdinand-update-v2.sql`.
- [ ] Start mit SQL Server: Titel „FERDInAND 0.7.0“, alle bisherigen Rechnungen und Stammdaten sind da.
- [ ] Start mit SQLite (anderer Benutzer oder Einstellung umstellen): Umstellung läuft ohne Rückfrage, im Datenordner
      liegt danach `ferdinand.db.v5.bak`; alle bisherigen Rechnungen sind da.
- [ ] Gegenprobe (optional): 0.7.0 gegen eine SQL-Server-Datenbank **ohne** Update – Meldung „Bitte die IT bitten,
      das Update-Skript auszuführen“.
- [ ] **Hilfe → Bedienungsanleitung / Einrichtung**: neue Kapitel „Bearbeitungshistorie und Protokoll“ bzw.
      „Bearbeitungsprotokoll“.

## 4. Protokoll mit zwei Benutzern (SQL Server)

Benutzer A und B jeweils in eigener Sitzung am Terminal Server angemeldet.

- [ ] A legt eine Rechnung an und speichert; B ändert sie (z. B. Bestellnummer) und speichert.
- [ ] A drückt **Aktualisieren** und öffnet die Rechnung: „Zuletzt bearbeitet von“ zeigt B (Windows-Anmeldename),
      Datum und Uhrzeit stimmen (Ortszeit); die aufgeklappte **Bearbeitungshistorie** zeigt beide Einträge, bei B
      die Bestellnummer mit altem und neuem Wert.
- [ ] Spalte **Zuletzt bearbeitet** in der Liste zeigt B; Spalte per Rechtsklick auf den Spaltenkopf aus- und wieder
      einblenden, Einstellung bleibt nach Neustart erhalten (nur für diesen Benutzer).
- [ ] Rechnung finalisieren und als versendet markieren – beide Aktionen stehen in der Historie.
- [ ] Storno oder Korrektur anlegen – Eintrag „Storno angelegt“ bzw. „Rechnungskorrektur angelegt“ mit Bezug auf
      die Ursprungsrechnung.
- [ ] Absendefirma (inkl. Layout/Briefbogen) und Empfänger ändern – Historie im jeweiligen Stammdatenfenster.
- [ ] Einen Entwurf löschen – er steht danach nur noch im Gesamtprotokoll.
- [ ] **Datei → Protokoll…**: Filter nach Zeitraum, Benutzer, Art und Suchbegriff; unten die Änderungen des
      markierten Eintrags; **Als Excel exportieren…** – Datei öffnet sich in Excel mit den angezeigten Zeilen.
- [ ] Rechnerspalte zeigt den Namen des RDP-Clients (nicht den Terminal Server).
- [ ] Gegenprobe (IT, optional): `UPDATE ferdinand.audit_log SET user_name = 'x'` als Benutzer der Rolle
      `ferdinand_benutzer` wird abgewiesen.

## 5. Protokoll im Einzelplatz (SQLite)

- [ ] Rechnung anlegen und ändern – Historie zeigt den Windows-Anmeldenamen und den Rechner.
- [ ] **Datei → Protokoll…** funktioniert wie oben.
