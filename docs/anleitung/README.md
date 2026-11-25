# Anleitungen

| Datei | Inhalt |
|---|---|
| `bedienung.md` | Bedienungsanleitung für alle, die Rechnungen schreiben |
| `einrichtung.md` | Einrichtung: Installation, Datenbank und Speicherorte, Mehrbenutzerbetrieb mit SQL Server, Absendefirmen, Briefbogen, Layout |
| `bilder/` | Bildschirmfotos und Beispiel-PDFs (fiktive Demodaten) |
| `druck.css` | Druckvorlage für die PDF-Fassung |

## PDF erzeugen

```
dotnet run --project tools/DocBuild
```

Erzeugt `artifacts/anleitung/Ferdinand-Bedienung.pdf` und `Ferdinand-Einrichtung.pdf` (Markdown → HTML →
PDF über Microsoft Edge, headless; Dokumenttitel „FERDInAND – Bedienungsanleitung“ bzw. „FERDInAND – Einrichtung“).
`[[INHALT]]` im Text wird durch ein Inhaltsverzeichnis der Kapitel ersetzt. Die Release-Action ruft DocBuild auf; der
Installer legt die beiden PDFs als `Hilfe\Ferdinand-*.pdf` in den Programmordner (Menü „Hilfe“ im Programm).

Edge wird unter `Program Files (x86)` bzw. `Program Files\Microsoft\Edge\Application` gesucht (so auch auf dem
GitHub-Runner), sonst über die Registry; notfalls den Pfad in der Umgebungsvariable `EDGE_PATH` angeben. Ist eine
Ziel-PDF gesperrt (z. B. im PDF-Betrachter geöffnet), bricht DocBuild mit einer Meldung und Exitcode 2 ab.

## Bildschirmfotos erneuern

Nach Änderungen an der Oberfläche:

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools/DocBuild/screenshots.ps1 -Publish
```

Das Skript veröffentlicht die App nach `artifacts/app`, legt Demodaten unter `artifacts/demo-anleitung` an, bedient
die App per UI-Automation und speichert die Bilder unter `bilder/`. Voraussetzungen: entsperrter Bildschirm,
Benutzereinstellungen unter `%APPDATA%\Ferdinand` legt das Skript vorübergehend beiseite, .NET-SDK im PATH
(siehe `DOTNET_ROOT` in der Entwicklungsumgebung) und SQL Server LocalDB: Für die Bilder zum Mehrbenutzerbetrieb
legt das Skript die Datenbank `ferdinand_anleitung` an (Demodaten per `tools/DemoData --sqlserver`) und löscht sie
am Ende wieder. Während des Laufs Maus und Tastatur nicht benutzen.
