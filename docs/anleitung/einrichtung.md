# E-Rechnung – Einrichtung

Diese Anleitung beschreibt, wie E-Rechnung eingerichtet wird: Installation, Speicherorte, Absendefirmen,
Briefbogen und Layout. Sie richtet sich an die Person, die das Programm für die Firmengruppe betreut.
Die tägliche Arbeit mit Rechnungen beschreibt die **„E-Rechnung – Bedienungsanleitung“**.

Alle Firmen, Kunden und Beträge in den Bildern sind erfunden.

[[INHALT]]

## Voraussetzungen und Installation

| Thema | Anforderung |
|---|---|
| Betriebssystem | Windows 10 ab Version 1809 oder Windows Server ab 2019 (mit Desktopdarstellung), auch als Terminal Server |
| .NET | nicht nötig – das Programm bringt seine Laufzeit mit |
| Vorschau in der Rechnungsmaske | Microsoft Edge WebView2 Runtime – unter Windows 10/11 meist vorhanden, auf Windows Server ggf. nachinstallieren (kostenlos von Microsoft). Fehlt sie, bleibt „Vorschau extern öffnen“. |
| Speicherplatz | Programmordner ca. 170 MB je Benutzer; Daten wenige MB pro Jahr |
| Rechte | **keine Administratorrechte** – weder zum Installieren noch zum Ausführen; Schreibrechte auf Datenordner und Ablage |

**Installation:** `E-Rechnung-Setup-<Version>.exe` starten (aus dem GitHub-Release; die Datei `.sha256` daneben
enthält die Prüfsumme). Der Installer richtet das Programm **für den angemeldeten Benutzer** ein:

- Programmordner `%LOCALAPPDATA%\Programs\E-Rechnung`,
- Eintrag „E-Rechnung“ im Startmenü, auf Wunsch ein Desktop-Symbol,
- Deinstallation unter *Einstellungen → Apps*.

Auf dem Terminal Server installiert daher **jeder Benutzer** das Programm einmal selbst (oder ein Admin führt den
Installer in jeder Benutzersitzung aus, still mit `E-Rechnung-Setup-<Version>.exe /VERYSILENT`). Der Installer ist
nicht signiert; Windows SmartScreen kann beim ersten Start warnen („Weitere Informationen → Trotzdem ausführen“).
Ist auf dem Server AppLocker oder eine Softwareeinschränkung aktiv, muss das Ausführen aus
`%LOCALAPPDATA%\Programs\E-Rechnung` erlaubt sein.

Beim Start zeigt das Programm kurz ein Startbild mit der **Versionsnummer**; sie steht auch in der Titelleiste.
Benutzerbezogene Hilfsdaten (Vorschau-Zwischenspeicher) legt das Programm unter `%LOCALAPPDATA%\ERechnung` an.

**Update:** Programm beenden und den Installer der neuen Version ausführen – er installiert über die alte Version.
Datenbank, Ablage und Einstellungen bleiben unverändert. Die Datenbank wird beim ersten Start einer neuen Version bei
Bedarf automatisch angepasst; vorher legt das Programm eine Kopie `erechnung.db.v<alte Version>.bak` im Datenordner
an. Danach meldet eine **ältere** Programmversion „Die Datenbank stammt von einer neueren Programmversion“ – deshalb
bei einem Update **alle Benutzer** aktualisieren.

**Deinstallation:** entfernt nur das Programm. Datenordner, Ablage und Einstellungen bleiben erhalten.

## Speicherorte festlegen

E-Rechnung arbeitet mit zwei Speicherorten:

- **Datenordner**: enthält die Datenbank `erechnung.db` (Firmen, Empfänger, Rechnungen) und die Sperrdatei.
- **Ablage**: hier liegen alle finalisierten Rechnungen als PDF, geordnet nach `Ablage\<Firma>\<Jahr>\<Nummer>.pdf`.
  Bleibt das Feld leer, ist es der Unterordner „Ablage“ im Datenordner.

