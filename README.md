# Ferdinand

**E-Rechnungen (ZUGFeRD) für kleine Firmengruppen**

*FERDInAND – Fakturierung Elektronischer Rechnungen Durch Integrierte Ausgabe Nach DIN EN 16931*

Ferdinand ist ein Windows-Desktop-Programm zum Schreiben einfacher Rechnungen als **E-Rechnung im ZUGFeRD-Format**
(Profil EN 16931 / Comfort): eine PDF/A-3-Datei mit eingebetteten XML-Rechnungsdaten. Gedacht für kleine
Firmengruppen mit mehreren Absendefirmen, einseitige Rechnungen mit höchstens drei Positionen und – je Absendefirma
einstellbar – Brutto- oder Nettoeinzelpreisen.

> ## ⚠️ Haftungsausschluss – keine Garantie
>
> **Für die Korrektheit, Vollständigkeit und rechtliche Zulässigkeit der mit diesem Programm erzeugten Rechnungen
> wird keinerlei Garantie oder Haftung übernommen.** Das gilt insbesondere für Beträge, Steuerberechnung und
> -ausweis, die Wahl der Steuerkategorie, Pflichtangaben nach § 14 UStG, die Konformität mit EN 16931, ZUGFeRD und
> PDF/A sowie für die Aufbewahrung (GoBD).
>
> Das Programm ist **keine Steuer- oder Rechtsberatung**. Die eingebauten Prüfungen erkennen nur formale Fehler und
> ersetzen keine fachliche Kontrolle. Prüfen Sie jede Rechnung vor dem Versand selbst und lassen Sie den Einsatz –
> insbesondere die Behandlung von Steuerfällen, Rundung, Storno und Rechnungskorrektur – von Ihrer Steuerberatung
> abnehmen. Die Nutzung erfolgt auf eigenes Risiko.

![Rechnungsmaske mit Live-Vorschau](docs/anleitung/bilder/b03-rechnungsmaske.png)

## Funktionen

- **Rechnungen erfassen**: bis zu 3 Positionen mit mehrzeiliger Beschreibung, Brutto- oder Nettopreise, Einheiten nach
  UN/ECE Rec. 20 (inkl. „1000 Stück“), Live-Berechnung, Live-Prüfung der Pflichtangaben und Live-Vorschau.
- **Steuerfälle**: 19 % / 7 % (auch gemischt), steuerfrei, Reverse Charge (§ 13b UStG), innergemeinschaftliche
  Lieferung, Ausfuhr, nicht steuerbar – jeweils mit Pflichtangaben und Hinweistexten.
- **Brutto- oder Nettopreise je Absendefirma**:
  - *Bruttopreise*: Die Steuer wird je Satz aus dem Brutto herausgerechnet; Cent-Differenzen werden über den
    Rundungsbetrag (BT-114) ausgeglichen, sodass der Zahlbetrag exakt dem erfassten Brutto entspricht.
  - *Nettopreise*: Die Steuer wird je Satz auf die Nettosumme aufgeschlagen („Nettobetrag – zzgl. USt –
    Gesamtbetrag“), ohne Rundungsbetrag.
  - Jede Rechnung speichert ihre Preisart; ein Wechsel der Einstellung ändert keine bestehenden Rechnungen, Korrekturen
    und Stornos folgen der Ursprungsrechnung.
- **Finalisieren**: PDF/A-3 mit ZUGFeRD-XML, schreibgeschützte Ablage `<Firma>\<Jahr>\<Nummer>.pdf`,
  SHA-256-Prüfsumme, Sperre der Rechnung in der Datenbank.
- **Storno und Rechnungskorrektur** mit festem Bezug auf die Ursprungsrechnung (Typ 381), Betragsgrenze je
  Steuersatz, Korrekturstand in der Rechnungsliste; Korrekturen zu Rechnungen aus Altsystemen.
- **Briefbogen je Absendefirma** mit Prüfung auf PDF/A-Tauglichkeit und **Layout-Editor** (Blockpositionen in mm,
  Drag & Drop, Live-Vorschau).
- **Stammdaten**: Absendefirmen, Empfänger, Vorschläge aus früheren Positionen und Texten.
- **Demo-Modus** (`Ferdinand.exe --demo`): startet mit fiktiven Beispieldaten in einem temporären Ordner, der beim
  Beenden gelöscht wird – zum Ausprobieren und Vorführen, ohne echte Daten zu berühren. Hinweisband, „(Demo)“ im
  Titel und Wasserzeichen „DEMO“ auf allen PDFs.
- **Für Terminal Server geeignet**: Datenbank (SQLite) und Ablage auf einem Netzlaufwerk; eine Sitzungssperre
  sorgt dafür, dass immer nur eine Person gleichzeitig arbeitet (Einzelplatzbetrieb).

