# FERDInAND – Einrichtung

Diese Anleitung beschreibt, wie **FERDInAND** eingerichtet wird: Installation, Datenbank und Speicherorte,
Mehrbenutzerbetrieb mit SQL Server, Absendefirmen mit Prüfung vor dem Finalisieren, Briefbogen, Layout und die
Sperre per Admin-PIN. Sie richtet sich
an die Person, die das Programm für die Firmen betreut; das Kapitel zu SQL Server zusätzlich an die IT.
Die tägliche Arbeit mit Rechnungen beschreibt die **„FERDInAND – Bedienungsanleitung“** (im Programm: **Hilfe → Bedienungsanleitung**).

Alle Firmen, Kunden und Beträge in den Bildern sind erfunden.

[[INHALT]]

## Voraussetzungen und Installation

| Thema | Anforderung |
|---|---|
| Betriebssystem | Windows 10 ab Version 1809 oder Windows Server ab 2019 (mit Desktopdarstellung), auch als Terminal Server |
| .NET | nicht nötig – das Programm bringt seine Laufzeit mit |
| Vorschau in der Rechnungsmaske | Microsoft Edge WebView2 Runtime – unter Windows 10/11 meist vorhanden, auf Windows Server ggf. nachinstallieren (kostenlos von Microsoft). Fehlt sie, bleibt „Vorschau extern öffnen“. |
| Speicherplatz | Programmordner ca. 170 MB; Daten wenige MB pro Jahr |
| Rechte | zum Installieren **nur für den eigenen Benutzer** keine Administratorrechte; für die Installation **für alle Benutzer** Administratorrechte. Zum Arbeiten: Schreibrechte auf Datenordner und Ablage |
| Mehrbenutzerbetrieb (optional) | Microsoft SQL Server ab 2019 (auch Express), Anmeldung mit dem Windows-Konto; siehe Kapitel „Mehrbenutzerbetrieb mit SQL Server“ |

**Installation:** `Ferdinand-Setup-<Version>.exe` starten (aus dem GitHub-Release; die Datei `.sha256` daneben
enthält die Prüfsumme). Der Installer fragt zuerst, für wen installiert wird:

| Auswahl | Programmordner (änderbar) | Startmenü | Rechte |
|---|---|---|---|
| **Nur für mich** (Vorgabe) | `%LOCALAPPDATA%\Programs\Ferdinand` | nur dieser Benutzer | keine Administratorrechte |
| **Für alle Benutzer** | `C:\Program Files\Ferdinand` | alle Benutzer | Administratorrechte (Windows fragt nach) |

Auf der nächsten Seite lässt sich der Programmordner ändern. Danach legt der Installer den Eintrag „FERDInAND“ im
Startmenü an, auf Wunsch ein Desktop-Symbol, und installiert die beiden Anleitungen als PDF (Menü **Hilfe**).
Deinstalliert wird unter *Einstellungen → Apps*.

**Auf dem Terminal Server** empfiehlt sich **„Für alle Benutzer“**: Ein Admin installiert einmal (im
Installationsmodus des Servers, z. B. `change user /install`), alle Benutzer finden FERDInAND im Startmenü.
Unbeaufsichtigt geht das mit `Ferdinand-Setup-<Version>.exe /ALLUSERS /VERYSILENT` (bzw. `/CURRENTUSER` für die
Installation pro Benutzer; `/DIR="…"` für einen eigenen Ordner). Der Installer ist nicht signiert; Windows
SmartScreen kann beim ersten Start warnen („Weitere Informationen → Trotzdem ausführen“). Ist AppLocker oder eine
Softwareeinschränkung aktiv, muss das Ausführen aus dem gewählten Programmordner erlaubt sein.

Beim Start zeigt das Programm kurz ein Startbild mit der **Versionsnummer**; sie steht auch in der Titelleiste und
unter **Hilfe → Über FERDInAND…**. Benutzerbezogene Hilfsdaten (Vorschau-Zwischenspeicher) legt das Programm unter
`%LOCALAPPDATA%\Ferdinand` an.

![Über FERDInAND](bilder/e04-ueber.png)
*Abb. 1: Hilfe → Über FERDInAND – Version, Datenbank und Speicherorte auf einen Blick*{.bild}

**Update:** Programm beenden und den Installer der neuen Version ausführen – er installiert über die alte Version,
im selben Modus und Ordner. Findet er eine vorhandene Installation, zeigt er zuerst die Seite **„Update“** mit
Modus („Nur für mich“ / „Für alle Benutzer“), Ordner und Version jeder gefundenen Installation und welche davon
aktualisiert wird; Moduswahl und Zielordner werden dann nicht abgefragt.
Datenbank, Ablage und Einstellungen bleiben erhalten. Eine Datenbank einer älteren Version stellt FERDInAND beim
ersten Start automatisch um und legt vorher eine Kopie im Datenordner an: von 0.3.0 `ferdinand.db.v4.bak`, von
0.5.1–0.6.x `ferdinand.db.v5.bak` (Umstellung auf 0.7.0: Bearbeitungsprotokoll), von 0.7.x `ferdinand.db.v6.bak`
(Umstellung auf 0.8.0: Einstellungen je Benutzer, z. B. Spalten der Rechnungsliste), von 0.8.x `ferdinand.db.v7.bak`
(Umstellung auf 0.9.0: Angebote, Prüfung vor dem Finalisieren, eigene Auftragsnummer). Im Mehrbenutzerbetrieb stellt nicht
das Programm um, sondern die IT mit einem Update-Skript – **vor** dem Update der Arbeitsplätze (Kapitel
„Mehrbenutzerbetrieb mit SQL Server“, Datensicherung und Notfälle). Ein Programm öffnet nur eine Datenbank mit dem Aufbau, den
es kennt; passt er nicht (z. B. weil eine neuere Version sie bereits umgestellt hat), meldet es „Die Datenbank … kann
mit dieser Programmversion nicht geöffnet werden“ und beendet sich. Bei einem Update deshalb **alle Benutzer**
gleichzeitig aktualisieren. Im Mehrbenutzerbetrieb gilt zusätzlich: Hat eine neuere Version Daten geschrieben, die
eine ältere nicht versteht, lehnt die ältere den Start mit „Bitte FERDInAND aktualisieren“ ab.

**Deinstallation:** entfernt nur das Programm. Datenordner, Ablage und Einstellungen bleiben erhalten.

## Datenbank und Speicherorte festlegen

FERDInAND kennt zwei Betriebsarten:

- **Einzelplatz (Datenordner)** – Standard: Die Datenbank ist eine Datei im Datenordner, es arbeitet immer nur eine
  Person gleichzeitig. Dieses Kapitel.