Empfohlen ist ein **Netzlaufwerk mit Datensicherung**, z. B. `\\server\buchhaltung\e-rechnung`.

### Beim ersten Start

Findet das Programm keine Einstellungen, fragt es beim Start nach den Speicherorten. Die Auswahl wird **für den
angemeldeten Benutzer** gespeichert (`%APPDATA%\ERechnung\settings.json`).

![Speicherorte](bilder/e01-speicherorte.png)
*Abb. 1: Abfrage der Speicherorte beim ersten Start*{.bild}

### Für alle Benutzer vorgeben (empfohlen auf dem Terminal Server)

Legen Sie als Administrator die Datei `C:\ProgramData\ERechnung\erechnung.settings.json` an. Sie gilt für **alle
Benutzer des Rechners**, hat Vorrang vor den Benutzereinstellungen, und niemand muss beim ersten Start etwas
auswählen:

```
{
  "DataDirectory": "\\\\server\\buchhaltung\\e-rechnung",
  "ArchiveDirectory": "\\\\server\\buchhaltung\\e-rechnung\\Ablage"
}
```

In JSON wird jeder Backslash verdoppelt. `ArchiveDirectory` kann entfallen (dann Unterordner „Ablage“).
Benutzer sollten die Datei lesen, aber nicht ändern dürfen (Standardrechte von `C:\ProgramData` passen).

Reihenfolge, in der das Programm sucht – die erste gültige Datei gilt:

1. `erechnung.settings.json` im Programmordner (nur für diesen Benutzer, da pro Benutzer installiert),
2. `C:\ProgramData\ERechnung\erechnung.settings.json` (alle Benutzer des Rechners),
3. `%APPDATA%\ERechnung\settings.json` (Auswahl beim ersten Start).

Ist eine Datei fehlerhaft (z. B. ein fehlendes Komma), meldet das Programm das beim Start mit dem Dateipfad und
verwendet die nächste.

### Nur eine Person gleichzeitig

Damit die Datenbank auf dem Netzlaufwerk nicht beschädigt wird, kann immer nur eine Person mit einem Datenordner
arbeiten. Dafür sorgt die Datei `erechnung.lock` im Datenordner; sie zeigt auch an, wer gerade arbeitet.

- Stürzt das Programm ab oder wird der Rechner ausgeschaltet, gibt Windows die Sperre automatisch frei.
- Auf dem Terminal Server hält eine nur **getrennte** (nicht abgemeldete) Sitzung die Sperre weiter. Kolleginnen
  sehen dann „wird verwendet von …“, bis die Sitzung abgemeldet oder das Programm dort beendet wird.

### Datensicherung

Sichern Sie **Datenordner und Ablage** gemeinsam, am besten täglich und mit mehreren Versionen (z. B.
Schattenkopien auf dem Server). Die Ablage enthält die rechtlich maßgeblichen Rechnungen (Aufbewahrungsfrist
beachten). Ablage und Datenordner dürfen später auf einen anderen Server umziehen – danach nur die Speicherorte
anpassen; die Prüfung „Unverändert?“ funktioniert weiter.

> **Datenbank und Ablage immer zusammen zurücksichern.** Wird nur eine ältere Datenbank zurückgespielt, kennt sie
> neuere Rechnungen in der Ablage nicht. Das Programm überschreibt solche Dateien nie, sondern meldet beim
> Finalisieren „In der Ablage liegt bereits eine Datei mit diesem Namen, die in der Datenbank nicht bekannt ist“.
> Dieselbe Meldung kann nach einem Absturz genau während des Finalisierens erscheinen: Dann liegt eine nicht
> gesperrte Restdatei in der Ablage. Prüfen Sie die Datei und entfernen Sie sie, bevor Sie erneut finalisieren.

Die Datenbank arbeitet bewusst im Journal-Modus „DELETE“, der auf Netzlaufwerken sicher ist. Hat ein anderes
Programm sie auf „WAL“ umgestellt, stellt E-Rechnung sie beim Start zurück und meldet das einmalig.

