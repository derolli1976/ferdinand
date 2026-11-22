# Anleitungen

| Datei | Inhalt |
|---|---|
| `bedienung.md` | Bedienungsanleitung für alle, die Rechnungen schreiben |
| `einrichtung.md` | Einrichtung: Installation, Speicherorte, Absendefirmen, Briefbogen, Layout |
| `bilder/` | Bildschirmfotos und Beispiel-PDFs (fiktive Demodaten) |
| `druck.css` | Druckvorlage für die PDF-Fassung |

## PDF erzeugen

```
dotnet run --project tools/DocBuild
```

Erzeugt `artifacts/anleitung/E-Rechnung-Bedienung.pdf` und `E-Rechnung-Einrichtung.pdf` (Markdown → HTML →
PDF über Microsoft Edge). `[[INHALT]]` im Text wird durch ein Inhaltsverzeichnis der Kapitel ersetzt.

## Bildschirmfotos erneuern

Nach Änderungen an der Oberfläche:

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools/DocBuild/screenshots.ps1 -Publish
```

Das Skript veröffentlicht die App nach `artifacts/app`, legt Demodaten unter `artifacts/demo-anleitung` an, bedient
die App per UI-Automation und speichert die Bilder unter `bilder/`. Voraussetzungen: entsperrter Bildschirm,
keine Benutzereinstellungen unter `%APPDATA%\ERechnung` (sonst erscheint der Startdialog nicht), .NET-SDK im PATH
(siehe `DOTNET_ROOT` in der Entwicklungsumgebung). Während des Laufs Maus und Tastatur nicht benutzen.