- **Mehrbenutzer (SQL Server)**: Bis zu fünf Personen arbeiten gleichzeitig mit einer Datenbank auf einem SQL Server.
  Siehe Kapitel „Mehrbenutzerbetrieb mit SQL Server“.

Im Einzelplatzbetrieb arbeitet FERDInAND mit zwei Speicherorten:

- **Datenordner**: enthält die Datenbank `ferdinand.db` (Firmen, Empfänger, Rechnungen) und die Sperrdatei.
- **Ablage**: hier liegen alle finalisierten Rechnungen als PDF, geordnet nach `Ablage\<Firma>\<Jahr>\<Nummer>.pdf`,
  erstellte Angebote unter `Ablage\<Firma>\Angebote\<Jahr>\<Nummer>.pdf`. Bleibt das Feld leer, ist es der Unterordner
  „Ablage“ im Datenordner.

Empfohlen ist ein **Netzlaufwerk mit Datensicherung**, z. B. `\\server\buchhaltung\ferdinand`.

### Beim ersten Start

Findet das Programm keine Einstellungen, öffnet es beim Start das Fenster **„Datenbank und Speicherorte“**. Die
Auswahl wird **für den angemeldeten Benutzer** gespeichert (`%APPDATA%\Ferdinand\settings.json`).

Später ändern Sie die Einstellungen unter **Datei → Datenbank und Speicherorte…**. Die Änderung gilt für den
angemeldeten Benutzer und wird nach einem **Neustart** des Programms wirksam. Gibt es eine Vorgabe für alle Benutzer
(siehe unten), hat diese Vorrang; das Programm weist dann darauf hin. Wer die Betriebsart wechselt, muss das
bestätigen: **Daten werden dabei nicht übernommen** – nach dem Neustart arbeitet FERDInAND mit dem Bestand der
gewählten Datenbank, der bisherige bleibt unverändert erhalten.

![Datenbank und Speicherorte](bilder/e01-datenbank-speicherorte.png)
*Abb. 2: Datenbank und Speicherorte beim ersten Start (Einzelplatz)*{.bild}

### Für alle Benutzer vorgeben (empfohlen auf dem Terminal Server)

Legen Sie als Administrator die Datei `C:\ProgramData\Ferdinand\ferdinand.settings.json` an. Sie gilt für **alle
Benutzer des Rechners**, hat Vorrang vor den Benutzereinstellungen, und niemand muss beim ersten Start etwas
auswählen:

```
{
  "DataDirectory": "\\\\server\\buchhaltung\\ferdinand",
  "ArchiveDirectory": "\\\\server\\buchhaltung\\ferdinand\\Ablage"
}
```

In JSON wird jeder Backslash verdoppelt. `ArchiveDirectory` kann entfallen (dann Unterordner „Ablage“). Die Vorgabe
für SQL Server steht im Kapitel „Mehrbenutzerbetrieb mit SQL Server“.

> **Die Datei muss geschützt sein.** Unter `C:\ProgramData` dürfen normale Benutzer nach Windows-Standard Ordner und
> Dateien anlegen – eine von ihnen angelegte Vorgabe könnte alle Benutzer auf eine fremde Datenbank umlenken. Ab 0.9.0
> verwendet FERDInAND die Datei deshalb nur, wenn sie **den Administratoren** (oder SYSTEM) gehört und **niemand
> sonst sie ändern darf**. Andernfalls übergeht das Programm sie, meldet beim Start „Die Vorgabedatei … wird nicht
> verwendet: …“ mit dem Grund und arbeitet mit den eigenen Einstellungen des Benutzers. Legen Sie Ordner und Datei
> deshalb als Administrator an und nehmen Sie den Benutzern am Ordner `C:\ProgramData\Ferdinand` das Schreibrecht –
> sonst kann dort jemand die Datei anlegen, solange sie noch fehlt. Prüfen lässt sich das mit
> `icacls C:\ProgramData\Ferdinand\ferdinand.settings.json`: Besitzer und Schreibrechte nur bei Administratoren bzw.
> SYSTEM, Benutzer höchstens „(RX)“.

Reihenfolge, in der das Programm sucht – die erste vollständige Datei gilt:

1. `ferdinand.settings.json` im Programmordner (bei „Für alle Benutzer“ installiert: gilt für alle; bei „Nur für
   mich“ nur für diesen Benutzer),
2. `C:\ProgramData\Ferdinand\ferdinand.settings.json` (alle Benutzer des Rechners),
3. `%APPDATA%\Ferdinand\settings.json` (Auswahl beim ersten Start).

Ist eine Datei fehlerhaft (z. B. ein fehlendes Komma), meldet das Programm das beim Start mit dem Dateipfad und
verwendet die nächste.

### Nur eine Person gleichzeitig

Damit die Datenbank auf dem Netzlaufwerk nicht beschädigt wird, kann im Einzelplatzbetrieb immer nur eine Person mit
einem Datenordner arbeiten. Dafür sorgt die Datei `ferdinand.lock` im Datenordner; sie zeigt auch an, wer gerade arbeitet.

- Stürzt das Programm ab oder wird der Rechner ausgeschaltet, gibt Windows die Sperre automatisch frei.
- Auf dem Terminal Server hält eine nur **getrennte** (nicht abgemeldete) Sitzung die Sperre weiter. Kolleginnen
  sehen dann „wird verwendet von …“, bis die Sitzung abgemeldet oder das Programm dort beendet wird.

### Datensicherung

Sichern Sie **Datenordner und Ablage** gemeinsam, am besten täglich und mit mehreren Versionen (z. B.
Schattenkopien auf dem Server). Die Ablage enthält die rechtlich maßgeblichen Rechnungen (Aufbewahrungsfrist
beachten). Ablage und Datenordner dürfen später auf einen anderen Server umziehen – danach nur die Speicherorte
anpassen (**Datei → Datenbank und Speicherorte…**); die Prüfung **Rechnung → Unverändert prüfen** funktioniert
weiter.

> **Datenbank und Ablage immer zusammen zurücksichern.** Wird nur eine ältere Datenbank zurückgespielt, kennt sie
> neuere Rechnungen in der Ablage nicht. Das Programm überschreibt solche Dateien nie, sondern meldet beim
> Finalisieren „In der Ablage liegt bereits eine Datei mit diesem Namen, die in der Datenbank nicht bekannt ist“.
> Dieselbe Meldung kann nach einem Absturz genau während des Finalisierens erscheinen: Dann liegt eine nicht
> gesperrte Restdatei in der Ablage. Prüfen Sie die Datei und entfernen Sie sie, bevor Sie erneut finalisieren.

