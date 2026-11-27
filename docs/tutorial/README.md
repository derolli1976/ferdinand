# Tutorial-Video

Das Video „FERDInAND – Der Rechnungsablauf“ wird vollständig aus dem Drehbuch erzeugt und nicht eingecheckt. Im Repo
liegen nur das Drehbuch und das Werkzeug.

| Datei | Inhalt |
|---|---|
| `drehbuch.yaml` | Kapitel und Schritte: Sprechtext und was währenddessen zu sehen ist; Stimme, Aussprache, Videoformat |
| `tools/TutorialBuild` | Vertonung, Zusammenschnitt, Untertitel, Kapitelmarken (C#, ffmpeg) |

## Video bauen

```
dotnet run --project tools/TutorialBuild                       # = bauen
dotnet run --project tools/TutorialBuild -- pruefen            # Drehbuch prüfen (ohne Netzwerk, ohne Kosten)
dotnet run --project tools/TutorialBuild -- bauen --anbieter windows   # Probelauf mit der Windows-Stimme
dotnet run --project tools/TutorialBuild -- stimmen [--suche <text>]  # Stimmen des ElevenLabs-Kontos (voice_id)
dotnet run --project tools/TutorialBuild -- probe --stimmen <id1>,<id2> --modelle eleven_multilingual_v2,eleven_v3
```

Ergebnis unter `artifacts/tutorial/`:

- `FERDInAND-Rechnungsablauf.mp4` mit Untertitelspur (Deutsch) und Kapitelmarken,
- daneben die Untertitel als `.srt`,
- mit `--anbieter windows` beide mit der Endung `-windows`.

`probe` vertont einen Text (Vorgabe: zweiter Schritt, eigener Text mit `--text "…"`) mit mehreren Stimmen nach
`artifacts/tutorial/proben/`. Mit `--modelle` lassen sich Modelle vergleichen; Proben, die der Dienst ablehnt,
meldet das Werkzeug und macht mit den übrigen weiter.

Voraussetzungen sind ffmpeg und für ElevenLabs die Benutzer-Umgebungsvariable `ELEVENLABS_API_KEY` (siehe
`docs/ENTWICKLUNGSUMGEBUNG.md`). Am Ende prüft das Werkzeug das Video selbst mit ffprobe: Bild und Ton gleich lang,
Untertitelspur vorhanden, eine Kapitelmarke je Kapitel. Die Lautheit wird auf −16 LUFS angeglichen.

## Drehbuch pflegen

- Ein **Schritt** besteht aus `id`, `text` und entweder `bild` (Pfad im Repo, optional `ausschnitt: [x, y, breite,
  höhe]` in Bildpixeln zum Heranzoomen) oder `titelkarte` (Zeilen mit `|` trennen). `pause_nach` (Sekunden)
  überschreibt die Vorgabe.
- **Vertont wird nur, was sich geändert hat.** Der Zwischenspeicher (`artifacts/tutorial/ton`) richtet sich nach
  Anbieter, Modell, Stimme, Stimmeinstellungen und Sprechtext. Eine Änderung an `stimme` vertont also alles neu.
  OpenAI klingt bei jedem Aufruf etwas anders – den Zwischenspeicher deshalb nicht ohne Grund löschen.
- **Aussprache:** Begriffe, die die Stimme falsch liest, unter `aussprache` ersetzen (nur für den Ton, die Untertitel
  behalten die Schreibweise). Ersetzt werden ganze Wörter, längere Einträge zuerst.
- Unbekannte Schlüssel im Drehbuch sind ein Fehler (Tippfehler fallen sofort auf). `pruefen` meldet alle Fehler auf
  einmal, auch Bilder, die fehlen, und Ausschnitte außerhalb des Bildes.
- Jeder Schritt wird auf ganze Videobilder aufgerundet; die Tonspur des ganzen Films wird in einem Stück gebaut. So
  verschieben sich Bild und Ton auch über viele Schritte nicht gegeneinander.

## Stimme

Vorgabe ist **ElevenLabs**, Modell `eleven_v4` mit der deutschen Stimme „Carla Blum“ (`stimme.stimme` = voice_id;
nach Hörprobe gegen `eleven_multilingual_v2` und `eleven_v3` gewählt). Klang über `tempo` (0,7–1,2), `stabilitaet`,
`aehnlichkeit` und `stil` (je 0–1). Jeder Schritt bekommt den vorigen und den nächsten Text als Kontext mit, damit die Betonung über Schrittgrenzen gleichmäßig
bleibt; ein fester `seed` macht erneute Vertonungen möglichst ähnlich (garantiert ist das nicht). Kosten: ElevenLabs
rechnet in Zeichen bzw. Credits ab – ein ganzer Durchlauf hat rund 4.000 Zeichen, danach nur noch geänderte Schritte.

Weitere Anbieter: OpenAI (`anbieter: openai`, `OPENAI_API_KEY`; die Modelle schaltet OpenAI am 6. Januar 2027 ab)
und die Windows-Stimme (`--anbieter windows`), die mechanisch klingt und nur für Probeläufe gedacht ist. Vertonte
Schritte liegen nur im Zwischenspeicher des Rechners, auf dem sie entstanden sind.