**Empfohlene Rechte auf dem Netzlaufwerk:** Benutzer dürfen im Datenordner lesen und schreiben, in der Ablage nur
Dateien anlegen und lesen (nicht ändern oder löschen). Das Programm selbst schützt fertige Rechnungen nur gegen
versehentliche Änderungen – gegen Absicht schützen nur die Dateirechte und eine versionierte Datensicherung.

## Absendefirmen anlegen

Jede Firma der Gruppe, die Rechnungen stellt, wird im Reiter **Absendefirmen** einmal angelegt.

![Absendefirmen](bilder/e02-absendefirmen.png)
*Abb. 2: Absendefirma mit Steuer-, Bank- und Kontaktdaten*{.bild}

| Feld | Hinweis |
|---|---|
| Kurzname | erscheint in der Rechnungsliste und als Ordnername in der Ablage (z. B. „Etiketten“). Pflicht, höchstens 20 Zeichen, je Firma eindeutig. |
| Firmenname, Anschrift | wie im Handelsregister. Land als Ländercode (DE). |
| USt-IdNr. / Steuernummer | mindestens eins von beiden ist Pflicht. Für innergemeinschaftliche Lieferungen ist die USt-IdNr. nötig. Die USt-IdNr. wird auf ihre Form geprüft (Länderkürzel + 2–12 Zeichen, z. B. DE123456789) und ohne Leerzeichen gespeichert. |
| Handelsregister | z. B. „HRB 12345 AG Musterstadt“. Pflicht, wenn keine USt-IdNr. vorhanden ist, und bei nicht steuerbaren Leistungen. Empfohlen immer. |
| IBAN, BIC, Bank | Bankverbindung für die Zahlung. IBAN ist Pflicht und wird geprüft. |
| Kontakt, Rechnungs-E-Mail | erscheinen in den XML-Daten der E-Rechnung. |

Wechseln Sie zu einer anderen Firma, ohne gespeichert zu haben, fragt das Programm nach (Speichern, Verwerfen
oder Abbrechen). Änderungen an einer Firma wirken nur auf **neue** Rechnungen. Finalisierte Rechnungen behalten die Firmendaten vom
Zeitpunkt des Finalisierens.

## Briefbogen hinterlegen

Jede Absendefirma kann einen eigenen Briefbogen haben: eine **einseitige PDF im Format A4** (höchstens 5 MB) mit
Logo, Kopf- und Fußzeile. Die Rechnung wird darauf gedruckt. Ohne Briefbogen entsteht die Rechnung auf weißem Papier.

1. Im Reiter **Absendefirmen** die Firma wählen (eine neue Firma vorher speichern).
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
**Layout-Editor** fest: Reiter **Absendefirmen** → Firma wählen → **Layout bearbeiten…**

![Layout-Editor](bilder/e03-layout-editor.png)
*Abb. 3: Layout-Editor – links die Werte in mm, rechts die Vorschau mit den verschiebbaren Rahmen*{.bild}

### Blöcke

| Block | Inhalt | Standard X / Y / Breite (mm) |
|---|---|---|
| Absenderzeile (lila) | kleine Zeile über dem Anschriftfeld | 25 / 50 / 85 |
| Anschriftfeld (blau) | Anschrift des Empfängers | 25 / 56 / 85 |
| Informationsblock (grün) | Rechnungsnummer, Datum, Leistungsdatum, Bestellnummer … | 125 / 50 / 65 |
| Rechnungsinhalt (orange) | Titel, Positionen, Summen, Hinweise, Texte | 25 / 103 / 165 |
| Untere Grenze des Inhalts | Oberkante der Fußzeile des Briefbogens | 262 |

Die Standardwerte entsprechen DIN 5008 (Form B) und passen für Fensterbriefumschläge. Alle Werte gelten ab der
linken oberen Ecke der Seite.

### Bedienung

- **Mit der Maus**: Rahmen verschieben, am rechten Rand die Breite ziehen, beim Rechnungsinhalt am unteren Rand die
  untere Grenze ziehen. Die Werte rasten auf 0,5 mm ein; die Vorschau wird nach dem Loslassen neu erzeugt.