Die Datenbank arbeitet bewusst im Journal-Modus „DELETE“, der auf Netzlaufwerken sicher ist. Hat ein anderes
Programm sie auf „WAL“ umgestellt, öffnet FERDInAND sie nicht und meldet das – dann bitte den Support verständigen.

**Empfohlene Rechte auf dem Netzlaufwerk:** Benutzer dürfen im Datenordner lesen und schreiben, in der Ablage nur
Dateien anlegen und lesen (nicht ändern oder löschen). Das Programm selbst schützt fertige Rechnungen nur gegen
versehentliche Änderungen – gegen Absicht schützen nur die Dateirechte und eine versionierte Datensicherung.

## Mehrbenutzerbetrieb mit SQL Server

Mit einer Datenbank auf einem **Microsoft SQL Server (ab 2019, auch Express)** arbeiten bis zu fünf Personen
gleichzeitig mit FERDInAND. Rechnungen, Firmen und Empfänger liegen in der Datenbank, ebenso die PDFs der finalisierten
Rechnungen; auf Wunsch zusätzlich als Datei in einer Ablage. Ändern zwei Personen gleichzeitig denselben Datensatz,
fragt das Programm nach, statt etwas zu überschreiben (Bedienungsanleitung, „Mit mehreren Personen arbeiten“).

Daten aus dem Einzelplatzbetrieb werden **nicht übernommen**: Wer umstellt, beginnt mit einer leeren Datenbank.

### Was die IT einrichtet

1. **Datenbank wählen**: eine eigene (z. B. `FERDInAND`) oder eine vorhandene. FERDInAND nutzt ausschließlich das
   Schema `ferdinand`; andere Schemata bleiben unberührt. Kompatibilitätsgrad mindestens 150 (SQL Server 2019).