Nicht enthalten: E-Mail-Versand, XRechnung (reines XML), Artikelstamm, mehrseitige Rechnungen, Rabatte/Zuschläge.

## Dokumentation

| Dokument | Inhalt |
|---|---|
| [Bedienungsanleitung](docs/anleitung/bedienung.md) | Rechnungen schreiben, finalisieren, stornieren und korrigieren |
| [Einrichtung](docs/anleitung/einrichtung.md) | Installation, Speicherorte, Absendefirmen, Briefbogen, Layout |
| [Umsetzungsplan](docs/PLAN.md) | Anforderungen, Entscheidungen, Rechenlogik, Stand der Phasen und Prüfergebnisse |

Die Anleitungen lassen sich als PDF erzeugen (siehe [docs/anleitung/README.md](docs/anleitung/README.md)).

## Voraussetzungen

- **Betrieb**: Windows 10 ab 1809 bzw. Windows Server ab 2019 (x64). Die self-contained Veröffentlichung bringt die
  .NET-Laufzeit mit. Für die eingebettete Vorschau wird die Microsoft Edge WebView2 Runtime benötigt (optional).
- **Entwicklung**: .NET 10 SDK.
- **Integrationstests**: Java 17+ und die Mustang-CLI (`tools/validator/get-mustang.ps1`, wird nicht eingecheckt).

## Bauen, testen, ausprobieren

```
dotnet build Ferdinand.slnx
dotnet test Ferdinand.slnx

# lauffähiger Ordner ohne .NET-Installation
dotnet publish src/Ferdinand.App -c Release -r win-x64 --self-contained -o artifacts/app

# Demo-Modus: fiktive Daten in einem temporären Ordner, nichts bleibt erhalten
artifacts/app/Ferdinand.exe --demo

# fiktive Demodaten dauerhaft anlegen und beim ersten Start als Datenordner wählen
dotnet run --project tools/DemoData -- <Ordner>
```

Die Integrationstests erzeugen alle Beispielrechnungen und prüfen sie mit Mustang (veraPDF für PDF/A-3,
Schematron für EN 16931). Die erzeugten PDFs liegen danach unter `artifacts/beispiele/`.
Auch bestandene Tests sind **keine Garantie** für die Korrektheit im Einzelfall (siehe Haftungsausschluss).

## Release und Installer

Die GitHub Action [.github/workflows/release.yml](.github/workflows/release.yml) baut das Programm, führt alle Tests
aus (inkl. Mustang), erzeugt die Anleitungen als PDF (`tools/DocBuild`) und daraus mit Inno Setup den Installer
`Ferdinand-Setup-<Version>.exe` mit SHA-256-Datei (`Ferdinand-Setup-<Version>.exe.sha256`).

- **Release:** Tag pushen, z. B. `git tag v1.0.0 && git push github v1.0.0`. Der Installer steht danach als Artefakt
  des Laufs und als Anhang des GitHub-Release „Ferdinand 1.0.0“ bereit. Tags mit Zusatz (`v1.0.0-rc1`) werden
  Vorabversionen.
- **Probelauf:** unter „Actions → Release → Run workflow“; dann nur Artefakt, Version `0.0.0-dev.<Laufnummer>`.

Der Installer ([installer/Ferdinand.iss](installer/Ferdinand.iss)) fragt beim Start nach dem Installationsmodus:

| Modus | Rechte | Standardordner | Verknüpfungen |
|---|---|---|---|
| **Nur für mich** (Standard) | keine Administratorrechte | `%LOCALAPPDATA%\Programs\Ferdinand` | Startmenü (optional Desktop) des Benutzers |
| **Für alle Benutzer** | Administratorrechte | `C:\Program Files\Ferdinand` | Startmenü (optional Desktop) aller Benutzer |

- Der Zielordner lässt sich in beiden Modi ändern. Unbeaufsichtigt: `/VERYSILENT /CURRENTUSER` bzw. `/ALLUSERS`,
  Ordner mit `/DIR=…`.
- Die Anleitungen werden als `Hilfe\Ferdinand-Bedienung.pdf` und `Hilfe\Ferdinand-Einrichtung.pdf` im Programmordner
  mitinstalliert.
- Bei „Für alle Benutzer“ gilt eine `ferdinand.settings.json` neben `Ferdinand.exe` als Vorgabe der Speicherorte für
  alle Benutzer (gelesen wird zuerst der Programmordner, dann `%ProgramData%\Ferdinand`, dann `%APPDATA%\Ferdinand`).
  Bei „Nur für mich“ hat jeder Benutzer seinen eigenen Programmordner; eine gemeinsame Vorgabe gehört dann nach
  `%ProgramData%\Ferdinand\ferdinand.settings.json`.