- **Schrift und Größe**: Arial, Calibri, Segoe UI, Georgia, Verdana oder Tahoma, 7–12 pt (Standard: Arial 9 pt).
- **Absenderzeile drucken**: abschalten, wenn der Briefbogen die Absenderzeile schon enthält.
- **Eigene USt-IdNr./Steuernummer im Informationsblock**: abschalten, wenn sie schon in der Fußzeile steht.
- **Mit der Tastatur**: Werte in mm direkt in die Felder links eingeben, Dezimalstellen mit Komma (z. B. 25,5). Eine Eingabe mit Punkt („25.5“) wird abgelehnt und
  bleibt rot markiert im Feld stehen.
- **Vorschau**: „Beispiel (ungünstigster Fall)“ zeigt eine Rechnung mit allen Feldern, langen Texten, großen
  Beträgen und einer Lieferanschrift – passt sie, passt jede Rechnung. Alternativ lässt sich die letzte echte
  Rechnung der Firma anzeigen.
- Die gestrichelte Linie zeigt, wo der Inhalt tatsächlich endet; sie wird rot, wenn er über die untere Grenze reicht.
- Unter **Prüfung** stehen Eingabefehler und **Überlappungen** von Blöcken. Beides verhindert das Speichern: Eine
  Rechnung mit überlappenden Blöcken ließe sich auch nicht finalisieren. Reicht der Inhalt der Beispielrechnung nur
  über die untere Grenze, ist das ein Hinweis – Rechnungen mit kürzeren Texten passen dann trotzdem.
- Unter **Briefbogen** steht das Prüfergebnis des hinterlegten Briefbogens.
- **Standard wiederherstellen** setzt alle Werte auf die Standardwerte zurück. **Speichern** übernimmt das Layout.

Das Layout wirkt auf alle neuen Rechnungen und Vorschauen der Firma. Finalisierte Rechnungen bleiben unverändert.

## Technische Hinweise

| Datei / Ordner | Bedeutung |
|---|---|
| `<Datenordner>\erechnung.db` | Datenbank (SQLite) |
| `<Datenordner>\erechnung.lock` | Sperrdatei (nur eine Person gleichzeitig) |
| `<Ablage>\<Firma>\<Jahr>\<Nummer>.pdf` | finalisierte Rechnungen, schreibgeschützt |
| `<Datenordner>\erechnung.db.v<N>.bak` | Kopie der Datenbank vor einer Umstellung durch ein Update |
| `%LOCALAPPDATA%\Programs\E-Rechnung` | Programmordner (pro Benutzer) |
| `C:\ProgramData\ERechnung\erechnung.settings.json` | Speicherorte für alle Benutzer des Rechners (optional) |
| `%APPDATA%\ERechnung\settings.json` | Speicherorte des einzelnen Benutzers |
| `%LOCALAPPDATA%\ERechnung` | Zwischenspeicher der Vorschau (alte Dateien werden beim Start gelöscht) |

- **Format**: ZUGFeRD 2.x, Profil EN 16931 (Comfort), PDF/A-3 mit eingebettetem XML. Eine reine XRechnung (XML ohne
  PDF, z. B. für öffentliche Auftraggeber) wird nicht erzeugt.
- **Unveränderbarkeit (GoBD)**: Finalisierte Rechnungen sind in der Datenbank gesperrt und in der Ablage
  schreibgeschützt; für jede Datei ist ein SHA-256-Fingerabdruck gespeichert („Unverändert?“ in der Rechnungsliste).
- **Rechnungsnummern** werden von Hand vergeben und sind je Absendefirma eindeutig – auch für Stornos und Korrekturen.
  Erlaubt sind Buchstaben ohne Umlaute, Ziffern, Leerzeichen und `- _ . /`, höchstens 40 Zeichen.
- **Version**: steht im Startbild und in der Titelleiste. Bei Rückfragen bitte immer mit angeben.