2. **Einrichtungsskript ausführen**: `ferdinand-einrichtung.sql` liegt im Programmordner unter `SQL\` und im
   GitHub-Release. Mit einem Konto mit `db_owner`-Rechten in der Zieldatenbank:

   ```
   sqlcmd -S sql01 -d FERDInAND -E -i ferdinand-einrichtung.sql
   ```

   Das Skript legt Schema, Tabellen, Sperr-Trigger (Unveränderbarkeit finalisierter Rechnungen) und die Rolle
   `ferdinand_benutzer` an. Läuft es ein zweites Mal, bricht es ohne Änderung ab.
3. **Benutzer berechtigen**, am besten über eine Windows-Gruppe:

   ```
   CREATE LOGIN [DOMAENE\Ferdinand-Benutzer] FROM WINDOWS;      -- falls noch kein Login existiert
   CREATE USER [DOMAENE\Ferdinand-Benutzer] FOR LOGIN [DOMAENE\Ferdinand-Benutzer];
   ALTER ROLE ferdinand_benutzer ADD MEMBER [DOMAENE\Ferdinand-Benutzer];
   ```

   Die Rolle darf Daten lesen und schreiben, aber keine Tabellen oder Trigger ändern. Das Programm selbst ändert nie
   die Struktur der Datenbank. **Programmbenutzer nicht in `db_owner` oder `sysadmin` aufnehmen** – diese Rollen
   könnten die Sperr-Trigger abschalten.

Angemeldet wird immer mit dem Windows-Konto; ein Kennwort wird nirgends gespeichert.

### In FERDInAND einstellen

**Datei → Datenbank und Speicherorte…** → **Mehrbenutzer (SQL Server)**:

![SQL Server einstellen](bilder/e07-sqlserver.png)
*Abb. 3: Verbindung zum SQL Server (im Bild eine lokale Testdatenbank)*{.bild}

| Feld | Hinweis |
|---|---|
| Server | Name des SQL Servers, ggf. mit Instanz, z. B. `sql01` oder `sql01\SQLEXPRESS` |
| Datenbank | Name der Datenbank mit dem Schema `ferdinand` |
| Verschlüsselung | **Verschlüsselt, ohne Zertifikatsprüfung** (Vorgabe) – passt für Server ohne eigenes Zertifikat, die Verbindung ist trotzdem verschlüsselt. **Verschlüsselt, Zertifikat wird geprüft** – wenn der Server ein vertrauenswürdiges Zertifikat hat. **Unverschlüsselt** – nur, wenn die IT das ausdrücklich so will. |
| Ablage der Rechnungsdateien | Ordner für die PDF-Dateien, **für alle Benutzer derselbe** (z. B. auf dem Netzlaufwerk). Leer lassen, wenn die PDF-Ablage „Nur Datenbank“ gewählt ist (siehe unten). |

**Verbindung testen** prüft, ohne etwas zu verändern: Anmeldung, das Schema `ferdinand` und seine Version, die
Rechte der Rolle und ob eine neuere FERDInAND-Version die Datenbank schon nutzt. Jeder Fehler wird mit Ursache
gemeldet, z. B. „Das Datenbankschema „ferdinand“ fehlt … Bitte die IT bitten, das Einrichtungsskript auszuführen“.
Beim **Übernehmen** läuft der Test noch einmal; schlägt er fehl, lässt sich trotzdem speichern (z. B. wenn die IT die
Datenbank erst später einrichtet).

### Für alle Benutzer vorgeben (empfohlen)

Wie im Einzelplatzbetrieb lassen sich die Einstellungen für alle Benutzer des Terminal Servers vorgeben – im
Mehrbenutzerbetrieb ist das besonders wichtig, weil alle **dieselbe Ablage** brauchen.
`C:\ProgramData\Ferdinand\ferdinand.settings.json`:

```
{
  "DatabaseKind": "SqlServer",
  "SqlServerConnectionString": "Server=sql01;Database=FERDInAND;Integrated Security=True;Encrypt=True;TrustServerCertificate=True",
  "ArchiveDirectory": "\\\\server\\buchhaltung\\ferdinand\\Ablage"
}
```

`Encrypt=True;TrustServerCertificate=True` entspricht „Verschlüsselt, ohne Zertifikatsprüfung“; für die Prüfung des
Zertifikats `TrustServerCertificate` weglassen, für „Unverschlüsselt“ `Encrypt=False`. Weitere Angaben der
Verbindungszeichenfolge (z. B. `Connect Timeout=60`) sind nur über diese Datei möglich; das Fenster „Datenbank und
Speicherorte“ zeigt dann einen Hinweis und lässt sie unverändert.

### PDF-Ablage: Datenbank und Datei oder nur Datenbank

Im Mehrbenutzerbetrieb ist das **PDF in der Datenbank maßgeblich**: Öffnen, Drucken und „Unverändert prüfen“ nutzen
es. Unter **Datei → PDF-Ablage (alle Benutzer)…** wählen Sie, ob zusätzlich eine Datei in der Ablage entsteht. Die
Einstellung gilt für alle Benutzer ab dem nächsten Finalisieren und ist durch die Admin-PIN geschützt.

![PDF-Ablage](bilder/e08-pdf-ablage.png)
*Abb. 4: PDF-Ablage für alle Benutzer wählen*{.bild}

| Auswahl | Bedeutung |
|---|---|
| **Datenbank und Datei** (Vorgabe, empfohlen) | zusätzlich als schreibgeschützte Datei `Ablage\<Firma>\<Jahr>\<Nummer>.pdf`, z. B. zum Anhängen an E-Mails. Ohne eingestellte Ablage kann nicht finalisiert werden. |
| **Nur Datenbank** | keine Dateien, keine Ablage nötig. Zum Versenden **Rechnung → Im Explorer zeigen** (legt eine vorübergehende Kopie an) oder **PDF speichern unter…** |

Bereits finalisierte Rechnungen bleiben, wie sie sind. Fehlt eine Datei in der Ablage oder wurde sie verändert, stellt
**Rechnung → Unverändert prüfen** sie auf Wunsch aus dem PDF der Datenbank wieder her. Eine veränderte Datei wird dabei
als `<Nummer>.abweichend-<Zeitpunkt>.pdf` beiseitegelegt – das braucht das Recht, in der Ablage umzubenennen. Mit den
empfohlenen Rechten (nur Anlegen und Lesen) erledigt das ein Administrator; das Programm sagt es dann.

### Wenn der Server nicht erreichbar ist

Ist der SQL Server beim Start nicht erreichbar, fehlt das Schema oder sind die Angaben ungültig, nennt FERDInAND die
Ursache und bietet **Erneut versuchen**, **Einstellungen ändern** und **Beenden** an.

![SQL Server nicht erreichbar](bilder/e09-sqlserver-nicht-erreichbar.png)
*Abb. 5: Startmeldung bei nicht erreichbarem Server*{.bild}

Fällt der Server während der Arbeit aus, meldet das Programm „Die Datenbank … ist gerade nicht erreichbar. Die
Aktion wurde nicht ausgeführt.“ Nach einer Unterbrechung genügt es, die Aktion zu wiederholen.

### Datensicherung und Notfälle

- **Datensicherung**: die Datenbank mit den üblichen SQL-Server-Sicherungen (Vollsicherung, bei Bedarf
  Protokollsicherung), bei „Datenbank und Datei“ zusätzlich die Ablage. Beides immer **zusammen** zurücksichern.
- **Admin-PIN vergessen**: Die Datei `pin-reset` gibt es im Mehrbenutzerbetrieb nicht. Die IT entfernt die PIN mit
  `DELETE FROM ferdinand.settings WHERE "key" = N'admin_pin';`
- **Updates**: alle Benutzer gleichzeitig aktualisieren. Ändert eine neue Version die Struktur der Datenbank, liegt
  ihr ein Update-Skript für die IT bei; bis es ausgeführt ist, meldet FERDInAND beim Start „Bitte die IT bitten, das
  Update-Skript auszuführen“. **Update von 0.6.x auf 0.7.0:** alle Benutzer FERDInAND beenden lassen, die Datenbank
  sichern und mit `db_owner`-Rechten `ferdinand-update-v2.sql` ausführen (Programmordner `SQL\` bzw. GitHub-Release):

  ```
  sqlcmd -S sql01 -d Ferdinand -E -i ferdinand-update-v2.sql
  ```

  Das Skript legt das Bearbeitungsprotokoll an, ändert keine vorhandenen Daten und meldet „Update auf
  Schemaversion 2 abgeschlossen“. Steht die Datenbank nicht auf Version 1, bricht es ohne Änderung ab; geht etwas
  schief, nimmt es alles zurück. Danach FERDInAND auf allen Arbeitsplätzen aktualisieren.

  **Update von 0.7.x auf 0.8.0:** genauso mit `ferdinand-update-v7.sql`:

  ```
  sqlcmd -S sql01 -d Ferdinand -E -i ferdinand-update-v7.sql
  ```

  Das Skript legt die Tabellen `ferdinand.user_settings` (Einstellungen je Benutzer, z. B. die Spalten der
  Rechnungsliste; den Benutzer trägt der Server ein) und `ferdinand.invoice_totals` (Summen je Steuersatz) an, dazu
  die Auswertungssichten und die Rolle `ferdinand_auswertung` (Abschnitt „Auswertungen“), und meldet „Update auf
  Schemaversion 7 abgeschlossen“. Die Summen der bereits finalisierten Rechnungen ergänzt FERDInAND 0.8.0 beim ersten
  Start selbst. Ab 0.8.0
  zählen beide Betriebsarten dieselbe Schemaversion, deshalb springt SQL Server von 2 auf 7. Steht die Datenbank
  nicht auf Version 2, bricht es ohne Änderung ab. Wer von 0.6.x kommt, führt zuerst `ferdinand-update-v2.sql` und
  dann `ferdinand-update-v7.sql` aus.

  **Update von 0.8.x auf 0.9.0:** genauso mit `ferdinand-update-v8.sql`:

  ```
  sqlcmd -S sql01 -d Ferdinand -E -b -i ferdinand-update-v8.sql
  ```

  Das Skript ergänzt die Rechnungstabelle um die Angaben für **Angebote**, die **Prüfung vor dem Finalisieren** und
  die **eigene Auftragsnummer**, erneuert den Sperr-Trigger und den Index der Nummern (eigener Nummernkreis für
  Angebote), passt die Auswertungssichten an (Abschnitt „Auswertungen“) und meldet „Update auf Schemaversion 8
  abgeschlossen“. Vorhandene Belege bleiben unverändert (alle sind Rechnungen). Steht die Datenbank nicht auf
  Version 7, bricht es ohne Änderung ab; scheitert ein Schritt, nimmt es alles zurück – auch ohne `-b` und in
  Management Studio.

### Auswertungen

Für Berichte, Excel-Abfragen oder die Übernahme in andere Anwendungen bietet die Datenbank ab 0.8.0 **Sichten** im
Schema `ferdinand` (ab 0.9.0 sieben) – mit deutschen Spaltennamen und echten Datentypen (Datum, Zeitpunkt, Dezimalzahl).
Sie sind die vorgesehene Schnittstelle: Die Tabellen dahinter können sich mit neuen Versionen ändern, die Sichten
bleiben stabil.

| Sicht | Inhalt |
|---|---|
| `v_rechnungen` | eine Zeile je Rechnung: Status (Entwurf/Finalisiert/Versendet), Art (Rechnung/Korrektur/Storno), Nummer, Firma, Datumsangaben, Empfänger mit Anschrift und Kundennummer, Lieferadresse, Bestellnummer, Referenz, Bezug einer Korrektur, Preisart, `betrag_brutto`, `betrag_netto`, `betrag_ust`, Zeitpunkte, Ablagepfad; ab 0.9.0 am Ende `pruefstatus`, `auftragsnummer` und `angebot_id` |
| `v_rechnungssummen` | je Rechnung und Steuersatz: Netto, USt, Brutto – genau wie auf der Rechnung |
| `v_positionen` | je Position: Bezeichnung, Beschreibung, Menge, Einheit, Einzelpreis (in der Preisart der Rechnung), Steuersatz |
| `v_empfaenger` | Empfängerstamm mit Kundennummer und Anschrift |
| `v_absendefirmen` | Absendefirmen mit Anschrift, Steuer- und Bankdaten (ohne Briefbogen und Layout) |
| `v_angebote` | ab 0.9.0: eine Zeile je Angebot – Status, Nummer, Firma, Angebotsdatum, gültig bis, Empfänger, Referenzen, Einleitung, Texte, `betrag_brutto`, Entscheidung, `abgerechnet` (1, sobald eine Rechnung daraus finalisiert ist), Zeitpunkte, Ablagepfad |
| `v_angebotspositionen` | ab 0.9.0: je Position eines Angebots wie `v_positionen` |

Hinweise:

- **Entwürfe** sind enthalten (`status = 'Entwurf'`), haben aber noch keine Netto-/USt-Summen. Für Auswertungen
  meist `WHERE status <> 'Entwurf'`.
- **Korrekturen und Stornos** sind wie gespeichert **positiv**; ob ein Betrag gutgeschrieben wird, steht in `art`.
- **Angebote** stehen nur in `v_angebote` und `v_angebotspositionen` – Umsatzauswertungen über `v_rechnungen` zählen
  sie nicht mit. Aus welchem Angebot eine Rechnung stammt, steht in `v_rechnungen.angebot_id`.
- Bei finalisierten Rechnungen zeigen Empfänger und Firmenname den **Stand der Rechnung**, nicht den heutigen Stamm.

**Zugriff:** Konten für Auswertungen in die Rolle `ferdinand_auswertung` aufnehmen – sie darf nur die Sichten lesen,
nicht die Tabellen und nichts ändern:

```sql
CREATE LOGIN [FIRMA\Auswertung] FROM WINDOWS;                 -- falls noch kein Login existiert
CREATE USER [FIRMA\Auswertung] FOR LOGIN [FIRMA\Auswertung];
ALTER ROLE ferdinand_auswertung ADD MEMBER [FIRMA\Auswertung];
```

Beispiel: Umsatz je Kunde und Monat

```sql
SELECT kundennummer, empfaenger_name, YEAR(rechnungsdatum) AS jahr, MONTH(rechnungsdatum) AS monat,
       SUM(CASE WHEN art = N'Rechnung' THEN betrag_netto ELSE -betrag_netto END) AS netto