- **Update:** Ein neuer Installer installiert über die vorhandene Version; Modus und Ordner der bisherigen
  Installation werden übernommen (ohne erneute Abfrage des Modus). Datenbank, Ablage und Einstellungen liegen
  außerhalb des Programmordners und bleiben bei Update und Deinstallation erhalten; `ferdinand.settings.json` im
  Programmordner bleibt ebenfalls erhalten.
- **Update von E-Rechnung 0.1.0:** gleiche Installations-ID, daher ein normales Update. Das Programm bleibt im
  bisherigen Ordner `%LOCALAPPDATA%\Programs\E-Rechnung`; die alte `ERechnung.exe` und die Verknüpfungen „E-Rechnung“
  werden entfernt und durch „Ferdinand“ ersetzt. Wer stattdessen „Für alle Benutzer“ installiert, sollte die
  Installation 0.1.0 vorher unter „Apps“ deinstallieren.
- Der Installer ist nicht signiert; Windows SmartScreen kann beim ersten Start warnen („Weitere Informationen →
  Trotzdem ausführen“).

Lokal (mit installiertem Inno Setup 6, Pfade relativ zu `installer\`):

```
dotnet run --project tools/DocBuild
dotnet publish src/Ferdinand.App -c Release -r win-x64 --self-contained -o artifacts/app
"%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" /DAppVersion=1.0.0 /DNumericVersion=1.0.0 installer\Ferdinand.iss
```

ISCC bricht ab, wenn `Ferdinand.exe`, das Programmsymbol (`src/Ferdinand.App/Assets/Ferdinand.ico`) oder eine der
beiden PDFs fehlt.

## Aufbau

| Projekt | Inhalt |
|---|---|
| `src/Ferdinand.Core` | Domänenmodell, Rechenkern (`InvoiceCalculator`), Prüfregeln (`InvoiceValidator`, `CorrectionRules`) |
| `src/Ferdinand.Data` | SQLite-Datenbank (Dapper), Schema mit Sperr-Triggern, Repositories |
| `src/Ferdinand.Output` | PDF-Rendering auf dem Briefbogen (PDFsharp), ZUGFeRD-XML und PDF/A-3, Briefbogen-Prüfung, Rechnungsliste als Excel/PDF |
| `src/Ferdinand.Application` | Abläufe: Prüfen, Vorschau, Finalisieren, Ablage, Einstellungen, Sitzungssperre |
| `src/Ferdinand.App` | WPF-Oberfläche (MVVM) |
| `tests/…` | Unit- und Integrationstests (xUnit, Mustang) |
| `tools/DemoData` | legt einen Datenordner mit den fiktiven Demodaten an (dieselben wie im Demo-Modus, `DemoSeeder`) |
| `tools/DocBuild` | erzeugt die Anleitungen als PDF (für Installer und Hilfe-Menü) und die Bildschirmfotos |
| `tools/MockLetterhead` | erzeugt die fiktiven Muster-Briefbögen unter `assets/vorlagen/` |
| `spike/` | Technik-Spike aus Phase 0 |

## Verwendete Bibliotheken

| Bibliothek | Zweck | Lizenz |
|---|---|---|
| [ZUGFeRD-csharp](https://github.com/stephanstapel/ZUGFeRD-csharp) 18.0.1 | ZUGFeRD-XML und PDF/A-3-Einbettung | Apache-2.0 |
| PDFsharp (PDFsharp-extended, über ZUGFeRD.PDF-csharp) | PDF-Erzeugung | MIT |
| Open XML SDK (DocumentFormat.OpenXml) | Excel-Export der Rechnungsliste | MIT |
| Microsoft.Data.Sqlite, Dapper | Datenbank | MIT / Apache-2.0 |
| CommunityToolkit.Mvvm | MVVM-Grundlagen der Oberfläche | MIT |
| Microsoft.Web.WebView2 | eingebettete PDF-Vorschau | Lizenzbedingungen von Microsoft |
| Mustang-CLI (nur Tests, nicht eingecheckt) | Validierung PDF/A und EN 16931 | Apache-2.0 |

Hinweis: ZUGFeRD-csharp wird vom Maintainer ab 30.11.2026 nur noch als Legacy geführt; die Version ist hinter einer
eigenen Schnittstelle (`IEInvoiceWriter`) gekapselt (siehe Plan, Abschnitt 9.3).

## Lizenz

Ferdinand steht unter der [MIT-Lizenz](LICENSE). Die Lizenz schließt – wie der Haftungsausschluss oben – jede
Gewährleistung und Haftung aus. Für die verwendeten Bibliotheken gelten deren eigene Lizenzen (siehe „Verwendete
Bibliotheken“); der Installer legt die Lizenz als `LICENSE.txt` in den Programmordner.

## Beispieldaten

Alle Firmen, Personen, Anschriften, Steuernummern und Bankverbindungen in Code, Tests, Briefbögen und
Bildschirmfotos sind **frei erfunden** („Muster Gruppe“, „Kunde AG“).