FROM ferdinand.v_rechnungen
WHERE status <> N'Entwurf'
GROUP BY kundennummer, empfaenger_name, YEAR(rechnungsdatum), MONTH(rechnungsdatum);
```

Im Einzelplatzbetrieb (SQLite) gibt es diese Sichten nicht.

## Bearbeitungsprotokoll

Ab Version 0.7.0 hält FERDInAND jede Änderung fest – in beiden Betriebsarten: Rechnungen und Angebote (angelegt,
geändert, gelöscht, zur Prüfung eingereicht, freigegeben, zurückgewiesen, finalisiert bzw. erstellt, als versendet
markiert, Entscheidung des Kunden, Datei wiederhergestellt), Absendefirmen samt Briefbogen und Layout,
Empfänger und Einstellungen. Jeder Eintrag enthält Zeitpunkt, Benutzer, Rechner und die geänderten Felder mit altem
und neuem Wert. Die Benutzer sehen das in der Rechnungsmaske, bei Absendefirmen und Empfängern und unter
**Datei → Protokoll…** (Bedienungsanleitung, „Bearbeitungshistorie und Protokoll“).

- **Wer:** die Windows-Anmeldung (`DOMÄNE\Benutzer`). Als Rechner steht auf dem Terminal Server der Name des
  Arbeitsplatzes, von dem aus die Sitzung läuft. Im Mehrbenutzerbetrieb setzt der SQL Server Benutzer und Zeitpunkt
  selbst – das Programm kann sie nicht vortäuschen.
- **Unveränderbar:** Einträge lassen sich weder ändern noch löschen (Sperr-Trigger in der Datenbank; im
  Mehrbenutzerbetrieb hat die Rolle `ferdinand_benutzer` dafür auch keine Rechte). Das Protokoll wächst mit; bei
  wenigen Benutzern bleibt es klein.
- **Geheimes:** Die Admin-PIN erscheint nur als „•••“, ein Briefbogen nur mit Dateiname, Größe und Prüfsumme.
- **Ältere Daten:** Was vor 0.7.0 angelegt wurde, hat keine Einträge; die Historie zeigt dann „vor Einführung des
  Protokolls angelegt“.
- **Demo-Modus:** Dort steht immer der erfundene Bearbeiter `MUSTER\mmuster`.

## Absendefirmen anlegen

Jede Firma, die Rechnungen stellt, wird unter **Stammdaten → Absendefirmen…** einmal angelegt. Die Firmen werden in einem eigenen Fenster gepflegt; **Speichern** steht unten rechts.

![Absendefirmen](bilder/e02-absendefirmen.png)
*Abb. 6: Absendefirma mit Steuer-, Bank- und Kontaktdaten und der Preisart der Rechnungen*{.bild}

| Feld | Hinweis |
|---|---|
| Kurzname | erscheint in der Rechnungsliste und als Ordnername in der Ablage (z. B. „Etiketten“). Pflicht, höchstens 20 Zeichen, je Firma eindeutig. |
| Firmenname, Anschrift | wie im Handelsregister. Land als Ländercode (DE). |
| USt-IdNr. / Steuernummer | mindestens eins von beiden ist Pflicht. Für innergemeinschaftliche Lieferungen ist die USt-IdNr. nötig. Die USt-IdNr. wird auf ihre Form geprüft (Länderkürzel + 2–12 Zeichen, z. B. DE123456789) und ohne Leerzeichen gespeichert. |
| Handelsregister | z. B. „HRB 12345 AG Musterstadt“. Pflicht, wenn keine USt-IdNr. vorhanden ist, und bei nicht steuerbaren Leistungen. Empfohlen immer. |
| IBAN, BIC, Bank | Bankverbindung für die Zahlung. IBAN ist Pflicht und wird geprüft. |
| Einzelpreise erfassen als | **Bruttopreise (inkl. USt)** – Standard – oder **Nettopreise (zzgl. USt)**. Siehe unten. |
| Rechnungen vor dem Finalisieren prüfen lassen (Vier-Augen-Prinzip) | eingeschaltet: Jede Rechnung, Korrektur und jedes Storno dieser Firma muss von einer anderen Person freigegeben werden, bevor es finalisiert werden kann (Bedienungsanleitung, „Prüfung vor dem Finalisieren“). Angebote werden nicht geprüft. |
| Kontakt, Rechnungs-E-Mail | erscheinen in den XML-Daten der E-Rechnung. |

**Preisart.** Bei **Bruttopreisen** geben die Benutzer Endpreise ein; das Programm rechnet die enthaltene
Umsatzsteuer heraus, der Zahlbetrag ist genau die Summe der Positionen (Cent-Differenzen werden als
Rundungsdifferenz ausgewiesen). Bei **Nettopreisen** wird die Umsatzsteuer je Steuersatz auf die Nettosumme
aufgeschlagen; die Rechnung zeigt „Nettobetrag – zzgl. USt – Gesamtbetrag“ und die Spalte „Einzelpreis netto“. Beide
Varianten ergeben gültige E-Rechnungen (EN 16931). Die Einstellung gilt für **neue** Rechnungen dieser Firma:
finalisierte Rechnungen, gespeicherte Entwürfe, Korrekturen und Stornos behalten ihre Preisart. Die Auswahl ist wie
alle Firmendaten durch die Admin-PIN geschützt. Wie die Benutzer damit arbeiten, beschreibt die Bedienungsanleitung
im Abschnitt „Wie gerechnet wird“.

Wechseln Sie zu einer anderen Firma, ohne gespeichert zu haben, fragt das Programm nach (Speichern, Verwerfen
oder Abbrechen). Ändern sich **Bankverbindung oder Steuerdaten** (IBAN, BIC, Bank, USt-IdNr., Steuernummer) einer
Firma mit Prüfung, fragt das Programm vorher, ob ihre schon freigegebenen Rechnungen erneut geprüft werden sollen –
diese Angaben stehen auf der Rechnung; nach dem Speichern stehen die Rechnungen wieder auf „Zur Prüfung“.
Änderungen an einer Firma wirken nur auf **neue** Rechnungen. Finalisierte Rechnungen behalten die Firmendaten vom
Zeitpunkt des Finalisierens.

## Briefbogen hinterlegen

Jede Absendefirma kann einen eigenen Briefbogen haben: eine **einseitige PDF im Format A4** (höchstens 5 MB) mit
Logo, Kopf- und Fußzeile. Die Rechnung wird darauf gedruckt. Ohne Briefbogen entsteht die Rechnung auf weißem Papier.

1. Unter **Stammdaten → Absendefirmen…** die Firma wählen (eine neue Firma vorher speichern).
2. **Briefbogen-PDF hochladen…** und die Datei auswählen.
3. Das Programm prüft die Datei und meldet das Ergebnis.

### Was geprüft wird

Die fertige Rechnung muss als PDF/A-3 gültig sein (Archivformat). Manche Briefbogen-PDFs enthalten Merkmale, die das
verhindern. Diese werden **abgelehnt** – der Briefbogen wird dann nicht gespeichert:

| Ablehnungsgrund | Typische Ursache |
|---|---|
| CMYK-Farben (Druckfarben) | Briefbogen wurde für die Druckerei angelegt (Flächen, Bilder, Verläufe oder Sonderfarben in CMYK) |
| Schrift nicht eingebettet | beim Export wurde „Schriften einbetten“ nicht gewählt |
| LZW-Komprimierung in Grafiken | sehr alte Exportprogramme |
| Kennwortschutz | die Datei ist geschützt |
| Inhalt nicht lesbar bzw. nicht prüfbar | die Datei ist beschädigt oder ungewöhnlich aufgebaut – neu exportieren |

**Abhilfe:** Bitten Sie die Agentur bzw. Druckerei um eine Fassung **als PDF/A** oder **mit RGB-Farben und
eingebetteten Schriften** (z. B. PDF/X-4 mit RGB-Ausgabe). Die Meldung des Programms nennt den genauen Grund.

**Automatisch behoben** werden dagegen geglättete Bilder, Links und eingebettete Skripte; mehrere Seiten (nur die
erste wird verwendet) oder ein anderes Format als A4 werden als Hinweis gemeldet.

> Die Prüfung im Programm erkennt die häufigen Hindernisse, ist aber keine vollständige PDF/A-Validierung.
> Die Meldung lautet deshalb „keine Hindernisse gefunden“. Zusätzlich prüft das Programm den hinterlegten
> Briefbogen bei **jedem Finalisieren** erneut.

**Briefbogen entfernen** löscht den Briefbogen der Firma; neue Rechnungen entstehen dann auf weißem Papier.
Finalisierte Rechnungen bleiben unverändert.

## Layout einstellen

Wo Anschrift, Rechnungsangaben und Rechnungsinhalt auf dem Briefbogen stehen, legen Sie je Absendefirma im
**Layout-Editor** fest: **Stammdaten → Absendefirmen…** → Firma wählen → **Layout bearbeiten…**

![Layout-Editor](bilder/e03-layout-editor.png)
*Abb. 7: Layout-Editor – links die Werte in mm, rechts die Vorschau mit den verschiebbaren Rahmen*{.bild}

### Blöcke

| Block | Inhalt | Standard X / Y / Breite (mm) |
|---|---|---|
| Absenderzeile (lila) | kleine Zeile über dem Anschriftfeld | 25 / 50 / 85 |
| Anschriftfeld (blau) | Anschrift des Empfängers | 25 / 56 / 85 |
| Informationsblock (grün) | Rechnungsnummer, Datum, Kundennummer, Leistungsdatum, Bestellnummer, Referenz, unsere Auftragsnummer, „Unser Angebot“ … | 125 / 50 / 65 |
| Rechnungsinhalt (orange) | Titel, Positionen, Summen, Hinweise, Texte | 25 / 103 / 165 |
| Untere Grenze des Inhalts | Oberkante der Fußzeile des Briefbogens | 262 |

Die Standardwerte entsprechen DIN 5008 (Form B) und passen für Fensterbriefumschläge. Alle Werte gelten ab der
linken oberen Ecke der Seite.

### Aufbau und Gestaltung

- **Aufbau**: *Informationsblock rechts* (Standard) – alle Angaben neben dem Anschriftfeld – oder *Bezugszeile*: Im
  Informationsblock steht dann nur das Datum, Nummer, Kundennummer, Bestellung, Referenz, Leistungsdatum, Fälligkeit
  und USt-IdNr. stehen in einer Zeile zwischen zwei Linien unter dem Titel. Die Tabelle hat dann kleine Spaltenköpfe,
  der Endbetrag steht über die volle Breite zwischen einfacher und doppelter Linie. **Vorlage Bezugszeile** setzt
  alle Werte für diesen Aufbau, **Standard wiederherstellen** für den Standard (beide behalten die Beschriftungen von
  Bestellnummer, Referenz und Leistungsdatum).
- **Textarten**: Größe der kleinen Schrift, des Titels und des Endbetrags (leer = aus der Grundschrift abgeleitet; die
  kleine Schrift höchstens so groß wie die Grundschrift), Endbetrag fett, Netto und Steuer klein, Zeilenabstand.
- **Titel**: in Großbuchstaben, eigene Farbe, **Nummer hinter dem Titel** (z. B. „RECHNUNG RE-2026-0105“; die Nummer
  steht dann nicht mehr im Informationsblock bzw. in der Bezugszeile) mit Einzug in mm.
- **Weitere Schalter**: Linienfarbe, Währungszeichen („€“ oder „EUR“), Bezeichnung fett, Datum ausgeschrieben
  („22. November 2026“), Kundennummer, Fälligkeit, Hinweis zur Preisart und Spalte USt ausblenden (die Spalte erscheint
  bei unterschiedlichen Steuersätzen trotzdem), „1000 Stück“ als Stückzahl ohne Einheit, Zahlungsbedingungen am
  unteren Rand.
- **Beschriftungen**: Die Texte für Bestellnummer, Referenz, Leistungsdatum, unsere Auftragsnummer, „Unser Angebot“,
  die eigene USt-IdNr., „z. Hd.“, die Spaltenköpfe, Endbetrag, Nettobetrag und die Steuerzeile (mit `{Satz}` für den
  Steuersatz) lassen sich je Firma ändern, z. B. „Ihre Bestellung“ statt „Bestellnr.“. Die Rechnungsmaske zeigt
  dieselben Beschriftungen. In der E-Rechnung (XML) ändert sich nichts.

**Beträge** werden nie über zwei Zeilen umbrochen. Passt ein Betrag nicht in seine Spalte, lässt sich die Rechnung
nicht finalisieren. Beim Aufbau *Informationsblock rechts* passen bei 9 und 10 pt Beträge bis 999.999,99 €, bei 11 pt
bis 99.999,99 €, bei 12 pt nur bis 9.999,99 €. Beim Aufbau *Bezugszeile* wachsen die Spalten mit der Schrift. Die
Beispielrechnung im Layout-Editor enthält große Beträge und zeigt solche Grenzen als Hinweis.

### Bedienung

- **Mit der Maus**: Rahmen verschieben, am rechten Rand die Breite ziehen, beim Rechnungsinhalt am unteren Rand die
  untere Grenze ziehen. Die Werte rasten auf 0,5 mm ein; die Vorschau wird nach dem Loslassen neu erzeugt.
- **Schrift und Größe**: Arial, Calibri, Segoe UI, Georgia, Verdana oder Tahoma, 7–12 pt (Standard: Arial 9 pt).
- **Absenderzeile drucken**: abschalten, wenn der Briefbogen die Absenderzeile schon enthält.
- **Eigene USt-IdNr./Steuernummer im Informationsblock**: abschalten, wenn sie schon in der Fußzeile steht.
- **Mit der Tastatur**: Werte in mm direkt in die Felder links eingeben, Dezimalstellen mit Komma (z. B. 25,5). Eine Eingabe mit Punkt („25.5“) wird abgelehnt und
  bleibt rot markiert im Feld stehen.
- **Vorschau**: „Beispiel (ungünstigster Fall)“ zeigt eine Rechnung mit allen Feldern, langen Texten, großen
  Beträgen, Bezug auf ein Angebot und einer Lieferanschrift – passt sie, passt jede Rechnung. Alternativ lässt sich die letzte echte
  Rechnung der Firma anzeigen.
- Die gestrichelte Linie zeigt, wo der Inhalt tatsächlich endet; sie wird rot, wenn er über die untere Grenze reicht.
- Unter **Prüfung** stehen Eingabefehler und **Überlappungen** von Blöcken. Beides verhindert das Speichern: Eine
  Rechnung mit überlappenden Blöcken ließe sich auch nicht finalisieren. Reicht der Inhalt der Beispielrechnung nur
  über die untere Grenze oder passt einer ihrer großen Beträge nicht in die Spalte, ist das ein Hinweis – Rechnungen
  mit kürzeren Texten und kleineren Beträgen passen dann trotzdem.
- Unter **Briefbogen** steht das Prüfergebnis des hinterlegten Briefbogens.
- **Standard wiederherstellen** setzt alle Werte auf die Standardwerte zurück. **Speichern** übernimmt das Layout.

Das Layout wirkt auf alle neuen Rechnungen, Angebote und Vorschauen der Firma. Finalisierte Rechnungen bleiben
unverändert. Ist die eingestellte Schrift auf einem Rechner nicht installiert, verwendet FERDInAND eine andere und
nennt das nach dem Finalisieren als Hinweis.

## Admin-PIN: Firmenstammdaten sperren

Damit Absendefirmen, Briefbogen und Layout nicht versehentlich geändert werden, lassen sie sich mit einer
**Admin-PIN** sperren. Rechnungen schreiben und den **Empfänger-Stamm** pflegen können alle Benutzer weiterhin.

1. **Stammdaten → Admin-PIN…** wählen.
2. Die PIN zweimal eingeben (mindestens 4 Zeichen, Buchstaben und Ziffern erlaubt) und mit **OK** bestätigen.

![Admin-PIN festlegen](bilder/e05-admin-pin.png)
*Abb. 8: Admin-PIN festlegen*{.bild}

Die PIN gilt für **alle Benutzer** dieser Datenbank (Datenordner bzw. SQL Server); gespeichert wird sie nicht im
Klartext, sondern nur als Prüfwert in der Datenbank. Im Mehrbenutzerbetrieb schützt sie auch die PDF-Ablage. Wer die PIN festlegt, kann in derselben Sitzung weiterarbeiten – ab dem nächsten Start ist gesperrt.

Im gesperrten Zustand zeigt **Stammdaten → Absendefirmen…** alle Daten nur zum Ansehen. **Entsperren…** fragt die PIN
ab und gibt die Bearbeitung bis zum Beenden des Programms frei.

![Absendefirmen gesperrt](bilder/e06-absendefirmen-gesperrt.png)
*Abb. 9: Gesperrte Absendefirmen – Ändern erst nach „Entsperren…“*{.bild}

- **PIN ändern oder entfernen**: wieder **Stammdaten → Admin-PIN…**. Zuerst die bisherige PIN eingeben, dann die neue.
  Bleiben beide Felder der neuen PIN leer, wird die PIN nach einer Rückfrage entfernt – dann ist nichts mehr gesperrt.
- **PIN vergessen**: Im **Datenordner** eine leere Datei `pin-reset` (oder `pin-reset.txt`) anlegen und FERDInAND
  neu starten. Das Programm entfernt die PIN, löscht die Datei und meldet das. Danach eine neue PIN festlegen. Wer im
  Datenordner Dateien anlegen kann, kann die Sperre also aufheben – legen Sie die Datei nur als Betreuer an. Im
  Mehrbenutzerbetrieb entfernt die IT die PIN per SQL (Kapitel „Mehrbenutzerbetrieb mit SQL Server“).
- Die Sperre schützt vor versehentlichen Änderungen in FERDInAND, **nicht** vor Absicht: Wer Schreibrechte auf den
  Datenordner bzw. die Datenbank hat, kann sie mit anderen Programmen bearbeiten. Dagegen helfen nur die Rechte.

## Demo-Modus für Schulung und Vorführung

`Ferdinand.exe --demo` startet das Programm mit erfundenen Beispieldaten (Bedienungsanleitung, Kapitel „Ausprobieren
im Demo-Modus“). Für die Einrichtung wichtig:

- Datenbank und Ablage der Demo liegen in `%TEMP%\Ferdinand\Demo-<zufällig>` und werden beim Beenden gelöscht; Reste
  nach einem Absturz räumt der nächste Demo-Start weg. Selbst gespeicherte Exporte bleiben erhalten; Vorschau- und
  Druckkopien landen wie sonst in `%TEMP%\Ferdinand` und werden nach einiger Zeit entfernt. Datenbank, Speicherorte,
  Sitzungssperre und Admin-PIN des echten Datenbestands werden nicht verwendet – auch nicht im Mehrbenutzerbetrieb.
- Briefbögen und Beispieldaten sind im Programm enthalten; es wird nichts zusätzlich installiert. Der Installer legt
  keine eigene Verknüpfung an – bei Bedarf eine Verknüpfung auf `Ferdinand.exe` mit dem Zusatz `--demo` anlegen.
- Alle PDFs der Demo tragen das Wasserzeichen „DEMO“.

## Technische Hinweise

| Datei / Ordner | Bedeutung |
|---|---|
| `<Datenordner>\ferdinand.db` | Datenbank (SQLite, Einzelplatz) |
| `<Datenordner>\ferdinand.lock` | Sperrdatei (nur eine Person gleichzeitig) |
| `<Ablage>\<Firma>\<Jahr>\<Nummer>.pdf` | finalisierte Rechnungen, schreibgeschützt |
| `<Ablage>\<Firma>\Angebote\<Jahr>\<Nummer>.pdf` | erstellte Angebote (PDF/A ohne eingebettete Rechnungsdaten), schreibgeschützt |
| `<Datenordner>\ferdinand.db.v4.bak` | Kopie der Datenbank vor der Umstellung einer Datenbank von Version 0.3.0 |
| `<Datenordner>\ferdinand.db.v5.bak` | Kopie der Datenbank vor der Umstellung von 0.5.1–0.6.x auf 0.7.0 (Bearbeitungsprotokoll) |
| `<Datenordner>\ferdinand.db.v6.bak` | Kopie der Datenbank vor der Umstellung von 0.7.x auf 0.8.0 (Einstellungen je Benutzer) |
| `<Datenordner>\ferdinand.db.v7.bak` | Kopie der Datenbank vor der Umstellung von 0.8.x auf 0.9.0 (Angebote, Prüfung) |
| `<Datenordner>\pin-reset` | Notfall-Freigabe: entfernt beim nächsten Start die Admin-PIN (wird danach gelöscht; nur Einzelplatz) |
| Schema `ferdinand` auf dem SQL Server | Datenbank im Mehrbenutzerbetrieb, mit den PDFs der finalisierten Rechnungen |
| `%LOCALAPPDATA%\Programs\Ferdinand` bzw. `C:\Program Files\Ferdinand` | Programmordner (nur für mich bzw. für alle Benutzer); darin `Hilfe\` mit den Anleitungen und `SQL\` mit dem Einrichtungsskript |
| `C:\ProgramData\Ferdinand\ferdinand.settings.json` | Datenbank und Speicherorte für alle Benutzer des Rechners (optional; gilt nur, wenn sie den Administratoren gehört und nur von ihnen geändert werden kann) |
| `%APPDATA%\Ferdinand\settings.json` | Datenbank und Speicherorte des einzelnen Benutzers |
| `%APPDATA%\Ferdinand\ui.json` | nur bis 0.7.x: ausgeblendete Spalte „Zuletzt bearbeitet“; ab 0.8.0 stehen die Spalten je Benutzer in der Datenbank (die Einstellung wird einmal übernommen) |
| `%LOCALAPPDATA%\Ferdinand` | Zwischenspeicher der Vorschau (alte Dateien werden beim Start gelöscht) |
| `%TEMP%\Ferdinand` | Vorschauen, Druckkopien und vorübergehende Kopien von PDFs aus der Datenbank (nach 12 Stunden beim Start gelöscht) |

- **Format**: ZUGFeRD 2.x, Profil EN 16931 (Comfort), PDF/A-3 mit eingebettetem XML. Eine reine XRechnung (XML ohne
  PDF, z. B. für öffentliche Auftraggeber) wird nicht erzeugt.
- **Unveränderbarkeit (GoBD)**: Finalisierte Rechnungen sind in der Datenbank gesperrt (bei SQL Server samt PDF) und in
  der Ablage schreibgeschützt; für jedes PDF ist ein SHA-256-Fingerabdruck gespeichert (**Rechnung → Unverändert prüfen**).
- **Rechnungsnummern** werden von Hand vergeben und sind je Absendefirma eindeutig – auch für Stornos und Korrekturen.
  Angebote haben einen eigenen Nummernkreis (Vorschlag: letzte Angebotsnummer + 1). Erlaubt sind Buchstaben ohne
  Umlaute, Ziffern, Leerzeichen und `- _ . /`, höchstens 40 Zeichen.
- **Angebote** sind PDF/A-3-Dateien ohne eingebettetes XML – sie sind keine E-Rechnung.
- **Version**: steht im Startbild und in der Titelleiste. Bei Rückfragen bitte immer mit angeben.
