# E-Rechnung – Umsetzungsplan

Einfaches Werkzeug zur Erfassung von Rechnungen (max. 3 Positionen, einseitig) und Erzeugung von
ZUGFeRD-Rechnungen (PDF/A-3 mit eingebettetem XML, Profil **EN 16931 / Comfort**) für eine Firmengruppe.

Stand: 2026-11-23 · Status: freigegeben, Entscheidungen siehe Abschnitt 9 · Phasen 0–5 umgesetzt (Abschnitte 10–15) · Review und Phase 5b siehe Abschnitt 17 · Phasen 7–12 siehe Abschnitte 20–25

---

## 1. Rahmenbedingungen (aus Abstimmung)

| Thema | Entscheidung |
|---|---|
| Einsatz | Einzelplatz, lauffähig auf Windows Terminal Server |
| Profil | ZUGFeRD 2.x, EN 16931 (Comfort) |
| Positionen | max. 3, mehrzeilig (Bezeichnung + Beschreibung), kein Artikelstamm |
| Beträge | alle **brutto** erfasst; Steuer wird mit der Gesamtsumme ausgewiesen. Ab Phase 11 je Absendefirma wahlweise **netto** (Abschnitt 24) |
| Steuerfälle | Regelsatz 19 %, ermäßigt 7 %, gemischt, steuerfrei, Reverse Charge, innergemeinschaftlich, Export |
| Rabatte/Zuschläge | keine – nur Positionen |
| Einheiten | 1000 Stück, Stück, Stunde, Pauschal, kg, … (Auswahlliste) |
| Layout | PDF-Briefbogen je Absendefirma, Position der Blöcke einstellbar |
| Rechnungsnummer | manuell, Eindeutigkeitsprüfung je Absendefirma |
| Empfänger | Adresse, Bestellnummer, Referenz, Ansprechpartner, USt-IdNr. |
| Kopf | Rechnungsdatum, Leistungsdatum/-zeitraum, Zahlungsbedingungen (Freitext), allg. Freitext |
| Ablage | PDF/A-3 speichern, Vorschau, Status „Versendet“ |
| Storno/Gutschrift | ja – Korrektur/Storno eigener Rechnungen (siehe 9.2) |
| Versand | manuell (kein E-Mail-Versand im Tool) |

---

## 2. Architektur

**Native Windows-Desktop-App**, keine lokale Web-App: Auf einem Terminal Server würden sich mehrere
Sitzungen um denselben Port streiten; eine Desktop-App hat dieses Problem nicht.

Vorgeschlagener Stack:

- **.NET 10 (LTS), WPF** (Oberfläche) – .NET 8 ist seit 10.11.2026 ohne Support
- **ZUGFeRD-csharp** (s2industries) – Erzeugung des CII-XML (EN 16931) und Einbettung in PDF/A-3
- **PDFsharp** – Briefbogen-PDF als Hintergrund importieren und Inhalt darüber zeichnen
- **SQLite** (Microsoft.Data.Sqlite) – Stammdaten und Rechnungen

Auslieferung als **self-contained, portabler Ordner** (keine Admin-Installation, keine .NET-Runtime auf dem
Server nötig). Pfade für Datenbank und PDF-Ablage sind in einer Konfigurationsdatei einstellbar
(Standard: `%APPDATA%\E-Rechnung`, alternativ ein Netzlaufwerk).

Zu prüfen in Phase 0: ZUGFeRD-csharp erzeugt PDF/A-3, das veraPDF besteht; Lizenzen von ZUGFeRD-csharp und
PDFsharp passen zum Einsatz.

Schichten:

```
UI (WPF)  →  Anwendungslogik (Berechnung, Validierung, Status)  →  Ausgabe (Layout/PDF, XML)
                                   ↓
                              Speicher (SQLite + PDF-Ablage)
```

Die Berechnungslogik ist UI-unabhängig und vollständig per Unit-Tests abgedeckt.

---

## 3. Datenmodell

**Absendefirma** (`Sender`)
Name, Anschrift, Land, Steuernummer, USt-IdNr., IBAN, BIC, Bank, Handelsregister, Kontakt (Tel./E-Mail),
Vorlage-PDF (Datei), Layout-Konfiguration (Blockpositionen in mm).

**Empfänger** (`Recipient`) – wiederverwendbar
Name, Anschrift, Land, USt-IdNr., Standard-Ansprechpartner.

**Rechnung** (`Invoice`)
Absendefirma, Empfänger (Kopie der Daten zum Zeitpunkt der Erstellung), Rechnungsnummer, Rechnungsart
(Rechnung / Storno / Gutschrift), Bezug auf Ursprungsrechnung, Rechnungsdatum, Leistungsdatum oder
Leistungszeitraum, Bestellnummer, Referenz, Ansprechpartner, Zahlungsbedingungen (Freitext), allgemeiner
Freitext, Status, Zeitstempel (erstellt, finalisiert, versendet), Dateipfad, SHA-256-Hash der PDF.

**Position** (`InvoiceLine`, 1–3 je Rechnung)
Bezeichnung, Beschreibung (mehrzeilig), Menge, Einheit, Einzelpreis (brutto oder netto nach der Preisart der
Rechnung, Abschnitt 24), Steuerkategorie, Steuersatz, Befreiungsgrund (Text, bei 0 %).

**Wiederverwendung ohne Artikelstamm:** Empfänger werden über eine Auswahlliste mit Suche übernommen.
Positionen, Zahlungsbedingungen und Freitexte werden aus früheren Rechnungen per „Übernehmen aus …“
bzw. als Vorschlagsliste (zuletzt verwendet) angeboten. „Rechnung duplizieren“ legt einen neuen Entwurf an.

---

## 4. Rechenlogik

Dieser Abschnitt beschreibt die Bruttoerfassung. Für Nettoeinzelpreise (ab Phase 11) siehe Abschnitt 24.

### 4.1 Positionen

```
Positionswert brutto = Menge × Bruttoeinzelpreis / Preisbasis
```

Preisbasis ist 1 – oder 1000 bei der Einheit „1000 Stück“.
Beispiel: Menge 25 (Tsd.), Preis 12,50 € je 1000 Stück → 312,50 €.

Die Gesamtsumme brutto ist die Summe aller Positionswerte brutto.

### 4.2 Steuer (je Steuerkategorie und Steuersatz)

```
Steuer       = Brutto_Gruppe × Satz / (100 + Satz)   (kaufmännisch auf 2 Stellen gerundet)
Netto_Gruppe = Brutto_Gruppe − Steuer
```

Gemischte Sätze ergeben je Satz eine eigene Zeile im Summenblock und einen eigenen Steuerblock im XML.

Bei 0 %-Kategorien gilt brutto = netto.

### 4.3 Abbildung im XML (EN 16931 rechnet netto)

- Je Position: Nettopreis (BT-146) und Netto-Positionsbetrag (BT-131).
- Der Bruttopreis gehört **nicht** in `GrossPriceProductTradePrice` (BT-148). „Brutto“ heißt dort „vor
  Preisnachlass“, nicht „inkl. USt“.
- Das Netto einer Gruppe wird auf deren Positionen verteilt; der Cent-Rest kommt auf die größte Position.
  So stimmt die Summe der Positionsnettos exakt mit BT-106 überein (BR-CO-10).
- Einheit „1000 Stück“: Menge in Stück (z. B. 25 000, Einheit `H87`) mit Basismenge BT-149 = 1000.
  Die Darstellung im PDF bleibt „25 × 1000 Stück à 12,50 €“.
- Weitere Einheitencodes nach UN/ECE Rec. 20: `H87` Stück, `HUR` Stunde, `KGM` kg, `LS` Pauschal, …

### 4.4 Rundung vs. Prüfregel BR-CO-17 → siehe 9.1 und 10

EN 16931 verlangt `Steuer = round(Netto × Satz)`. Wird die Steuer aus dem Brutto herausgerechnet, geht das
bei etwa jedem sechsten Bruttobetrag nicht exakt auf.

Beispiel bei 19 %:
- 1,22 € brutto → Steuer 0,19 €, Netto 1,03 €.
- Aber 1,03 € × 19 % = 0,1957 €, gerundet **0,20 €**.

In Phase 0 wird mit dem Validator geprüft, ob BR-CO-17 so streng greift (Testfälle 1,22 € und 0,03 €).

---

## 5. Steuerfälle

| Fall | Kategorie | Satz | Pflichten |
|---|---|---|---|
| Regelsatz / ermäßigt | `S` | 19 / 7 | – |
| Steuerfrei | `E` | 0 | Befreiungsgrund (BT-120) |
| Reverse Charge (§ 13b UStG) | `AE` | 0 | USt-IdNr. Käufer, Hinweistext |
| Innergemeinschaftliche Lieferung | `K` | 0 | USt-IdNr. Käufer und Verkäufer, Hinweistext |
| Ausfuhr Drittland | `G` | 0 | Hinweistext |
| Nicht steuerbar | `O` | – | Hinweistext |

Die Kategorie wird je Position gewählt. Vorbelegte Hinweistexte sind editierbar. Die Eingabemaske prüft die
Pflichtfelder vor dem Finalisieren.

---

## 6. Layout und PDF

- **Vorlage:** einseitiges PDF (Briefbogen mit Logo und Footer) je Absendefirma, wird als Hintergrund verwendet.
- **Prüfung beim Hochladen:** veraPDF-Check, ob die Vorlage PDF/A-3-tauglich ist (Schriften eingebettet,
  keine Verschlüsselung, Transparenz). Falls nicht: Konvertierung mit Ghostscript, sonst Ablehnung mit
  verständlicher Meldung.
- **Blockpositionen in mm, je Vorlage gespeichert:** Absenderzeile, Anschriftfeld (DIN 5008), Rechnungskopf
  (Nr., Datum, Leistungsdatum, Bestellnr., Referenz, Ansprechpartner), Positionstabelle, Summenblock,
  Zahlungsbedingungen, Freitext.
- **Layout-Editor:** Zahlenfelder (X, Y, Breite) mit Live-Vorschau. Drag & Drop ist optional für später.
- **Inhalt:** Schriften eingebettet, einseitig. Die Positionsbeschreibung wird umbrochen; eine Warnung erscheint,
  wenn der Inhalt den Bereich überschreitet.
- **Summenblock:**
  ```
  Gesamtbetrag brutto              1.234,56 €
  darin enthalten 19 % USt           197,11 €
  Nettobetrag                      1.037,45 €
  ```
  Bei gemischten Sätzen steht eine Zeile je Satz da.
- **Summenblock mit Rundungsdifferenz** (nur falls Variante (b) gilt und BT-114 ≠ 0): Die Rechnung baut sich
  vom Netto auf, damit die Zahlen aufgehen:
  ```
  Nettobetrag                          1,03 €
  zzgl. 19 % USt                       0,20 €
  Summe                                1,23 €
  Rundungsdifferenz                   −0,01 €
  Zahlbetrag                           1,22 €
  ```

---

## 7. Workflow und Status

```
Entwurf ──(Finalisieren)──▶ Finalisiert ──(als versendet markieren)──▶ Versendet
   ▲  Vorschau jederzeit                │
   └──────── Storno/Gutschrift erzeugt neuen Entwurf mit Bezug ◀──────┘
```

- **Vorschau:** PDF mit Wasserzeichen „ENTWURF“, wird nicht abgelegt.
- **Finalisieren:**
  1. Validierung (Pflichtfelder, Rechnungsnummer eindeutig je Absendefirma).
  2. Erzeugung PDF/A-3 + XML.
  3. Ablage als `<Ablage>\<Firma>\<Jahr>\<Rechnungsnr>.pdf`.
  4. SHA-256-Hash wird gespeichert.

  Danach ist die Rechnung **schreibgeschützt** (GoBD).
- **Versendet:** manueller Marker mit Datum, sichtbar in der Rechnungsliste (Filter: Entwurf / offen / versendet).
- **Korrekturen** nur über Storno bzw. Gutschrift. Ein Löschen finalisierter Rechnungen ist nicht möglich.

---

## 8. Umsetzungsphasen

| Phase | Inhalt | Ergebnis |
|---|---|---|
| **0 – Technik-Spike** | Minimalrechnung mit ZUGFeRD-csharp + PDFsharp auf Beispiel-Briefbogen; Prüfung mit veraPDF und KoSIT-/Mustang-Validator; Rundungsfälle (9.1) testen; Lizenzen prüfen | Stack bestätigt, Rundungsverfahren entschieden |
| **1 – Kern** | Datenmodell, SQLite, Rechenlogik mit Unit-Tests (alle Steuerfälle, 1000 Stück, Rundung) | getestete Fachlogik |
| **2 – Ausgabe** | XML-Erzeugung EN 16931, PDF-Rendering auf Vorlage, PDF/A-3-Einbettung | valide ZUGFeRD-PDFs |
| **3 – Oberfläche** | Stammdaten (Firmen, Empfänger), Rechnungsmaske, Vorschau, Rechnungsliste mit Status | nutzbares Tool |
| **4 – Vorlagen** | Upload und Prüfung, Layout-Editor mit Live-Vorschau | eigenes Corporate Design je Firma |
| **5 – Storno/Gutschrift** | Rechnungsarten, Bezug auf Ursprungsrechnung | Korrekturfälle abgedeckt |
| **5b – Review-Korrekturen** | Befunde aus dem Review Fachlogik/Sicherheit (Abschnitt 17) | robuste Eingabe, sichere Ablage |
| **6 – Auslieferung** | Self-contained Build, Test auf Terminal Server, Kurzanleitung | einsatzbereit |
| **7 – Feinschliff** | Kundennummer statt Namensabgleich, Admin-PIN für Firmenstammdaten/Layout (Abschnitt 20) | keine Kunden-Dubletten, geschützte Stammdaten |
| **8 – Name und Installer** | Untertitel, Umbenennung ERechnung → Ferdinand überall, Update-Hinweis im Installer (Abschnitt 21) | einheitlicher Name |
| **9 – Erfassung und Druck** | Positionen ein-/ausblenden, Drucken aus Vorschau und Liste, Versanddatum (Abschnitt 22) | bequemere Erfassung, Postversand |
| **10 – Rechnungsliste** | Export als Excel, PDF und Druck über das Menü (Abschnitt 23) | Übergabe an die Buchhaltung |

**Qualitätssicherung:** Jede Testrechnung (alle Steuerfälle) wird automatisiert gegen den KoSIT-Validator
(XRechnung-/EN-16931-Regeln) bzw. Mustang und gegen veraPDF geprüft. Diese Werkzeuge werden nur in
Entwicklung und Test eingesetzt, nicht im Tool selbst.

---

## 9. Entscheidungen

### 9.1 Rundung bei Brutto-Erfassung – entschieden: Variante (b), nach Phase 0 bestätigt (2026-11-21)

Steuer je Gruppe wird aus dem Brutto herausgerechnet. Geht `round(Netto × Satz)` nicht exakt auf (BR-CO-17),
gleicht der **Rundungsbetrag BT-114** die Differenz aus, sodass der Zahlbetrag (BT-115) exakt dem erfassten
Brutto entspricht. Phase 0 bestätigt per Validator, dass dies konform ist; falls nicht, Rückfall auf (a):
BT-112 weicht um 1 Cent ab, Hinweis in der Eingabemaske.

### 9.2 „Gutschrift“ – entschieden: Korrektur/Storno eigener Rechnungen

Kein Self-Billing (Typ 389). Umsetzung als Gutschrift/Credit Note (Typ 381) bzw. Korrekturrechnung (Typ 384)
mit Verweis auf die Ursprungsrechnung (BT-25). Welcher Typ standardmäßig verwendet wird, klärt Phase 0
anhand der Validator-Ergebnisse (Vorschlag: 381 mit positiven Beträgen).

Auf dem PDF steht **nicht** „Gutschrift“, weil das im deutschen Umsatzsteuerrecht Self-Billing bedeutet.
Stattdessen steht dort „Rechnungskorrektur zu Nr. …“ bzw. „Stornorechnung zu Nr. …“. Der XML-Typ bleibt 381.

### 9.3 Bibliothek nach Support-Ende – entschieden: (a), 2026-11-21

- **(a)** ZUGFeRD-csharp 18.0.1 einfrieren und hinter einer eigenen Schnittstelle (`IEInvoiceWriter`) kapseln.
  Validator-Tests sichern das Verhalten ab; bei Normänderungen wird die Bibliothek ausgetauscht.
  *(Empfehlung)*
- **(b)** FactoorSharp lizenzieren (kommerziell, aktiv gepflegt).
- **(c)** XML selbst erzeugen (CII-Teilmenge für max. 3 Positionen ist überschaubar) und nur die
  PDF/A-3-Einbettung per Bibliothek.

---

## 10. Ergebnis Phase 0 (Technik-Spike, 2026-11-21)

Code: `spike/Spike` · Prüfwerkzeug: Mustang-CLI 2.26.0 (EN-16931-Schematron + veraPDF), liegt lokal unter
`tools/validator/` und ist nicht eingecheckt.

| Testfall | PDF/A-3 | EN 16931 | Bemerkung |
|---|---|---|---|
| T1 Rundung 1,22 € (19 %) | konform | gültig, 0 Meldungen | Rundungsbetrag −0,01 € |
| T2 Rundung 0,03 € (19 %) | konform | gültig, 0 Meldungen | Rundungsbetrag −0,01 € |
| T3 gemischt 19/7 %, 1000 Stück, Stunden | konform | gültig, 0 Meldungen | BT-149 = 1000, Menge 25 000 H87 |
| T4 Reverse Charge (AE) | konform | gültig, 0 Meldungen | VATEX-EU-AE + Text |
| T5 innergem. Lieferung (K) | konform | gültig, 0 Meldungen | Lieferanschrift mit Land Pflicht (BR-IC-12) |
| T6 Gutschrift 381 mit Bezug | konform | gültig, 0 Meldungen | BT-25 gesetzt |

**Erkenntnisse**

- **Rundung (9.1):** Der Validator prüft BR-CO-17 **nicht** streng. Auch die naive Variante (Steuer aus
  Brutto, ohne Ausgleich) ist gültig. Sie erzeugt nur eine Rechen-*Warnung* von Mustang (kein EN-16931-
  Fehler), und das bei etwa jeder sechsten Rechnung, auch bei alltäglichen Beträgen wie 312,50 €.
  Variante (b) ist warnungsfrei, druckt in diesen Fällen aber eine USt aus, die 1 Cent höher ist als die
  im Brutto enthaltene (1,22 € enthalten 0,1948 € → gedruckt 0,20 €). Formal ist das eine überhöht
  ausgewiesene Steuer (§ 14c UStG), betragsmäßig unbedeutend → kurz mit Steuerberater abklären.
  Beide Varianten sind im Rechenkern umschaltbar. Die endgültige Wahl hängt am Summenblock-Layout,
  blockiert aber nicht den Start von Phase 1.
  Verfahren (b):
  Verfahren: Netto ermitteln, für das `Netto + round(Netto × Satz) = Brutto` gilt. Gibt es keins, wird
  `Steuer = round(Netto × Satz)` gesetzt und die Differenz über BT-114 ausgeglichen. Im PDF erscheint
  dann eine Zeile „Rundungsdifferenz“.
- **Nettopreise** mit 4 Nachkommastellen (z. B. 10,5044 € je 1000 Stück) sind zulässig.
- **Fehler bei Kleinstpreisen (Testfall für Phase 1):** Bei großen Mengen in einzelnen Stück reicht ein
  Nettopreis mit 4 Nachkommastellen nicht. Beispiel: 12 500 Stk à 0,0279 € brutto → Netto-Positionsbetrag
  293,07 €, aber 0,0234 € × 12 500 = 292,50 €. Das ist eine Abweichung von 0,57 €. Der Validator meldet
  das nicht, empfangende Systeme mit Nachrechnung schon.
  Lösung: Basismenge BT-149 je Position so wählen, dass Preis × Menge / Basis den Positionsbetrag
  reproduziert (z. B. Basis 100/1000), oder mehr Nachkommastellen. Dazu kommt ein Test mit gebrochenen
  kg-Mengen.
- **Gutschrift (9.2):** Typ 381 mit positiven Beträgen und Verweis BT-25 ist gültig → wird Standard.
- **Innergemeinschaftliche Lieferung:** Die Lieferanschrift inkl. Land ist Pflicht. Die Eingabemaske
  übernimmt sie standardmäßig aus der Empfängeradresse.
- **Briefbogen-Overlay:** Das Überlagern mit PDFsharp funktioniert. Die Bibliothek wandelt das Ergebnis
  in PDF/A-3a um. Nur mit einem selbst erzeugten Briefbogen getestet → **mit einem echten Firmen-Briefbogen
  nachtesten**. Es liegt kein echter Briefbogen vor → Test mit Mock-up-Briefbögen unter
  `assets/vorlagen/` (fiktive Firmen). Ghostscript (AGPL-Lizenz!) kommt nur ins Spiel, falls ein echter Briefbogen die
  Umwandlung nicht besteht.
- **Test mit Mock-up-Briefbögen (2026-11-21):** zwei fiktive Firmen (`assets/vorlagen/`, erzeugt mit
  `tools/MockLetterhead`) mit PNG-Logo mit Alphakanal, Transparenz, Farbverlauf und den Schriften Georgia
  und Segoe UI. Erstes Ergebnis: **kein gültiges PDF/A** (ISO 19005-3, 6.2.8: Bild mit `/Interpolate true`).
  Ursache ist ein sehr verbreitetes Merkmal von Bildern in PDFs. Abhilfe: eigene Bereinigung vor der
  PDF/A-Umwandlung (`/Interpolate` entfernen). Danach sind alle 12 Rechnungen (6 Fälle × 2 Briefbögen)
  PDF/A-3a-konform und gültig nach EN 16931, mit 0 Meldungen. Ghostscript ist nicht nötig.
- **Steuerkategorien E, G, O + gemischt S/E (2026-11-21):** alle gültig. Bei O (nicht steuerbar) dürfen
  keine USt-IdNr. erscheinen. Dann verlangt BR-CO-26 eine andere Kennung des Verkäufers →
  **Handelsregisternummer (BT-30)** wird immer mitgeschrieben und ist bei O Pflicht. Die Bibliothek
  schreibt bei O den Satz 0,00; der Validator akzeptiert das.
- **Achtung Validator:** Der Gesamtstatus von Mustang ist auch bei verletztem PDF/A „valid“. Automatische
  Tests müssen `isCompliant=true` aus dem veraPDF-Teil **und** 0 Fehler/Warnungen im XML-Teil prüfen.
- **Abhängigkeit mit Sicherheitslücke:** ZUGFeRD.PDF-csharp zieht `System.Security.Cryptography.Pkcs`
  8.0.1 mit bekannten Sicherheitslücken nach → im Produktivprojekt auf eine aktuelle Version pinnen.
- **Bibliotheksstatus:** ZUGFeRD-csharp beendet den Maintainer-Support am **30.11.2026** und wird danach
  als Legacy geführt. Version 18.0.1 bleibt unter Apache-2.0 nutzbar. Der kommerzielle Nachfolger heißt
  „FactoorSharp“. → Entscheidung 9.3.

---

## 11. Stand Phase 1 (Kern, 2026-11-21)

Solution `ERechnung.slnx` (.NET 10):

| Projekt | Inhalt |
|---|---|
| `src/ERechnung.Core` | Domänenmodell, Einheitenkatalog (UN/ECE), `InvoiceCalculator` (Variante b, Netto-Verteilung, Preisbasis je Position), `InvoiceValidator` (§ 14 UStG + EN-16931-Regeln aus Phase 0), Steuertexte |
| `src/ERechnung.Data` | SQLite + Dapper: Absender (inkl. Briefbogen-BLOB, Layout-JSON), Empfänger, Rechnungen, Positionen; Vorschlagslisten |
| `tests/…Core.Tests` | 61 Tests, u. a. alle Cent-Beträge 0,01–100 € bei 19/7 % gegen Vergleichsrechnung, Mischfälle, Kleinstpreise/Bruchmengen |
| `tests/…Data.Tests` | 31 Tests, u. a. verlustfreie Beträge unter de-DE, Trigger-Sperren gegen direktes SQL, Nummern-Eindeutigkeit |

**Umgesetzte Festlegungen**

- Beträge/Mengen als invarianter TEXT, Datumswerte ISO; `PRAGMA foreign_keys` je Verbindung; **kein WAL**
  (Netzlaufwerk/umgeleitete Profile).
- Rechnungsnummer: im Entwurf optional; eindeutig je Absendefirma unter Nicht-Entwürfen (partieller Index).
- Finalisierte Rechnungen und ihre Positionen sind per Trigger gesperrt; einziger erlaubter Wechsel:
  Finalisiert → Versendet (mit Zeitpunkt).
- Beim Finalisieren wird ein **Snapshot der Absendefirma** gespeichert. Spätere Stammdatenänderungen wirken
  sich nicht auf alte Rechnungen aus.
- Preisbasis je Position: Ausgehend von der natürlichen Basis (1 bzw. 1000) wird in Zehnerpotenzen erhöht,
  bis `round2(Preis₄ × Menge / Basis) = Positionsnetto` gilt; Rückfallebene Basis = Menge.
- Bei „nicht steuerbar“ (O) gilt: keine Mischung mit anderen Kategorien, Handelsregisternummer Pflicht.
- Ausfuhr (G): Das Lieferland muss außerhalb der EU liegen. Innergemeinschaftliche Lieferung (K): anderer EU-Staat.
- Unterschiedliche Befreiungsgründe innerhalb einer Steuergruppe werden in BT-120 mit „; “ zusammengeführt.
- Menge höchstens 999 999 999 (die Rückfallebene der Preisbasis wird damit praktisch nie benötigt).

**Gegen Mustang geprüft (Spike mit Core-Rechenkern, Briefbogen-Mock-up):** 13 Fälle, alle PDF/A-3-konform
und gültig nach EN 16931 mit 0 Fehlern/Warnungen: Rundungsfälle, 19/7 % gemischt, 1000 Stück, alle
Steuerkategorien, Korrektur 381 sowie Kleinstpreise mit erhöhter Basis (12 500 Stk à 0,0279 €,
99 999 Stk à 0,0013 €) und kg-Bruchmengen. Die Nachrechnung aus dem erzeugten XML
(Preis × Menge / Basis) ergibt in allen Positionen exakt den Positionsbetrag.
Nur per Unit-Test abgesichert sind: Prüfregeln (Validator), Datenschicht, Mehrfach-Befreiungsgründe.

**Für Phase 2 vorgemerkt**

- XML-Writer muss Preise mit genau 4 Nachkommastellen ausgeben (der Rechenkern garantiert die
  Reproduzierbarkeit auf dieser Basis).
- PDF/A-Bereinigung (`/Interpolate`) aus dem Spike übernehmen; Validator-Test prüft `isCompliant=true`
  **und** 0 Fehler/Warnungen.
- Bei O keine USt-IdNr. ins XML schreiben; Handelsregister immer als BT-30.
- `System.Security.Cryptography.Pkcs` auf 10.0.15 pinnen (im Spike bereits erledigt; Build bricht sonst wegen Sicherheitswarnung ab).

---

## 12. Stand Phase 2 (Ausgabe, 2026-11-21)

| Projekt | Inhalt |
|---|---|
| `src/ERechnung.Output` | `LayoutConfig` (Blöcke in mm, DIN-5008-Standard, JSON), `InvoicePdfRenderer` (Overlay auf Briefbogen, Zeilenumbruch, Summenblock, Steuerhinweise, Wasserzeichen „ENTWURF“, Überlauferkennung), `PdfASanitizer`, `IEInvoiceWriter` + `ZugferdCsharpWriter`, `InvoiceDocumentGenerator` |
| `src/ERechnung.Application` | `InvoiceWorkflow`: Prüfen, Vorschau (auch ungespeichert), Finalisieren (PDF/A-3 + XML → Ablage `<Ablage>\<Firma>\<Jahr>\<Nr>.pdf`, schreibgeschützt, SHA-256, Snapshot, Sperre), Integritätsprüfung |
| `tests/…Output.Tests` | 22 Tests: XML-Inhalte je Steuerfall, Nachrechnung der Positionen aus dem XML, Überlauf, Umbruch, Bereinigung |
| `tests/…Integration.Tests` | 28 Tests: alle 13 Beispielrechnungen (+2 auf zweitem Briefbogen) gegen **Mustang** (PDF/A **und** XML, 0 Meldungen), Gegenprobe ohne Bereinigung, kompletter Ablauf mit DB und Ablage |

Gesamt: **146 Tests**, alle grün. Integrationstests benötigen Java 17+ und `tools/validator/get-mustang.ps1`.
Erzeugte Beispiel-PDFs: `artifacts/beispiele/` (nicht eingecheckt).

**Befunde**

- **Fehler in ZUGFeRD-csharp 18.0.1:** Bei reinem Leistungszeitraum (ohne Leistungsdatum) fehlt das
  Pflichtelement `ApplicableHeaderTradeDelivery` → Schemafehler. Umgehung: Lieferanschrift (BG-15) wird immer
  geschrieben (abweichende Lieferanschrift, sonst Empfängeradresse). Abgesichert durch Testfall „zeitraum“.
- Summenblock ohne Rundung: Gesamtbetrag → „darin enthalten x % USt“ → Nettobetrag. Mit Rundung: Nettobetrag →
  „zzgl. x % USt“ → Summe → Rundungsdifferenz → Zahlbetrag. Bei Korrekturen heißt die letzte Zeile „Korrekturbetrag“.
- Hinweise zu Steuerbefreiungen (BT-120) werden unter den Summen gedruckt.
- Verwaiste Ablagedateien (Abbruch zwischen Schreiben und Datenbank) werden beim nächsten Finalisieren ersetzt.
  Eine von einer finalisierten Rechnung belegte Datei wird nie überschrieben.
- **Ablagepfad relativ gespeichert** (`Firma/Jahr/Nr.pdf`). Die Ablage kann auf ein anderes Laufwerk/einen
  anderen Server umziehen; die Integritätsprüfung (SHA-256) funktioniert dann weiter. Abgesichert per Test.
- **Rechnungskorrekturen** übernehmen weder Zahlungsbedingungen noch Fälligkeit der Ursprungsrechnung, und das XML
  enthält keine Zahlungsanweisung auf das eigene Konto (Mustang: gültig).
- **Ländercodes** werden gegen ISO 3166 geprüft (Hinweis bei „UK“ → „GB“), statt beim Finalisieren abzustürzen.
- **Mustang-Auswertung verschärft:** Fehler/Warnungen im gesamten Bericht und Gesamtstatus werden geprüft;
  die Gegenprobe (ohne PDF/A-Bereinigung) muss durchfallen.
- Standardlayout: Inhalt 25–190 mm, bündig mit üblichen Fußzeilen.

**Offen für Phase 3 (Oberfläche)**

- WPF-Maske für Stammdaten, Rechnungserfassung mit Live-Berechnung und -Prüfung, Vorschau, Rechnungsliste mit
  Status/Filter, Aktionen Duplizieren/Korrektur/Versendet.
- Konfiguration Datenbank- und Ablagepfad.


---

## 13. Stand Phase 3 (Oberfläche, 2026-11-21)

| Bestandteil | Inhalt |
|---|---|
| `src/ERechnung.App` (WPF, MVVM) | Hauptfenster mit Rechnungsliste (Filter Status/Firma/Suche; Öffnen, Duplizieren, Rechnungskorrektur, Als versendet markieren, Entwurf löschen, PDF öffnen, Integritätsprüfung, Ablage öffnen), Absendefirmen inkl. Briefbogen-Upload, Empfänger-Stamm |
| Rechnungsmaske | 3 Positionsplätze (mehrzeilig), deutsche Zahleneingabe, Live-Berechnung und Live-Prüfung, Vorschläge aus früheren Positionen/Texten, eingebettete PDF-Vorschau (WebView2, entprellt), Rückfrage bei ungespeicherten Änderungen, Finalisieren mit Bestätigung |
| Start | Speicherorte (empfohlen: Netzlaufwerk) per Dialog, `erechnung.settings.json` neben der EXE (Vorgabe für alle) oder pro Benutzer in `%APPDATA%\ERechnung` |
| Sitzungssperre | `erechnung.lock` im Datenordner, exklusiv geöffnet; zeigt, wer gerade arbeitet; wird bei Absturz vom Betriebssystem freigegeben |
| `tests/…App.Tests` | 23 Tests (ViewModels, Sperre, Einstellungen) |
| `tools/DemoData` | legt einen Datenordner mit fiktiven Demodaten an |

Gesamt: **169 Tests**, alle grün. Oberfläche zusätzlich per Bildschirmfoto mit Demodaten geprüft.

**Befunde**

- Die EXE ist derzeit „framework-dependent“ und benötigt die .NET-10-Desktop-Laufzeit. Auf dem Testrechner ist
  nur .NET 8 installiert → **Phase 6: self-contained Veröffentlichung** (Laufzeit wird mitgeliefert,
  keine Installation auf dem Terminal Server nötig).
- WebView2-Daten liegen im lokalen Profil (`%LOCALAPPDATA%\ERechnung\WebView2`), da der Programmordner auf
  Terminal Servern meist schreibgeschützt ist. Fehlt die WebView2-Runtime, bleibt „Vorschau extern öffnen“.

**Offen / Ideen für spätere Phasen**

- Speicherorte aus dem laufenden Programm ändern (derzeit: Einstellungsdatei bzw. Dialog beim Start).
- Phase 4: Layout-Editor (Blockpositionen in mm mit Live-Vorschau), Prüfung hochgeladener Briefbögen auf PDF/A-Tauglichkeit.

**Nachträge Phase 3**

- **Empfänger-Stamm:** Ein verknüpfter Stammsatz wird beim Speichern nur aktualisiert, wenn der Name noch
  übereinstimmt. Wird nach „Duplizieren“ ein anderer Kunde eingetragen, entsteht ein neuer Stammsatz; der
  ursprüngliche bleibt unverändert (Test vorhanden).
- **Netzlaufwerk:** Absendefirma, Briefbogen und Nummernprüfung werden nur bei Änderung geladen, nicht bei jedem
  Tastendruck.
- **Ausprobieren:** `dotnet publish src/ERechnung.App -c Release -r win-x64 --self-contained -o artifacts/app`
  erzeugt einen lauffähigen Ordner (≈ 140 MB, keine .NET-Installation nötig). Demodaten:
  `dotnet run --project tools/DemoData -- <Ordner>`.
- **Terminal Server:** Eine *getrennte* (nicht abgemeldete) RDP-Sitzung hält die Sperre weiter. Kolleginnen
  sehen dann „wird verwendet von …“, bis die Sitzung abgemeldet oder das Programm dort beendet wird.

---

## 14. Stand Phase 4 (Vorlagen und Layout-Editor, 2026-11-22)

Entscheidungen (2026-11-22): **1a** eigene Prüfung in .NET (kein veraPDF/Java im Programm), **2a** untaugliche
Briefbögen werden abgelehnt (kein Ghostscript), **3b** Vorschau wahlweise mit Beispielrechnung (ungünstigster
Fall) oder letzter echter Rechnung der Firma, **4b** Drag & Drop gleich mit umgesetzt.

| Bestandteil | Inhalt |
|---|---|
| `TemplateInspector` (Output) | Prüft Seite 1 des Briefbogens samt Ressourcen (rekursiv durch Grafiken/Muster): nicht eingebettete Schriften, CMYK-Gerätefarben (Operatoren `k`/`K`, `/DeviceCMYK` in Farbräumen, Bildern, Verläufen, Sonderfarben mit CMYK-Ersatz, Transparenzgruppen von Grafiken), LZW in Grafiken/Bildern, Kennwortschutz. Hinweise: mehrere Seiten, nicht A4, gedreht, Links, `/Interpolate`. Bewusst **nicht** geprüft (laut veraPDF unkritisch): Transparenzgruppe der Seite, weiche Masken, Ebenen, Kompression des Seiteninhalts |
| `PdfASanitizer` | entfernt zusätzlich Annotationen (Links) und Seitenaktionen (`/AA`, z. B. JavaScript) |
| `InvoiceWorkflow` | `CheckTemplate`/`SaveTemplate` (Prüfung + Probe-Erzeugung PDF/A-3 mit Beispielrechnung, speichert nur bei Erfolg; scheitert die Probe auch ohne Briefbogen, wird nicht der Briefbogen beschuldigt, sondern auf die Stammdaten verwiesen), `SaveLayout` (mit `LayoutConfig.Validate`), `LatestInvoice`. **Finalisieren** prüft den gespeicherten Briefbogen erneut und bricht bei Fehlern ab (Schutz für ungeprüfte Briefbögen aus Phase 3) |
| Datenschicht | Layout unabhängig vom Briefbogen (`SetLayout`/`GetLayout`), `RemoveTemplate`; neuer Briefbogen behält das Layout |
| Renderer | misst die tatsächlichen Unterkanten aller Blöcke (`BlockExtents`) und meldet Überlappungen (Absenderzeile/Anschrift/Infoblock/Inhalt) sowie Nicht-A4 |
| `LayoutSample` | Beispielrechnung „ungünstigster Fall“: 7-zeilige Auslandsanschrift, alle Kopfangaben, 3 Positionen mit mehrzeiligen Beschreibungen, 19/7 % mit Rundungszeile, lange Zahlungsbedingungen und Freitext |
| Layout-Editor (App) | eigenes Fenster aus „Absendefirmen“: Zahlenfelder (mm), Schrift/-größe, Schalter; Seitenbild mit farbigen Rahmen zum Ziehen (Verschieben, Breite, untere Grenze; Raster 0,5 mm, auf die Seite begrenzt), gestrichelte Linie am Inhaltsende, Prüfliste, „Standard wiederherstellen“; zeigt den Prüfbefund des gespeicherten Briefbogens (auch für Briefbögen aus Phase 3) |
| `PdfRasterizer` (App) | rendert die Vorschau-PDF mit der Windows-eigenen PDF-Engine (`Windows.Data.Pdf`) als Bild – keine Zusatzbibliothek. Dafür Zielplattform `net10.0-windows10.0.19041.0`, mindestens Windows 10 1809 / Server 2019 |

Gesamt: **232 Tests**, alle grün (App 38, Core 65, Data 33, Output 47, Integration 49).

**Gegenprobe der Prüfregeln mit Mustang/veraPDF** (`TemplateCheckTests`, künstliche Briefbögen in
`tests/…Output.Tests/TestTemplates.cs`): Jede Regel ist in beide Richtungen belegt – was die Prüfung ablehnt,
ergibt ungeprüft tatsächlich kein gültiges PDF/A-3; was sie annimmt, ist gültig.

| Briefbogen-Merkmal | Prüfung | veraPDF ohne Prüfung |
|---|---|---|
| CMYK-Fläche (`k`) | abgelehnt | ungültig |
| CMYK-Bild | abgelehnt | ungültig |
| Sonderfarbe (Separation) mit CMYK-Ersatz | abgelehnt | ungültig |
| Schrift nicht eingebettet (Helvetica) | abgelehnt | ungültig |
| LZW in einer Grafik (Formular-XObject) | abgelehnt | ungültig |
| CMYK-Farbverlauf (Shading) | abgelehnt | ungültig |
| CMYK-Transparenzgruppe einer Grafik | abgelehnt | ungültig |
| CMYK-Transparenzgruppe der Seite (typisch PDF/X-4) | angenommen | gültig – wird beim Übernehmen nicht mitkopiert |
| weiche Maske mit CMYK-Gruppe bzw. CMYK-Inhalt | angenommen | gültig – Masken werden nicht gedruckt |
| Ebenen (Optional Content) | angenommen | gültig |
| LZW im Seiteninhalt | angenommen | gültig – PDFsharp kodiert den Seiteninhalt beim Übernehmen neu |
| JavaScript-Aktionen und Links | angenommen | gültig – werden bei der Bereinigung entfernt |
| RGB, Schriften eingebettet; beide Mock-up-Briefbögen | angenommen | gültig |

**Befunde**

- Druckerei-Briefbögen sind häufig in CMYK angelegt. Die erzeugte PDF/A-3 trägt ein sRGB-Farbprofil, daher
  dürfen keine CMYK-Gerätefarben vorkommen. Abhilfe für Nutzer: Briefbogen als PDF/A bzw. mit RGB-Farben und
  eingebetteten Schriften exportieren lassen (steht so in der Fehlermeldung).
- Die Prüfung im Programm ist keine vollständige PDF/A-Validierung. Die Meldung lautet deshalb „keine
  Hindernisse gefunden“, nicht „PDF/A-geprüft“. Bei neuen echten Briefbögen bleibt der Abgleich mit Mustang
  in der Entwicklung sinnvoll.
- `Windows.Data.Pdf` rendert mit der Bildschirmskalierung (z. B. 150 %); für die Anzeige unerheblich.
- Self-contained-Paket mit Layout-Editor: ≈ 165 MB (vorher ≈ 140 MB; Windows-SDK-Projektion).

**Offen / für Phase 6 vormerken**

- Terminal Server läuft mit **Windows Server 2022** (Angabe Nutzer, 2026-11-22) – erfüllt die Mindestversion.
  In Phase 6 bestätigen, dass `Windows.Data.Pdf` dort verfügbar ist (Desktopdarstellung).
  Fällt das Rendern aus, zeigt der Editor eine Meldung; die Zahlenfelder bleiben nutzbar.
- Weiterhin offen aus Phase 3: Speicherorte im laufenden Programm ändern.

---

## 15. Stand Phase 5 (Storno und Rechnungskorrektur, 2026-11-23)

Entscheidungen (2026-11-23): **1a** Storno und Teilkorrektur getrennt, **2b** fester Bezug auf die Ursprungsrechnung,
zusätzlich Korrektur zu Altrechnungen mit freier Nummer, **3a** Betragsgrenze je Steuersatz und Korrekturstand in der
Liste, **4a** vorbelegter Erstattungshinweis.

| Bestandteil | Inhalt |
|---|---|
| Rechnungsliste | Aktionen **Stornieren** (nur finalisierte Rechnung ohne bisherige Korrektur), **Rechnungskorrektur** (solange ein Restbetrag offen ist), **Korrektur Altrechnung…**. Spalte „Art“: „Storno zu RE-…“ / „Korrektur zu RE-…“; Status ergänzt um „storniert“, „teilweise korrigiert“, „vollständig korrigiert“. Korrekturen sind nicht duplizier- und nicht korrigierbar |
| Rechnungsmaske | Häkchen „Rechnungskorrektur / Storno“ entfällt. Bei Korrekturen aus der Liste sind Absendefirma, Nummer und Datum der Ursprungsrechnung gesperrt; beim Storno zusätzlich alle Positionen. Hinweis mit Restbetrag; Betragsgrenze wird live geprüft. Bei Altrechnungs-Korrekturen sind Nummer/Datum frei und Pflicht |
| `CorrectionRules` (Core) | Ein Storno nur ohne vorherige Korrektur und mit unveränderten Positionen. Für Teilkorrekturen gilt je Steuergruppe (Kategorie + Satz): Summe der finalisierten Korrekturen ≤ Brutto der Ursprungsrechnung. Steuersätze, die in der Ursprungsrechnung nicht vorkommen, sind unzulässig. Nach einem Storno ist keine weitere Korrektur möglich. Gleiche Absendefirma. Entwürfe zählen nicht. Die Regeln gelten in der Maske (live) und beim Finalisieren (verbindlich) |
| `CorrectionTexts` (Core) | Bezeichnungen an einer Stelle: „Stornorechnung“/„Storno-Nr.“/„Stornobetrag“, „Rechnungskorrektur“/„Korrektur-Nr.“/„Korrekturbetrag“; Erstattungshinweis „Den Betrag erstatten wir Ihnen auf Ihr Konto bzw. verrechnen ihn mit offenen Rechnungen.“ (nie „Gutschrift“, siehe 9.2) |
| Datenbank, Schema v2 | Spalten `corrected_invoice_id` (Verweis) und `is_cancellation`; Sperr-Trigger um beide erweitert. Migration fügt nur Spalten hinzu, kein Neuaufbau der Tabelle. Korrekturen aus älteren Datenbanken gelten als Altrechnungs-Korrekturen |
| XML | unverändert Typ 381 mit BT-25/26, keine Zahlungsanweisung; Erstattungshinweis als Zahlungsbedingung (BT-20) |
| DemoData | enthält jetzt einen Storno und eine Teilkorrektur |

Gesamt: **262 Tests**, alle grün (App 43, Core 77, Data 41, Output 47, Integration 54). Storno (gemischte Sätze
mit Rundungszeile) und Teilkorrektur sind mit Mustang geprüft: PDF/A-3 und EN 16931 gültig, 0 Meldungen.
Ende-zu-Ende getestet: zweiter Storno-Entwurf scheitert nach dem ersten, manipulierte Storno-Positionen,
Überschreiten des Restbetrags. Die Migration einer v1-Datenbank ist getestet; das Schema ist danach identisch
mit einer neu angelegten Datenbank.

**Festlegungen / Befunde**

- Ein Storno erhält eine **eigene Nummer**. Diese stammt aus demselben Nummernkreis der Absendefirma wie
  Rechnungen (Eindeutigkeit wie bisher).
- Korrekturen übernehmen weder Zahlungsziel noch Freitext der Ursprungsrechnung (z. B. „Vielen Dank für Ihren
  Auftrag“). Der Erstattungshinweis ist änderbar.
- Nachberechnungen (höherer Betrag) werden nicht als Korrektur erfasst, sondern als neue Rechnung mit Bezug im
  Freitext.
- Korrekturen zu Altrechnungen werden nicht gegen Beträge geprüft. Das Programm kennt diese Rechnungen nicht.
- Korrekturen aktualisieren den **Empfänger-Stamm nicht** (Häkchen standardmäßig aus). Sonst würde z. B. ein Storno
  einer alten Rechnung die frühere Anschrift über die aktuelle schreiben (Test vorhanden).
- Negative Mengen oder Preise lehnt der allgemeine Validator ab. Die Betragsgrenze lässt sich daher nicht durch
  negative Korrekturzeilen umgehen.
- Die Datenbank wird beim ersten Start der neuen Version automatisch auf Schema v2 umgestellt.

**Offen**

- „Stornieren“, „Rechnungskorrektur“ und „Korrektur Altrechnung…“ legen den Entwurf sofort an (wie „Duplizieren“).
  Bricht man die Maske ab, bleibt ein Entwurf in der Liste. Er zählt nirgends mit und lässt sich löschen.
- Ein eigener Nummernkreis für Stornos/Korrekturen (z. B. „ST-…“) wird nicht erzwungen.

---

## 16. Anleitungen (2026-11-23)

Die Kurzanleitung aus Phase 6 ist vorgezogen. Entscheidung: zwei Dokumente als Markdown mit PDF-Fassung.

- `docs/anleitung/bedienung.md`: für alle, die Rechnungen schreiben. Überblick, Rechnungsliste, Empfänger,
  Rechnung schreiben (Beispiel), Prüfen/Vorschau/Finalisieren, Steuerfälle mit Beispielen, nach dem Finalisieren,
  Storno und Rechnungskorrektur, häufige Meldungen.
- `docs/anleitung/einrichtung.md`: Voraussetzungen und Installation, Speicherorte (auch für alle Benutzer),
  Sperre und Datensicherung, Absendefirmen, Briefbogen (Prüfregeln), Layout-Editor, technische Hinweise.
- `tools/DocBuild`: erzeugt die PDFs (Markdown → HTML → PDF über Microsoft Edge) nach `artifacts/anleitung/`
  und rendert Beispiel-PDFs als Bild. `tools/DocBuild/screenshots.ps1` erzeugt alle Bildschirmfotos per
  UI-Automation neu (fiktive Demodaten). Anleitung dazu: `docs/anleitung/README.md`.
- Nach Änderungen an der Oberfläche: Bildschirmfotos neu erzeugen und Texte prüfen.

---

## 17. Review Fachlogik und Sicherheit (2026-11-22) → Phase 5b

Vor Phase 6 wurde die Anwendung in vier Teilen geprüft: Rechenlogik/Steuer/XML, Workflow/Datenbank/GoBD, Sicherheit,
Oberfläche/PDF. Nur gelesen; Fälle mit Mustang 2.26 nachgestellt, 300.000 Zufallsrechnungen durchgerechnet.

**Ergebnis:** Der Rechenkern ist fachlich sauber. Es gab keine Verstöße gegen BR-CO-10/13/14/15/16/17 (auch bei
gemischten Sätzen). § 14 Abs. 4 UStG ist abgedeckt, nirgends steht „Gutschrift“. Es gibt keine SQL-Injection
(alles über Dapper-Parameter), kein XML-Parsing (kein XXE) und keine bekannt anfälligen Pakete. Sperr-Trigger,
CHECK-Constraints und Absender-Snapshot schützen finalisierte Rechnungen. Die Schwächen liegen bei Eingabe,
Prüfungen, die erst nach dem Finalisieren greifen, und an den Rändern der Ablage.

Entscheidungen (2026-11-22): **1** A1–A5 und B1–B5 werden als Phase 5b vor Phase 6 umgesetzt, B6–B10 und C nach
Aufwand mitgenommen. **2** Die Lieferanschrift wird im PDF gedruckt, wenn sie abweicht. **3** Eine Überlappung
blockiert das Finalisieren (wie ein Überlauf), die Warnung erscheint live im Editor. **4** Keine Hash-Kette; der
Manipulationsschutz kommt als Betriebskonzept in Phase 6.

Entscheidungen zu Phase 5b (2026-11-22): **A1** Zahlen mit Punkt werden abgelehnt, außer als korrekter
Tausendertrenner („1.234,56“). **A4** Steuerzeichen in Texten werden still bereinigt (Tab → Leerzeichen,
U+000B/U+000C → Zeilenumbruch, übrige entfernen); der Validator prüft zusätzlich. **C1** Rechnungsnummer: A–Z,
a–z, 0–9, `- _ . /` und Leerzeichen, max. 40 Zeichen (gilt nur für Entwürfe). **Umfang:** zwei Commits, erst Muss
(17.1), dann Soll (17.2).

Entscheidungen zum Soll-Teil (2026-11-22): **Hinweise** als eigene, nicht blockierende Liste (`IssueSeverity.Warning`
an `ValidationIssue`), gelb in der Maske und in der Bestätigung vor dem Finalisieren. **B6** abweichende
Lieferanschrift als Zeile unter dem Positionsblock. **Layout-Editor** Überlappung mit der Beispielrechnung gilt als
Fehler, Speichern ist dann nicht möglich. **C3** WAL-Modus wird beim Start automatisch auf DELETE zurückgestellt
(`synchronous=FULL`), mit einmaligem Hinweis.

### 17.1 Muss (Phase 5b)

| # | Befund | Stelle | Maßnahme |
|---|---|---|---|
| A1 | Bei der Zahleneingabe gilt ein Punkt als Tausendertrenner: `9.99` → 999, `7.0` (Steuersatz) → 70 %. Dasselbe im Layout-Editor (mm) | `App/Services/AppServices.cs` `De.TryDecimal`; Layout-Editor-Bindings | Tausenderpunkt nur im Muster `^\d{1,3}(\.\d{3})+(,\d+)?$`, sonst Fehler „Komma als Dezimaltrenner“. Steuersatz außerhalb 0–30 % als Warnung |
| A2 | Eine vorhandene Archiv-PDF ohne Datenbank-Eintrag wird beim Finalisieren überschrieben (z. B. nach Rücksicherung einer älteren Datenbank) | `InvoiceWorkflow.Finalize`, `WriteArchiveFile` | Nie überschreiben: Temp-Datei mit `CreateNew`, `Move` ohne `overwrite`. Eine vorhandene Datei nur bei identischem Hash weiterverwenden, sonst abbrechen mit klarer Meldung |
| A3 | Überlappende Blöcke (z. B. lange Anschrift in den Titel) blockieren das Finalisieren nicht; die Warnung kommt erst nach dem Ablegen. Die Vorschau zeigt weder Überlappung noch Überlauf | `InvoiceDocumentGenerator.CreateFinal`, `InvoiceEditorViewModel.WritePreviewFile` | Überlappung wie Überlauf behandeln (`DocumentGenerationException`). Ergebnis der Vorschau als Prüfmeldung in der Maske anzeigen |
| A4 | Ungültige Eingaben fallen erst beim Finalisieren oder gar nicht auf: USt-IdNr. ohne Länderpräfix (BR-CO-09, Mustang-Fehler); Steuerzeichen (z. B. U+000B aus Word) → Ausnahme in ZUGFeRD-csharp; sehr große Beträge → `OverflowException` bei jedem Tastendruck; Steuersatz mit 3 Nachkommastellen wird im XML auf 2 gerundet (BR-CO-17) | `InvoiceValidator`, `ZugferdWriter`, `InvoiceEditorViewModel.Recalculate`, `MasterDataViewModels` | Validator: USt-IdNr. `^[A-Z]{2}[A-Z0-9]{2,12}$` (normalisiert, auch im Stamm); alle Textfelder mit `XmlConvert.IsXmlChar` prüfen; Obergrenze je Position (Brutto ≤ 999.999.999,99); Steuersatz ≤ 2 Nachkommastellen. `Recalculate`/`Validate` gegen Overflow absichern. `Finalize` bildet alle Fehler der Erzeugung auf `FinalizeResult.Failed` ab |
| A5 | Beim Kundenwechsel bleiben Ansprechpartner und Lieferanschrift des vorigen Kunden stehen. Sie landen auf der neuen Rechnung und über „Im Stamm speichern“ im fremden Stamm | `InvoiceEditorViewModel.OnSelectedRecipientChanged` | Ansprechpartner ersetzen, wenn er dem Standard des alten Stamms entsprach oder leer ist; Lieferanschrift zurücksetzen |
| B1 | Der Bezug einer Korrektur wird nicht gegen das Original geprüft: BT-25/26 kommen aus dem Entwurf, Empfänger und Datum dürfen abweichen; `Kind`, `CorrectedInvoiceId`, `IsCancellation` sind über `UpdateDraft` änderbar | `CorrectionRules`, `InvoiceRepository.UpdateDraft` | BT-25/26 beim Finalisieren aus dem Original erzwingen; Datum ≥ Originaldatum; beim Storno gleicher Empfänger, bei Teilkorrektur Warnung bei abweichendem Namen; die drei Spalten aus der SET-Liste von `UpdateDraft` entfernen |
| B2 | Prüfung (`Check`, Korrekturgrenze) und Sperren (`MarkFinalized`) laufen in getrennten Transaktionen; PDF und Hash stammen aus einem früheren Lesestand | `InvoiceWorkflow.Finalize`, `InvoiceRepository.MarkFinalized` | `BEGIN IMMEDIATE`; in `MarkFinalized` Entwurfsstand (Nummer, Brutto bzw. Prüfsumme der Daten) vergleichen und Korrekturgrenze erneut prüfen |
| B3 | Kein Nachweis, dass die geschriebene Datei dem gespeicherten Hash entspricht (SMB-Abbruch); der allgemeine `catch` löscht die Datei auch bei möglicherweise erfolgtem Commit | `WriteArchiveFile`, `Finalize` | Mit `Flush(true)` schreiben, nach dem `Move` zurücklesen und Hash vergleichen. Nach einem Fehler in `MarkFinalized` Status neu lesen und die Datei nur löschen, wenn die Rechnung noch Entwurf ist |
| B4 | Sitzungssperre: Ein Fehler beim Schreiben der Info-Datei lässt das Handle offen und meldet „gesperrt“. Jeder Ein-/Ausgabefehler (Netzlaufwerk weg) wird als „gesperrt“ gemeldet | `SessionLock.TryAcquire` | Handle im Fehlerfall freigeben; nur Sharing Violation (HResult 32/33) als „belegt“ werten, sonst eigene Meldung; Fehler der Info-Datei ignorieren, Sperre behalten |
| B5 | Der PDF-Pfad aus der Datenbank wird ungeprüft per ShellExecute geöffnet (absolute oder `..`-Pfade) | `InvoiceWorkflow.ResolveArchivePath`, `VerifyArchive`, `MainViewModel.OpenPdf` | Pfad mit `GetFullPath` normalisieren, muss unter `ArchiveRoot` liegen und auf `.pdf` enden, sonst `null` |

### 17.2 Soll (Phase 5b nach Aufwand)

| # | Befund | Maßnahme |
|---|---|---|
| B6 | Die Lieferanschrift steht nur im XML (`ShipTo`), nicht im PDF; bei ihr wird nur das Land geprüft | Abweichende Lieferanschrift im PDF drucken (Entscheidung 2); `ValidateAddress` auch für die Lieferanschrift |
| B7 | Die Vorschau wird nicht bereinigt (Links/JavaScript-Annotationen des Briefbogens aktiv); keine Größengrenze für Briefbögen | `PdfASanitizer` auch in `Preview`; Seitenschlüssel per Whitelist; Briefbogen ≤ 5 MB vor dem Lesen prüfen |
| B8 | Vorschau-PDFs mit Kundendaten bleiben in `%TEMP%\ERechnung` | Beim Start alte `vorschau-*.pdf` löschen; WebView2 und Debounce-Timer beim Schließen freigeben/stoppen |
| B9 | Zahlenspalten können bei Schriftgröße 12 umbrechen und die nächste Zeile überdecken (nur Beschreibung zählt für die Zeilenhöhe) | Zeilenhöhe als Maximum über alle Zellen; Beispielrechnung im Layout-Editor mit großen Beträgen |
| B10 | Schlägt `OpenFile` nach dem Finalisieren fehl, bleibt der Editor mit finalisierter Rechnung offen; Fehler beim Finalisieren erscheinen nur im allgemeinen Dialog | `OpenFile` absichern, Editor immer schließen; Fehler beim Finalisieren mit Bezug zur Rechnung melden |
| C1 | `SafeName` behandelt reservierte Windows-Namen (`NUL`, `CON` …) und Länge nicht; Rechnungsnummer ohne Zeichensatz-/Längengrenze | Reservierte Namen mit `_` versehen; Nummer auf `[A-Za-z0-9._/-]`, max. 40 Zeichen; Kürzel begrenzen |
| C2 | `PdfPathInUse` nur bei vorhandener Datei geprüft; kein UNIQUE-Index auf `pdf_path`, Kürzel der Absendefirma nicht eindeutig | Prüfung immer; UNIQUE-Index `pdf_path COLLATE NOCASE WHERE status<>'Draft'` (Schema v3); eindeutiges Kürzel |
| C3 | Datenbank: Journal-Modus wird beim Start nicht geprüft (WAL auf SMB); neuere Schemaversion wird akzeptiert; keine Sicherung vor Migration | Beim Start `journal_mode` prüfen und auf `DELETE` setzen, `synchronous=FULL`; neuere Version ablehnen; Kopie der DB vor Migration |
| C4 | Eine defekte `settings.json` verhindert den Start | `JsonException` abfangen, verständliche Meldung |
| C5 | BR-CO-25: ohne Fälligkeit und Zahlungsbedingung fehlt BT-9/BT-20 | Standardtext „Zahlbar sofort“ bzw. Erstattungshinweis, wenn beides leer |
| C6 | Gelöschtes Rechnungsdatum wird still durch heute ersetzt; keine Plausibilität (Fälligkeit vor Rechnungsdatum, weit in Vergangenheit/Zukunft) | Leeres Datum als Fehler; Plausibilität als Warnung |
| C7 | Stammdaten: ungespeicherte Änderungen gehen beim Wechsel der Auswahl/Suche ohne Rückfrage verloren | Rückfrage wie in der Rechnungsmaske |
| C8 | `NumberExists` fragt bei jedem Tastendruck die Datenbank ab | Entprellen oder erst beim Verlassen des Feldes |
| C9 | WebView2 nicht eingeschränkt | DevTools/Kontextmenü/Skripte aus, Navigation auf die Vorschaudatei begrenzen, neue Fenster blockieren |
| C10 | `get-mustang.ps1` lädt ohne Prüfsumme | Erwarteten SHA-256 im Skript hinterlegen und vergleichen |

### 17.3 Festlegungen / Befunde ohne Änderung

- Kumulierte Teilkorrekturen können in der USt um 1 Cent über der Ursprungsrechnung liegen (die Grenze gilt auf
  Brutto je Steuergruppe, die Steuer wird je Beleg herausgerechnet). Praktisch unerheblich, bleibt so.
- Der Pflichthinweis bei AE/K (§ 14a UStG) ist änderbar; der VATEX-Code wird immer geschrieben. Bleibt so, der
  Vorschlagstext ist vorbelegt.
- Das PDF zeigt Brutto-Einzelpreise, das XML Netto-Preise mit ggf. Preisbasis (BT-149). Gewolltes Design (Abschnitt 4).
- Korrekturen als Typ 381 mit positiven Beträgen sind EN-16931-konform (Abschnitt 9.2).

### 17.4 Betrieb (in Phase 6 dokumentieren)

Prüfsumme, Schreibschutz und Sperr-Trigger schützen vor Fehlbedienung, nicht vor jemandem mit Schreibrecht auf
das Netzlaufwerk. Für GoBD festhalten:

- NTFS-Rechte: Ablage für Benutzer nur Erstellen/Lesen (kein Ändern/Löschen); Datenordner nur für die Gruppe der
  Programmbenutzer; Programmordner (inkl. `erechnung.settings.json`) nur lesend.
- Versionierte Sicherung auf dem Server (Schattenkopien/Snapshots) von Datenbank und Ablage.
- Server 2022 und WebView2-Runtime aktuell halten (PDF-Engine `Windows.Data.Pdf`).
- Vor jeder Auslieferung `dotnet list package --vulnerable --include-transitive` ausführen.
- Eine Hash-Kette mit externem Kettenkopf wird vorerst nicht gebaut (Entscheidung 4).

### 17.5 Stand Phase 5b – Muss (2026-11-22)

A1–A5 und B1–B5 sind umgesetzt, außerdem aus C1 die Regel für die Rechnungsnummer und aus C2 die immer
ausgeführte Prüfung `PdfPathInUse`. Gesamt **354 Tests**, alle grün (App 67, Core 119, Data 45, Output 49,
Integration 74 mit Mustang).

| # | Umsetzung |
|---|---|
| A1 | `De.TryDecimal` nimmt einen Punkt nur im Tausendermuster an, sonst „Bitte Komma als Dezimaltrenner verwenden (z. B. 9,99).“ Der Layout-Editor bindet die mm-Felder als Text: Fehleingaben bleiben im Feld stehen, erscheinen unter „Prüfung“ und verhindern das Speichern |
| A2 | Die Ablage überschreibt nie: Temp-Datei mit `CreateNew`, `Move` ohne Überschreiben. Eine vorhandene Datei wird nur bei gleichem SHA-256 übernommen, sonst Abbruch mit Hinweis „in der Datenbank nicht bekannt – bitte manuell prüfen“ |
| A3 | `RenderResult.Blocking` (Überlauf, Überlappung) → `CreateFinal` bricht ab. Die Maske zeigt die Layoutprobleme der Vorschau live („… noch nicht finalisierbar“); die Vorschau wird auch ohne WebView2 berechnet. Die Briefbogen-Probe rechnet bei einem blockierten Layout mit dem Standardlayout weiter |
| A4 | `TextCleaner` (Core) bereinigt Texte in Maske und Stammdaten still. Validator: USt-IdNr.-Format (`VatIdFormat`, auch in den Stammdaten und normalisiert im XML), gültige XML-Zeichen in allen Textfeldern, Brutto je Position ≤ 999.999.999,99, Steuersatz ≤ 2 Nachkommastellen, kein `OverflowException` aus `Validate`/`Recalculate`. Jede Ausnahme der Erzeugung wird zur Meldung, bevor eine Datei geschrieben ist |
| A5 | Beim Kundenwechsel wird der Ansprechpartner ersetzt (wenn leer oder gleich dem Standard des alten Stamms) und die Lieferanschrift zurückgesetzt |
| B1 | `CorrectionRules`: BT-25/26 müssen dem Original entsprechen, das Korrekturdatum darf nicht davor liegen, ein Storno geht an denselben Empfänger. `Finalize` übernimmt BT-25/26 aus dem Original. `UpdateDraft` ändert Art und Bezug nicht mehr |
| B2 | `MarkFinalized` läuft mit sofortiger Schreibsperre (`BeginTransaction(deferred: false)`), vergleicht eine Prüfsumme des gerenderten Entwurfs (`InvoiceRepository.Fingerprint`) und prüft die Korrekturgrenze in derselben Transaktion erneut (`FinalizeConflictException`) |
| B3 | Ablage mit `Flush(true)` und Rücklesen des Hashes. Nach einem unklaren Fehler wird die Datei nur gelöscht, wenn die Rechnung sicher noch Entwurf ist |
| B4 | `SessionLock`: nur Sharing Violation (32/33) gilt als „belegt“; andere Fehler (Netzlaufwerk weg) landen in der Meldung „Datenordner nicht erreichbar“. Fehler der Info-Datei heben die Sperre nicht auf |
| B5 | `ResolveArchivePath` liefert nur Pfade unter der Ablage mit Endung `.pdf`, sonst `null` (eigene Meldung in der Liste) |

**Befunde**

- Die ZUGFeRD-Erzeugung ist nicht deterministisch (Zeitstempel/IDs im PDF). Die Übernahme einer vorhandenen Datei
  bei gleichem Hash greift deshalb praktisch nie. Bricht das Programm zwischen Ablegen und Sperren ab, muss die
  Restdatei vor dem nächsten Versuch von Hand entfernt werden (mit den NTFS-Rechten aus 17.4 durch einen Admin).
  Gehört in die Betriebsdoku (Phase 6).
- Hält eine andere Sitzung die Schreibsperre, kann `MarkFinalized` bis zu 30 s warten (Wiederholung von
  Microsoft.Data.Sqlite bis zum Command-Timeout).
- Nicht umgesetzt, weil es in der Maske keine nicht blockierenden Hinweise gibt: Warnung bei Steuersatz außerhalb
  0–30 % und bei Teilkorrektur an einen anderen Empfängernamen. Wird mit 17.2 entschieden.

### 17.6 Stand Phase 5b – Soll (2026-11-22)

B6–B10 und C1–C10 sind umgesetzt, dazu die nicht blockierenden Hinweise. Gesamt **424 Tests**, alle grün
(App 87, Core 145, Data 53, Output 59, Integration 80 mit Mustang). DemoData läuft durch.

| # | Umsetzung |
|---|---|
| Hinweise | `IssueSeverity.Warning`: Steuersatz über 30 %, Fälligkeit vor dem Rechnungsdatum, Rechnungsdatum mehr als 1 Jahr zurück oder mehr als 30 Tage voraus, Teilkorrektur an einen anderen Empfängernamen. Die Maske zeigt sie gelb unter „Hinweise (bitte prüfen)“; Status „Bereit zum Finalisieren – N Hinweis(e) prüfen“; die Bestätigung vor dem Finalisieren listet sie auf |
| B6 | Abweichende Lieferanschrift als Zeile „Lieferanschrift: …“ unter den Positionen (zählt für Überlauf/Überlappung); sie wird vollständig geprüft wie die Rechnungsanschrift |
| B7 | `PdfASanitizer` auch für die Vorschau, Seitenschlüssel per Whitelist; Briefbögen über 5 MB werden abgelehnt |
| B8 | Beim Start werden Vorschaudateien älter als 12 h gelöscht; beim Schließen der Maske Timer stoppen, WebView2 freigeben, Datei löschen |
| B9 | Zeilenhöhe = Maximum über alle Zellen; die Beispielrechnung des Layout-Editors enthält große Beträge und eine Lieferanschrift |
| B10 | Schlägt das Öffnen der PDF fehl, schließt die Maske trotzdem; unerwartete Fehler beim Finalisieren mit Rechnungsnummer |
| C1 | `ArchiveNames.SafeName` (Core, einzige Umsetzung): reservierte Windows-Namen mit `_`, Segmente max. 60 Zeichen; Kürzel der Absendefirma max. 20 Zeichen (`SenderRules`) |
| C2 | Schema v3: UNIQUE-Index auf `pdf_path` (NOCASE, nicht für Entwürfe), Migration bricht bei vorhandenen Dubletten ab; das Kürzel muss (in Ablage-Schreibweise) eindeutig sein |
| C3 | `synchronous=FULL`; WAL wird beim Start auf DELETE zurückgestellt (Hinweis); neuere Datenbankversion → eigene Meldung und Ende; vor einer Migration Kopie `erechnung.db.vN.bak` |
| C4 | Eine defekte Einstellungsdatei wird übersprungen, mit Meldung samt Pfad |
| C5 | Ohne Fälligkeit und Zahlungsbedingung: „Zahlbar sofort ohne Abzug.“ (Korrekturen: Erstattungshinweis) in PDF und XML, die gespeicherte Rechnung bleibt unverändert |
| C6 | Leeres Rechnungsdatum ist ein Fehler |
| C7 | Stammdaten fragen bei ungespeicherten Änderungen (Ja/Nein/Abbrechen) |
| C8 | Nummernprüfung entprellt (700 ms) statt bei jedem Tastendruck |
| C9 | WebView2: keine DevTools, kein Kontextmenü, keine Skripte, keine Downloads, Navigation nur zur Vorschaudatei (PDF-Anzeige ohne Skripte geprüft) |
| C10 | `get-mustang.ps1` prüft den festen SHA-256 (abgeglichen mit der `.sha1` von Maven Central) |
| Layout-Editor | Überlappung mit der Beispielrechnung ist ein Fehler, Speichern nicht möglich; Überlauf bleibt Hinweis |

**Befunde / offen**

- Hinweise erscheinen beim Finalisieren zweimal (Bestätigung und Erfolgsmeldung).
- Bei Schriftgröße 12 mit Standardpositionen läuft die Absenderzeile der Beispielfirma ins Anschriftfeld; so ein
  Layout lässt sich nicht mehr speichern (finalisieren ließ es sich schon nach A3 nicht).
- Neue Rechnungen von Firmen mit reserviertem oder sehr langem Ordnernamen landen in einem anderen Ordner als
  bisher; alte Rechnungen bleiben erreichbar (relativer Pfad).
- Die PDF-Anzeige ohne Skripte nach Updates der WebView2-Runtime erneut prüfen (17.4).
- Anleitung und Bildschirmfotos sind an die geänderte Maske anzupassen (Abschnitt 16).

---

## 18. Release-Action und Installer (2026-11-22)

Vorgezogener Teil von Phase 6. Entscheidungen: **Installation im Benutzerprofil ohne Administratorrechte**, keine
Abfrage der Speicherorte im Installer, Action bei Tag `v*` und manuell.

| Bestandteil | Inhalt |
|---|---|
| `.github/workflows/release.yml` | `windows-latest`: .NET 10, Java 17, Mustang per `get-mustang.ps1` (Prüfsumme), Build und alle Tests in Release, `dotnet publish` self-contained win-x64 mit Version aus dem Tag, Inno Setup (vorinstalliert oder per choco), Installer + `.sha256` als Artefakt; bei Tags zusätzlich GitHub-Release (`--generate-notes`, Vorabversion bei `-…`) |
| `installer/Ferdinand.iss` (bis 0.1.0 `ERechnung.iss`) | Inno Setup 6, `PrivilegesRequired=lowest` → `%LOCALAPPDATA%\Programs\E-Rechnung`, Startmenü des Benutzers, optional Desktop-Symbol, Deutsch, x64, ab Windows 10 1809. Update entfernt alte `*.dll` und überschreibt; `erechnung.settings.json` und alle Daten bleiben |

**Hinweise**

- Bei Installation pro Benutzer ist `erechnung.settings.json` neben der EXE nur für diesen Benutzer wirksam. Eine
  Vorgabe für alle Benutzer des Terminal Servers geht damit nicht über den Programmordner; jeder wählt die
  Speicherorte beim ersten Start (oder ein Admin verteilt `%APPDATA%\ERechnung\settings.json`).
- Auf Terminal Servern mit AppLocker/Software-Einschränkung kann das Ausführen aus `%LOCALAPPDATA%` gesperrt sein –
  vor dem Rollout prüfen (Phase 6).
- Der Installer ist nicht signiert (SmartScreen-Warnung). Eine Authenticode-Signatur bleibt für Phase 6 offen.
- Jeder Benutzer installiert und aktualisiert selbst; die Programmversionen der Benutzer können auseinanderlaufen.
  Die Datenbank lehnt ältere Programme nach einer Schema-Migration ab (17.6, C3).

### 18.1 Release 0.1.0 (2026-11-22)

- **Startbild** (`SplashWindow`) mit Name und Version; schließt vor jedem Dialog beim Start und sonst, sobald das
  Hauptfenster gezeichnet ist (mindestens 1 s, im Vordergrund). Die Version (`AppInfo.Version`, ohne Build-Metadaten)
  steht auch in der Titelleiste. Standardversion für lokale Builds in `Directory.Build.props` (0.1.0); die
  Release-Action setzt sie aus dem Tag.
- **Vorgabe der Speicherorte für alle Benutzer** jetzt zusätzlich unter
  `%ProgramData%\ERechnung\erechnung.settings.json` – nötig, weil bei Installation pro Benutzer jeder seinen eigenen
  Programmordner hat. Reihenfolge: Programmordner → ProgramData → `%APPDATA%`.
- Anleitungen (Bedienung, Einrichtung) und Bildschirmfotos auf den Stand von Phase 5b und Installer gebracht.
- Gesamt **430 Tests**, alle grün.

---

## 19. Name und Oberfläche („Ferdinand“, 2026-11-22)

Entscheidungen (2026-11-22):

- **Name „Ferdinand“** (Anspielung auf FeRD, Herausgeber von ZUGFeRD), Untertitel „E-Rechnungen für die
  Firmengruppe“. Sichtbar: Fenstertitel, Startbild, Startmenü, Installer, `Ferdinand.exe`. Intern unverändert:
  Namespaces `ERechnung.*`, `%APPDATA%\ERechnung`, `%ProgramData%\ERechnung`, `erechnung.db`,
  `erechnung.settings.json`, `%LOCALAPPDATA%\ERechnung` (keine Datenmigration).
- **Installer** mit Wahl „Nur für mich“ (Standard, ohne Admin, `%LOCALAPPDATA%\Programs\Ferdinand`) oder „Für alle
  Benutzer“ (Admin, `C:\Program Files\Ferdinand`); Zielordner in beiden Fällen änderbar. Gleiche AppId wie 0.1.0
  (Update über die alte Installation; alte `ERechnung.exe` und Verknüpfungen „E-Rechnung“ werden entfernt).
- **Menü** Datei / Rechnung / Stammdaten / Hilfe; Hilfe öffnet die mitinstallierten PDF-Anleitungen
  (`<Programmordner>\Hilfe\Ferdinand-*.pdf`, in der Release-Action erzeugt) und „Über“.
- **Rechnungsliste** luftiger, Status als farbiges Etikett, schmale Werkzeugleiste + Kontextmenü statt
  Schaltflächen-Wand; **Stammdaten** (Absendefirmen, Empfänger) als eigene Fenster aus dem Menü, keine Reiter mehr.
- **Einheitlicher heller Stil** für alle Fenster, eigenes Programmsymbol. Kein Fluent-Theme (experimentell), kein
  Dark Mode.

### 19.1 Stand Release 0.2.0 (2026-11-22)

- **Oberfläche**: Menü Datei/Rechnung/Stammdaten/Hilfe mit Tastenkürzeln, Werkzeugleiste, Kontextmenü, luftige
  Liste mit Status-Etiketten und Sortierung, Statusleiste mit offener Summe; Stammdaten als eigene Fenster mit
  Rückfrage beim Schließen; „Über Ferdinand“; „Datei → Speicherorte…“ (pro Benutzer, wirksam nach Neustart – damit
  ist der offene Punkt aus Phase 3 erledigt); einheitlicher Stil (`Themes/Ferdinand.xaml`), Programmsymbol
  `Assets/Ferdinand.ico`.
- **Installer** `installer/Ferdinand.iss`: „Nur für mich“ / „Für alle Benutzer“, Zielordner wählbar, Hilfe-PDFs unter
  `{app}\Hilfe`, Update von 0.1.0 im alten Ordner (alte EXE und Verknüpfungen werden entfernt).
- **Release-Action** erzeugt die Anleitungen per DocBuild (Edge headless) und `Ferdinand-Setup-<Version>.exe`.
- **Bildschirmfotos**: `screenshots.ps1` legt vorhandene Benutzereinstellungen während des Laufs beiseite und stellt
  sie in jedem Fall wieder her; Zeilen der Liste werden notfalls über das DataItem gesucht (nach modalen Fenstern
  liefert die UI-Automation der DataGrid-Zellen nicht immer).
- Gesamt **448 Tests**, alle grün.

---

## 20. Phase 7 – Feinschliff: Kundennummer und Admin-PIN (2026-11-23)

Anlass: Wird in der Rechnungsmaske der Name eines Kunden geändert (z. B. Tippfehler), entstand ein zweiter Kunde –
der Stammsatz wurde nur bei gleichem Namen aktualisiert. Außerdem konnte jeder Benutzer Firmenstammdaten, Briefbogen
und Layout ändern.

Entscheidungen (2026-11-23, Rückfragen 1–10 wie empfohlen):

1. **Ein Nummernkreis** für die ganze Gruppe, rein numerisch ab **10001** (höchste numerische Nummer bis 9 Stellen + 1).
2. **Eigene Nummern** als freier Text (höchstens 20 Zeichen), eindeutig ohne Groß-/Kleinschreibung; Nummern, die
   keine Zahl sind, beeinflussen die automatische Vergabe nicht.
3. **Bestehende Kunden** erhalten bei der Umstellung auf Schema 4 Nummern in der Reihenfolge ihrer Anlage (Id).
4. **Verknüpfung über die Kundennummer** (genauer: den Stammsatz), nicht über den Namen. „Neuer Kunde“ löst die
   Verknüpfung; bei **deutlich** geändertem Namen Rückfrage Ja = umbenennen / Nein = neuer Kunde / Abbrechen.
   „Deutlich“ = nach Vereinheitlichung von Groß-/Kleinschreibung und Leerraum mehr als max(2, Länge/4) Zeichen
   Levenshtein-Abstand (`CustomerNumbers.NameChangedSignificantly`) – ein Tippfehler fragt nicht.
   Festlegung: Eine **unbekannte** Nummer in der Maske bei verknüpftem Kunden wird abgelehnt (Hinweis, Feld springt
   zurück) – umnummeriert wird nur im Empfänger-Stamm. Ohne Verknüpfung ist sie die eigene Nummer des neuen Kunden.
5. Kundennummer **im Infoblock** der PDF („Kundennummer“, nach dem Rechnungsdatum) und als **Käuferkennung BT-46**
   (`BuyerTradeParty/ram:ID`) im XML. Finalisierte Rechnungen bleiben unverändert.
6. **Kein Zusammenführen** vorhandener Dubletten – das überflüssige Doppel wird im Empfänger-Stamm gelöscht.
7. **Admin-PIN** als PBKDF2-Hash (SHA-256, 310 000 Iterationen, 16 Byte Salz, Format
   `pbkdf2-sha256$<Iterationen>$<Salz>$<Hash>`) in der neuen Tabelle `settings` – gilt für alle Benutzer.
8. **Gesperrt** sind Absendefirmen (anlegen/ändern), Briefbogen (hochladen/entfernen) und Layout-Editor. Empfänger-Stamm
   und „Speicherorte“ bleiben frei.
9. Fenster „Absendefirmen“ im gesperrten Zustand nur zum Ansehen mit „Entsperren…“; Entsperrung gilt bis Programmende.
10. Ohne PIN ist nichts gesperrt. „Stammdaten → Admin-PIN…“ setzt/ändert/entfernt (bisherige PIN nötig; leere neue
    PIN = entfernen). Notfall: Datei `pin-reset` bzw. `pin-reset.txt` im Datenordner entfernt die PIN beim Start und
    wird gelöscht. Mindestens 4 Zeichen.

### 20.1 Stand Phase 7 (2026-11-23)

- **Schema 4** (`Schema.MigrateV4`): `recipients.customer_number` mit eindeutigem Index (`COLLATE NOCASE`,
  nur nicht-NULL), Nummerierung der vorhandenen Empfänger, Tabelle `settings(key, value)`. Rechnungen werden nicht
  angefasst (Sperr-Trigger); ihr Empfänger-Stand (JSON) trägt die Kundennummer ab jetzt mit. Vor der Umstellung
  entsteht wie gehabt `erechnung.db.v3.bak`. **Danach lehnt 0.2.0 die Datenbank ab – alle Benutzer müssen
  aktualisieren.**
- **Kundennummer im Stamm**: maßgeblich ist die Spalte, nicht das JSON (`RecipientRepository`). Vergabe in derselben
  Transaktion wie das Einfügen; Verstoß gegen den Index → `CustomerNumberInUseException`. `Update` mit leerer Nummer
  behält die bisherige. Suche im Empfänger-Stamm und in der Rechnungsliste auch nach Kundennummer.
- **Rechnungsmaske**: Feld „Kundennummer“ (bindet beim Verlassen; vorhandene Nummer übernimmt den Kunden),
  Schaltfläche „Neuer Kunde“, Auswahl „Aus Stamm“ zeigt „Nummer Name“ und beim Öffnen eines Entwurfs den verknüpften
  Kunden. Bei Korrekturen zu einer Rechnung dieses Programms sind Auswahl, Nummer und „Neuer Kunde“ gesperrt. Beim
  Öffnen zeigt ein Entwurf die aktuelle Nummer des verknüpften Kunden (Korrekturen: Stand der Ursprungsrechnung);
  ein Entwurf ohne gültige Verknüpfung, dessen Kundennummer im Stamm existiert, wird beim Öffnen mit diesem Kunden
  verknüpft (sonst würde das Speichern die Nummer als vergeben ablehnen). Demodaten verknüpfen die Rechnungen an die
  Kunde AG mit dem Stammsatz.
- **Empfänger-Stamm**: Feld „Kundennummer“ (leer = automatisch), Liste mit Nummer.
- **Admin-PIN**: `AdminLock` (Application) mit `SettingsRepository` (Data); Dialog `PinWindow`; Sperre im
  `SendersViewModel` (Befehle deaktiviert, `TrySave` prüft zusätzlich) und im `LayoutEditorViewModel.TrySave`;
  Hinweisleiste mit „Entsperren…“; Menü „Stammdaten → Admin-PIN…“; Notfall-Datei wird in `App.OnStartup` ausgewertet.
- **Layout-Beispiel** (ungünstigster Fall) enthält eine Kundennummer – der Infoblock ist eine Zeile höher. Layouts,
  die vorher knapp passten, können beim Speichern im Layout-Editor bzw. beim Finalisieren eine Überlappung melden.
- **Bildschirmfoto-Skript**: doppelte BOM entfernt (PowerShell 5.1 brach damit schon beim Kommentarkopf ab); neue
  Bilder `e05-admin-pin.png`, `e06-absendefirmen-gesperrt.png`. Anleitungen: Kundennummer (Bedienung), Kapitel
  „Admin-PIN“ (Einrichtung).
- Gesamt **501 Tests**, alle grün (u. a. Migration v3→v4, Nummernvergabe, BT-46 im XML, Mustang mit Kundennummer in
  allen Beispielrechnungen, Rückfrage/„Neuer Kunde“/Nummernübernahme in der Maske, PIN-Sperre und Notfall-Datei).

**Hinweise / offen**

- Die PIN schützt nur innerhalb von Ferdinand; wer Schreibrechte auf den Datenordner hat, kann die Datenbank direkt
  ändern oder die Notfall-Datei anlegen (in Phase 6 bei den NTFS-Rechten mitdenken).
- Kein Schutz gegen Durchprobieren der PIN (Einzelplatz, kein Sicherheitsversprechen).

---

## 21. Phase 8 – Name und Installer (2026-11-23)

Entscheidungen (2026-11-23, Rückfragen 1–5 wie empfohlen, Nr. 4 zusätzlich mit (c) – „noch nichts ausgerollt“):

1. Phase 7 committet (BOM-Korrektur getrennt), **Version 0.3.0** – noch nicht veröffentlicht; Phase 8 gehört mit dazu.
2. **Untertitel** überall „E-Rechnungen für kleine Firmengruppen“ (Startbild bindet jetzt `AppInfo.Subtitle`, „Über“,
   Installer, README); Anleitungen sprechen von „Ihren Firmen“ statt „der Firmengruppe“. Der fachliche Rahmen in
   PLAN.md/CLAUDE.md bleibt.
3. **Umbenennung ERechnung → Ferdinand** (hebt die Festlegung „intern unverändert“ aus Abschnitt 19 auf):
   - Code: Namespaces, Projekte, Ordner `src/Ferdinand.*`, `tests/Ferdinand.*`, `Ferdinand.slnx`, Testordner.
   - Laufzeit: `%APPDATA%\Ferdinand\settings.json`, `%ProgramData%\Ferdinand\ferdinand.settings.json`,
     `ferdinand.settings.json` im Programmordner, `%TEMP%\Ferdinand`, `%LOCALAPPDATA%\Ferdinand` (WebView2),
     Datenordner: `ferdinand.db`, `ferdinand.lock(.info)`, Sicherungen `ferdinand.db.v<N>.bak`.
   - Übergang (`LegacyNames`): Einstellungen werden je Stufe auch am alten Ort gelesen (neuer Name zuerst);
     Benutzereinstellungen vom alten Ort werden an den neuen kopiert. Beim Start (bei gehaltener Sitzungssperre)
     wird `erechnung.db` samt `-journal`/`-wal`/`-shm` und Sicherungen in `ferdinand.db` umbenannt, sofern es noch
     keine `ferdinand.db` gibt; alte Sperrdateien werden gelöscht, alte Arbeitsordner (%TEMP%, %LOCALAPPDATA%)
     entfernt.
   - Bewusst alt: [InstallDelete] im Installer (entfernt `ERechnung.exe` usw. von 0.1.0), PLAN-Historie, AppId.
   - Eine Version ≤ 0.2.0 findet die umbenannte Datenbank nicht und würde eine neue, leere anlegen – nur relevant,
     wenn nicht alle Benutzer aktualisieren.
4. **Installer**: Bei gefundener Installation (Uninstall-Schlüssel der AppId unter HKCU bzw. HKLM 64 Bit) Seite
   „Update“ mit Modus, Ordner, Version und Aktion je Installation; gibt es nur eine im anderen Modus, wird das als
   zusätzliche Installation ausgewiesen. `DisableDirPage=auto` – Zielordner nur bei Neuinstallation; die Moduswahl
   entfällt bei gefundener Installation (UsePreviousPrivileges). Geprüft mit der vorhandenen 0.1.0-Installation
   „Nur für mich“ (Seite angezeigt, Setup danach abgebrochen). Datenordner zeigt der Installer nicht (Einstellungen
   sind pro Benutzer).

### 21.1 Stand Phase 8 (2026-11-23)

- Umbenennung per `git mv` (Historie bleibt verfolgbar) und Ersetzung nur ganzer Wortanfänge `ERechnung`/`erechnung`
  („Berechnung“, „E-Rechnung“ unberührt).
- `screenshots.ps1` legt auch die alte Benutzereinstellung (`%APPDATA%\ERechnung`) beiseite, sonst erschiene der
  Startdialog nicht mehr.
- Gesamt **507 Tests**, alle grün (neu: Umbenennen der Datenbank mit Journal/Sicherungen, kein Überschreiben einer
  vorhandenen `ferdinand.db`, Einstellungen an alten Orten).

**Hinweise / offen**

- Repository-Ordner und Remote heißen weiter `e-rechnung` – nicht Teil dieser Phase.

---

## 22. Phase 9 – Erfassung und Druck (2026-11-23)

Entscheidungen (2026-11-23, Rückfragen 1–6 wie empfohlen, dazu Versanddatum):

1. **Positionen**: Neue Rechnung zeigt nur Position 1; „+ Weitere Position“ blendet die nächste ein (bis drei).
   Geöffnete Entwürfe zeigen so viele Positionen, wie sie haben. Ein-/Ausblenden allein ist keine Änderung.
2. Position 1 „Leeren“, Position 2/3 „Entfernen“ – folgende Positionen rücken nach (alle Eingaben unverändert, auch
   ungültige), der letzte Platz wird geleert und ausgeblendet.
3. Storno: kein Hinzufügen/Entfernen (Positionen gesperrt).
4. **Drucken aus der Rechnungsmaske**: „Drucken…“ neben „Vorschau extern öffnen“ – Windows-Druckdialog
   (`CoreWebView2.ShowPrintUI(System)`) für die angezeigte Vorschau, mit Aufdruck „ENTWURF“. Eine ausstehende
   Aktualisierung der Vorschau wird vorher ausgeführt.
5. **Drucken finalisierter Rechnungen**: „Drucken“ (Werkzeugleiste, Menü Rechnung, Kontextmenü, Strg+P) öffnet
   `PrintWindow` mit einer Kopie der abgelegten PDF (Vorschauordner) und sofort den Druckdialog. Gedruckt wird nur
   bei unverändertem SHA-256 der Ablagedatei.
6. Kein „Als versendet markieren?“ nach dem Druck.
7. **Versanddatum**: „Als versendet markieren“ fragt das Datum ab (Vorschlag heute, zulässig Tag der
   Finalisierung bis heute). Heute → aktueller Zeitpunkt, früherer Tag → 12 Uhr, nie vor der Finalisierung.
   Nachträgliches Ändern eines gesetzten Versanddatums bleibt ausgeschlossen (Sperr-Trigger, GoBD).

### 22.1 Stand Phase 9 (2026-11-23)

- WebView2-Einrichtung (Profil, Härtung) in `PdfWebView` zusammengefasst (Rechnungsmaske und Druckfenster).
- Live geprüft (Demodaten): Druckdialog aus Maske und Druckfenster öffnet sich, Abbrechen ohne Folgen;
  Versanddatum-Dialog. Der Windows-Dialog zeigt „Diese App unterstützt keine Seitenansicht“ – die Rechnung ist im
  Fenster daneben sichtbar. Ein Ausdruck auf Papier wurde nicht geprüft.
- Gesamt **518 Tests**, alle grün.

---

## 23. Phase 10 – Rechnungsliste exportieren und drucken (2026-11-23)

Entscheidungen (2026-11-23, Rückfragen 1–6 wie empfohlen):

1. Inhalt = aktueller Filter (Status, Firma, Suche) **ohne** die Anzeigegrenze von 500, Reihenfolge = Sortierung der
   Listenansicht (`SortDescriptions` der Standardansicht werden auf alle Zeilen angewandt).
2. **Excel `.xlsx`** mit echten Datums- und Zahlenwerten, fixierter Kopfzeile, Autofilter, Summenzeile mit Formeln.
   Abweichend von der Empfehlung „ClosedXML“ umgesetzt mit dem **Open XML SDK** (`DocumentFormat.OpenXml`, MIT):
   ClosedXML zieht SixLabors.Fonts nach, dessen Lizenz für gewerbliche Nutzung nicht eindeutig ist.
3. Spalten: Nummer, Art, Datum, Firma, Kundennr., Empfänger, Netto, USt, Brutto, Status, Korrektur, Versendet am.
   Netto/USt aus den gespeicherten Positionen (`InvoiceCalculator`), Brutto = gespeicherter Zahlbetrag.
   **Korrekturen/Stornos mit negativen Beträgen** (wie die offene Summe der Statusleiste).
4. PDF (PDFsharp, A4 quer, mehrseitig, Kopf je Seite, „Seite x von y“, Summe); „Drucken…“ nutzt das Druckfenster
   aus Phase 9 mit einer temporären PDF (danach gelöscht).
5. Menü **Datei → Rechnungsliste ▸** Als Excel exportieren… / Als PDF speichern… / Drucken…, keine Schaltflächen.
6. Nach dem Speichern „Datei jetzt öffnen?“.

### 23.1 Stand Phase 10 (2026-11-23)

- `Ferdinand.Output.Lists`: `InvoiceListEntry`/`InvoiceListInfo`, `InvoiceListExcel`, `InvoiceListPdf`.
  `InvoiceSummary` trägt die Kundennummer; `InvoiceRepository.List(limit: -1)` liefert alle.
- Excel-Datei gegen das Open-XML-Schema geprüft (`OpenXmlValidator`, Test); PDF-Liste live im Druckfenster geprüft
  (Spaltenbreiten so gewählt, dass die Demodaten ungekürzt passen; zu lange Texte werden mit „…“ gekürzt).
- „Über Ferdinand“ nennt das Open XML SDK.
- Gesamt **529 Tests**, alle grün.

### 23.2 Release 0.3.0 (2026-11-23)

- Umfang: Phasen 7–10 (Kundennummer und Admin-PIN, Umbenennung auf „Ferdinand“ mit Update-Seite im Installer,
  Positionen ein-/ausblenden, Drucken und Versanddatum, Rechnungsliste als Excel/PDF).
- Vorher lokaler Probelauf des Installers durch den Nutzer (Update von 0.1.0, Druck auf Papier, Excel-Export): ok.
- Tag `v0.3.0` (annotiert), Release-Action erfolgreich (Build, 529 Tests, Installer); Release
  https://github.com/derolli1976/e-rechnung/releases/tag/v0.3.0 mit `Ferdinand-Setup-0.3.0.exe` und `.sha256`.
- **Rollout:** alle Benutzer gleichzeitig aktualisieren – ab 0.3.0 heißt die Datenbank `ferdinand.db` (Schema 4);
  0.2.0 und älter finden bzw. öffnen sie nicht mehr.

---

## 24. Phase 11 – Brutto- oder Nettoeinzelpreise (2026-11-23)

Anlass: Das Werkzeug soll auch für Firmen einsetzbar sein, die mit Nettopreisen arbeiten. Aufwandschätzung vorab:
etwa eine Phase im Umfang von Phase 7/9.

Entscheidungen (2026-11-23, Rückfragen 1–5 wie empfohlen):

1. **Preisart je Absendefirma** (`SenderCompany.PriceMode`, im JSON der Firma als Text, fehlt = brutto) – hinter der
   Admin-PIN. Keine Auswahl je Rechnung.
2. Wechsel der Einstellung ist jederzeit erlaubt. **Jede Rechnung speichert ihre Preisart** (`invoices.price_mode`):
   finalisierte Rechnungen und gespeicherte Entwürfe behalten sie. Festlegung zur Umsetzung:
   - neue Rechnung und **Wechsel der Absendefirma in der Maske** → Preisart der gewählten Firma; waren schon Preise
     eingetragen, erscheint ein Hinweis („… gelten jetzt als netto. Bitte prüfen.“);
   - geöffneter Entwurf mit abweichender Firmeneinstellung → bleibt bei seiner Preisart, Hinweis;
   - **Duplizieren** übernimmt die Preisart der Quelle (Beträge bleiben gleich);
   - **Storno/Korrektur** mit Bezug: Preisart der Ursprungsrechnung, sonst Fehler (`CorrectionRules`); ein Storno
     mit anderer Preisart gilt als „nicht unverändert“. Korrektur zu einer Altrechnung: Preisart der Firma.
   - Vorschläge „frühere Positionen“ nur aus Rechnungen derselben Preisart.
3. **Summenblock netto**: „Nettobetrag – zzgl. x % USt (je Satz) – Gesamtbetrag“ (fett, mit Linie); ohne
   steuerpflichtige Positionen nur der Gesamtbetrag. Gleich in Maske und PDF.
4. **Spalte** „Einzelpreis brutto“ bzw. „Einzelpreis netto“ (bricht in der Spalte zweizeilig um). Hinweis über der
   Tabelle bei Nettopreisen „Einzelpreise und Positionswerte in Euro zzgl. Umsatzsteuer.“ (bisher fest „Alle Beträge
   in Euro inkl. Umsatzsteuer.“). Die Spalte „Gesamt“ zeigt den Positionswert in der Preisart der Rechnung.
5. Eigene Phase 11, **Version 0.4.0** (Schema 5).

Rechenweg netto (`InvoiceCalculator.Calculate(lines, PriceMode.Net)`):

```
Positionsnetto  = round2(Menge × Nettopreis)            (BT-131, = erfasster Positionswert)
Gruppennetto    = Σ Positionsnetto je Kategorie+Satz    (BT-116)
Gruppensteuer   = round2(Gruppennetto × Satz)            (BT-117, BR-CO-17 per Konstruktion)
Zahlbetrag      = Σ Netto + Σ Steuer = BT-112 = BT-115   (kein Rundungsbetrag BT-114)
```

Nettopreis/Basismenge im XML (BT-146/149) wie bisher über `PriceFor`. Die Bruttologik (Abschnitt 4, 9.1) ist
unverändert.

### 24.1 Stand Phase 11 (2026-11-23)

- **Modell**: `PriceMode { Gross, Net }` (JSON als Text), `Invoice.PriceMode`, `SenderCompany.PriceMode`.
  `InvoiceLine.GrossUnitPrice` → `UnitPrice`, `LineCalculation.Gross` → `Amount` (Positionswert in der Preisart),
  `InvoiceCalculation.PriceMode`; `InvoiceCalculator.Calculate(Invoice)` rechnet in der gespeicherten Preisart – alle
  Aufrufer im Code verwenden diese Überladung. Texte zentral in `PriceTexts`.
- **Schema 5** (`Schema.MigrateV5`): `invoices.price_mode TEXT NOT NULL DEFAULT 'Gross' CHECK (… IN ('Gross','Net'))`,
  Sperr-Trigger mit der neuen Spalte neu angelegt. Vorhandene Rechnungen = brutto. Spalte `gross_unit_price` behält
  ihren Namen (enthält den Einzelpreis in der Preisart der Rechnung). `gross_total` = Zahlbetrag (auch netto).
  **Danach lehnt 0.3.0 die Datenbank ab – alle Benutzer gleichzeitig aktualisieren.**
- **Korrekturbetrag**: Der Vergleich je Steuergruppe bleibt „brutto“ (Netto + Steuer der Gruppe); da Korrekturen die
  Preisart der Ursprungsrechnung haben, ist er in beiden Preisarten richtig.
- **Oberfläche**: Absendefirmen – Gruppe „Rechnungen“ mit „Einzelpreise erfassen als“ (gesperrt ohne PIN).
  Rechnungsmaske – Hinweis über den Positionen, „€ brutto/€ netto“ und Tooltip am Preisfeld, Summen je Preisart,
  Hinweise zur Preisart (blockieren nicht).
- **Layout-Beispiel** bleibt brutto mit Rundungszeile (höchster Summenblock).
- **Kopfzeile der Positionstabelle eine Zeile höher**: „Einzelpreis brutto/netto“ bricht in der Spalte (22 mm)
  zweizeilig um – bei allen Rechnungen, auch brutto. Entwürfe, die mit 0.3.0 knapp passten, können jetzt
  „überschreitet den unteren Rand“ melden; ebenso kann ein Layout, das genau auf das alte Layout-Beispiel abgestimmt
  war, im Layout-Editor einen Überlauf melden (vgl. 20.1).
- **Demodaten**: Service GmbH arbeitet mit Nettopreisen (SV-2026-0040 finalisiert, neuer Entwurf SV-2026-0041; den
  Korrekturentwurf zu SV-2026-0040 für Abb. 10 legt erst das Bildschirmfoto-Skript an). Neue Bilder
  `b11-nettopreise.png`, `b12-netto-pdf.png`; alle Bildschirmfotos erneuert.
- **Beispielrechnungen** `netto_*` (gemischte Sätze mit Tsd., Bruchmengen, Kleinstpreis, steuerfrei gemischt,
  Teilkorrektur) – alle mit Mustang geprüft (PDF/A-3 und EN 16931 gültig).
- Anleitungen: Bedienung („Wie gerechnet wird“ mit Brutto/Netto/Wechsel, Korrekturen, Liste, Meldungen; Abbildungen
  neu nummeriert), Einrichtung (Preisart, Hinweis zum Update auf 0.4.0). README mit Lizenzabschnitt.
- **Lizenz**: MIT (`LICENSE`, Inhaber Oliver Stock); der Installer legt sie als `LICENSE.txt` in den Programmordner
  (lokal mit ISCC geprüft). GitHub-Repository bleibt privat (Entscheidung des Nutzers); Beschreibung und Themen dort
  gesetzt, die Lizenz erkennt GitHub aus `LICENSE`.
- `spike/` (nicht in der Solution) an die Umbenennungen angepasst, baut wieder.
- Gesamt **570 Tests**, alle grün (neu u. a.: Nettorechnung mit EN-Regeln im Sweep, Korrekturregeln, Migration v4→v5
  mit Sperre, Preisart bei Duplikat/Korrektur/Altkorrektur, Vorschläge je Preisart, Maske und Absendefirmen, XML).

---

## 25. Phase 12 – Demo-Modus (2026-11-23)

Anlass: Das Werkzeug soll sich ohne Einrichtung und ohne Risiko für echte Daten ausprobieren und vorführen lassen.

Entscheidungen (2026-11-23, Rückfragen 1–8; Nr. 1 abweichend von der Empfehlung):

1. Start **nur per Parameter** `Ferdinand.exe --demo` – keine Startmenü-Verknüpfung im Installer.
2. Daten in `%TEMP%\Ferdinand\Demo-<zufällig>` (Datenbank und Ablage); beim Beenden gelöscht, Reste abgestürzter
   Sitzungen räumt der nächste Demo-Start weg. Echte Einstellungen, Datenordner und Sitzungssperre bleiben unberührt.
3. Inhalt = die bisherigen Demodaten samt Muster-Briefbögen (eingebettet); Datumswerte **relativ zu heute**,
   Rechnungsnummern mit dem aktuellen Jahr.
4. Hinweis: gelbes, festes Band im Hauptfenster, „(Demo)“ im Titel aller Fenster, kurzer Hinweis beim Start.
5. Wasserzeichen „DEMO“ auf **allen** PDFs der Demo (Vorschau, finalisiert, Druck, Rechnungsliste); Excel-Liste mit
   „– DEMO (fiktive Daten)“ im Titel.
6. „Speicherorte…“ gesperrt; keine Admin-PIN voreingestellt; alles andere normal.
7. Demodaten als `DemoSeeder` im ausgelieferten Projekt `Ferdinand.Application` – genutzt von App, `tools/DemoData`
   (Bildschirmfotos) und Tests.
8. Mit Phase 11 zusammen in **0.4.0**.

### 25.1 Stand Phase 12 (2026-11-23)

- `Ferdinand.Application.Demo`: `DemoSeeder` (Firmen, Kunden, Rechnungen, `Template()` aus eingebetteten Ressourcen
  `assets/vorlagen/briefbogen-muster-*.pdf`) und `DemoSession` (Ordner anlegen, `SessionLock` halten, befüllen;
  `Dispose` löscht auch schreibgeschützte Ablagedateien; `CleanupStale` löscht nur Ordner ohne gehaltene Sperre).
- `AppSettings.IsDemo` (`[JsonIgnore]`, wird nie gespeichert). `App.OnStartup` verzweigt bei `--demo` vor dem Laden
  der Einstellungen; `OnExit` beendet die Demo-Sitzung. `DemoTitles` hängt „(Demo)“ an alle Fenstertitel – bei
  gebundenen Titeln (Rechnungsmaske) über eine neue Bindung mit `StringFormat`.
- Wasserzeichen: `RenderRequest.Demo` / `InvoiceDocumentGenerator.Demo` zeichnen „DEMO“ und „Demo-Modus – keine
  gültige Rechnung“ **deckend und unter dem Inhalt** (keine Transparenz → PDF/A-tauglich; Mustang prüft Demo-PDFs
  als gültig). `InvoiceListInfo.Demo` für PDF- und Excel-Liste.
- Demodaten-Änderungen gegenüber Phase 11: Die innergemeinschaftliche Lieferung (RE-…-0102) geht jetzt an den
  Stammkunden „Beispiel Handels GmbH“ (Wien) statt an eine „Kunde AG“ mit österreichischer Anschrift; alle Rechnungen
  sind mit ihrem Stammkunden verknüpft. `Samples.cs` bleibt als feste Testfälle in den Tests.
- `screenshots.ps1`: Nummern mit `$y = (Get-Date).Year`, neues Bild `b13-demo-modus.png` (Demo regulär beendet →
  Ordner gelöscht, geprüft). Anleitungen: Bedienung „Ausprobieren im Demo-Modus“ (Abb. 13), Einrichtung
  „Demo-Modus für Schulung und Vorführung“; README.
- Gesamt **580 Tests**, alle grün (neu: Demodaten in allen Zuständen, Sitzung/Aufräumen, `IsDemo` nicht gespeichert,
  Demo-PDFs mit Mustang, Hauptfenster/Export im Demo-Modus, Wasserzeichen in Renderer und Liste).

### 25.2 Release 0.4.0 (2026-11-23)

- Umfang: Phasen 11 und 12 (Brutto- oder Nettoeinzelpreise je Absendefirma, Demo-Modus), MIT-Lizenz.
- Beim lokalen Probelauf fiel auf: Ein lokal gebauter Installer enthielt die `ferdinand.settings.json` des
  Bildschirmfoto-Skripts (Demodaten-Pfad) und hatte damit Vorrang vor den Benutzereinstellungen. Behoben (Skript räumt
  auf, Installer schließt Einstellungsdateien aus); die Release-Action baut ohnehin auf einem sauberen Rechner.
- Tag `v0.4.0` (annotiert), Release-Action erfolgreich (Build, 580 Tests, Installer); Release
  https://github.com/derolli1976/ferdinand/releases/tag/v0.4.0 mit `Ferdinand-Setup-0.4.0.exe` und `.sha256`.
- **Rollout:** alle Benutzer gleichzeitig aktualisieren – Schema 5; 0.3.0 öffnet die Datenbank danach nicht mehr.


---

## 26. Phase 13 – Name als Akronym (2026-11-24)

Entscheidungen (2026-11-24, Rückfragen 1–4):

1. Schreibweise **FERDInAND** – „**F**akturierung **E**lektronischer **R**echnungen **D**urch **I**ntegrierte
   **A**usgabe **N**ach **D**IN EN 16931“; das kleine „n“ ist kein Anfangsbuchstabe (statt eines zusätzlichen Worts).
2. Langform im Fenster „Über Ferdinand“ (kleine graue Zeile unter dem Untertitel), in der README unter der Überschrift
   und in der Einleitung der Bedienungsanleitung. Startbild und Installer bleiben unverändert.
3. Untertitel bleibt „E-Rechnungen für kleine Firmengruppen“; neu `AppInfo.Acronym`, `AcronymMeaning`, `AcronymLine`.
4. Keine Schemaänderung, kein eigenes Release – kommt mit der nächsten Version.

### 26.1 Stand Phase 13 (2026-11-24)

- `AppInfo` um die Akronym-Konstanten ergänzt; `AboutViewModel.AcronymLine` hält „DIN EN 16931“ mit geschützten
  Leerzeichen zusammen (sonst stand „16931“ allein in der zweiten Zeile).
- Test `AppInfo_AcronymMatchesNameAndInitials`: Akronym = Name (ohne Groß-/Kleinschreibung), Großbuchstaben =
  Anfangsbuchstaben der Langform bis „DIN“.
- Bildschirmfotos erneuert (`e04-ueber.png` zeigt die neue Zeile), Hilfe-PDFs neu gebaut.
- Gesamt **581 Tests**, alle grün.

---

## 27. Phase 6 – Test auf dem Terminal Server (2026-11-24)

- Der Nutzer hat am 2026-11-24 bestätigt: Bereitstellung und Betrieb auf dem Terminal Server (Windows Server 2022)
  funktionieren. Damit sind die Punkte aus Abschnitt 14 („Offen / für Phase 6 vormerken“, u. a. `Windows.Data.Pdf`)
  und die Prüfung der Installation auf dem Server erledigt.
- **Entfällt** (Entscheidung Nutzer, 2026-11-24): Authenticode-Signatur des Installers und die Betriebsdoku nach
  17.4 (NTFS-Rechte, Snapshots). Hinweise in 17.4 und 18 bleiben als Empfehlung für den Betrieb stehen.
- Damit ist **Phase 6 abgeschlossen**.

## 28. Review und Refactoring (2026-11-24)

Die Software ist noch nicht ausgeliefert. Alles, was nur dem Übergang von alten Versionen dient, entfällt. Review von
Code, Tests und Doku durch drei Agenten (nur lesend). Danach vier Phasen:

| Phase | Inhalt |
|---|---|
| **R1 – Altlasten** | Migrationen, alte Namen, Installer-Altlasten, `spike/`, `tools/MockLetterhead` entfernen |
| **R2 – Fehler** | Befunde aus dem Review (Startfehler, leere `catch`, Netzlaufwerk-Performance, Suche, Sortierung …) |
| **R3 – Struktur** | Duplikate zusammenführen, große ViewModels/Repository zerlegen, Testsuite fachlich gliedern |
| **R4 – Doku** | Plan als kompaktes Konzept (`docs/KONZEPT.md`), CLAUDE.md, README, Anleitungen, Kommentare |

Entscheidungen (Nutzer, 2026-11-24): **1** Schemaversion 5 bleibt, die Struktur einer neuen Datenbank bleibt exakt
wie bisher (die Datenbank auf dem Terminal Server läuft weiter); saubere Namen nur im C#-Code. **4** Umbenennen
von Spalten entfällt deshalb (ersetzt durch 1). **2** Eine Datenbank mit
anderer Schemaversion wird mit klarer Meldung abgelehnt. **3** WAL wird nicht mehr zurückgestellt, sondern abgelehnt.
**5** Installer: Altnamen raus, Update-Seite und AppGuid bleiben. **6** `spike/` und `tools/MockLetterhead` löschen, die
Muster-Briefbögen bleiben als feste Ressource. **7** Plan wird `docs/KONZEPT.md`. **8** Tags/Releases v0.1.0–v0.4.0
bleiben, nächste Version 0.5.0, 1.0.0 bei Auslieferung. **9** R3 vollständig. **10** Namespace `Ferdinand.Application`
bleibt. **11** Reihenfolge R1 → R2 → R3 → R4.

### 28.1 Stand R1 (2026-11-24)

- `Schema.Create()` legt das Schema 5 in einem Schritt an (Spaltenreihenfolge, CHECK-Regeln, Indizes und Sperr-Trigger
  wie bisher). `SchemaCompatibilityTests` vergleicht eine neue Datenbank mit der Momentaufnahme `schema-v5.txt` aus einer
  mit 0.4.0 angelegten Datenbank; eine mit 0.4.0 angelegte Demo-Datenbank öffnet und liest der neue Code fehlerfrei.
- `Database.EnsureCreated`: neue Datei → anlegen; Version 5 → öffnen; andere Version oder WAL → `IncompatibleDatabaseException`
  (Meldung, Programmende). Entfallen: Migrationen, Sicherung `*.v<N>.bak`, WAL-Rückstellung, `DatabaseMigrationException`.
- Entfallen: `LegacyNames`, alte Einstellungsorte, `SettingsLocations` (Vorgabedatei jetzt `SettingsStore.FindOverride`),
  `[InstallDelete]` für ERechnung/E-Rechnung, alter Pfad in `screenshots.ps1`, `spike/`, `tools/MockLetterhead`.
- Im Code heißt der Einzelpreis der Position `UnitPrice`; die Spalte `gross_unit_price` wird per Alias gelesen.
- Der Handler für unerwartete Fehler wird jetzt als Erstes beim Start registriert.
- Tests: 572, alle grün (Core 169, Data 68, Output 71, App 161, Integration 103 mit Mustang).

### 28.2 Stand R2 (2026-11-24)

Behoben (jeweils mit Test, außer Programmstart und Explorer-Aufruf):

- **Start:** Jede unerwartete Ausnahme beim Start (auch im Demo-Modus) schließt das Startbild, gibt Sitzungssperre bzw.
  Demodaten frei, meldet „Ferdinand konnte nicht gestartet werden“ und beendet das Programm (vorher lief der Prozess
  unsichtbar weiter und hielt die Sperre).
- **Vorschau:** Fehler beim Erzeugen (z. B. defekter Briefbogen) erscheinen als Prüfmeldung „Vorschau nicht möglich: …“
  und blockieren das Finalisieren, nicht das Speichern; „Vorschau extern öffnen“ ist abgesichert. Der Layout-Editor
  speichert bei gescheiterter Probe mit Hinweis.
- **Netzlaufwerk:** Positionsvorschläge werden in SQL begrenzt (`ROW_NUMBER`); die Rechnungsliste ermittelt den
  Korrekturstand per JOIN statt drei Unterabfragen je Zeile; der Listenexport lädt alle Rechnungen in einem Durchgang
  (`GetMany`); die Suche fragt die Firmennamen nicht mehr bei jedem Tastendruck ab.
- **Suche:** `%`, `_` und `\` im Suchbegriff gelten wörtlich (Rechnungen und Empfänger).
- **Sortierung** nach Zeitpunkten chronologisch (`julianday`), auch über die Sommerzeitumstellung.
- **Ablage:** Nummern, die denselben Dateinamen ergeben („A/1“ und „A_1“, „re-7“ und „RE-7“), meldet die Maske live
  mit klarer Meldung; `SafeName` trennt beim Kürzen keine Surrogatpaare; Meldung bei unbekannter Ablagedatei mit
  Hinweis für den Administrator.
- **Einstellungen** werden atomar gespeichert (Temp-Datei + Move).
- **Preisart-Warnung** verschwindet, sobald keine Preise der alten Preisart mehr stehen oder zurückgewechselt wird.
- **Maske** zeigt die Summenzeilen mit denselben Texten wie das PDF („darin enthalten …“, „Summe“).
- **PDF:** unbekannte Einheit → Schlüssel statt Leerzeichen; Tahoma kursiv simuliert, fehlende Schriften mit
  Ausweichschrift bzw. klarer Meldung.
- `OpenFolder` ohne selbst gebaute Befehlszeile; doppeltes `PRAGMA foreign_keys` entfernt.
- Kein Fehler: Export-Sortierung (sortiert schon nach Werten, jetzt per Test abgesichert).
- Tests: 604, alle grün (Core 170, Data 77, Output 74, App 175, Integration 108 mit Mustang).
- Offen für R3: Korrekturstand wird an zwei Stellen berechnet; Summenzeilen der Maske und des PDFs zusammenführen.
  Bildschirmfotos (Summenzeilen) in R4 erneuern.

### 28.3 Stand R3 (2026-11-24)

Verhaltensneutrale Umstrukturierung; Aussehen und Datenbank unverändert.

- **Kern:**
  - Den Korrekturstand bestimmt eine einzige Regel (`CorrectionRules.StateOf`).
  - `InvoiceRepository` ist aufgeteilt (`InvoiceMapping`, `InvoiceRepository.Suggestions`, `InvoiceSummary`), ebenso
    die Stammdaten-Repositories (`SenderRepository`, `RecipientRepository`).
  - `InvoiceWorkflow.Finalize` ist in die Schritte Prüfen, Erzeugen, Ablegen und Sperren zerlegt; Absendefirma und
    Ursprungsrechnung werden nur einmal geladen.
  - Toter Code ist entfernt.
  - Wasserzeichen, mm-Umrechnung und Standardschrift gibt es nur noch an einer Stelle.
  - SQLite-Fehler werden über Konstanten ausgewertet.
  - DemoSeeder ist gegliedert.
  - Gemeinsame Projekteinstellungen stehen in `Directory.Build.props` bzw. `tests/Directory.Build.props`.
- **Summenblock:** `TotalsBlock` (Core) liefert die Zeilen für PDF und Rechnungsmaske; `RenderResult` trennt
  Hinweise, Überlappungen und Überlauf.
- **Oberfläche:**
  - `InvoiceEditorViewModel` ist in partial-Dateien aufgeteilt (Empfänger, Prüfung, Vorschau), dazu `TotalRows` und
    `PriceEntryModes`.
  - Aus `MainViewModel` sind Listenexport (`MainViewModel.InvoiceList`), `AdminPinFlow` und `InvoiceRow`
    herausgelöst; die Auswahlprädikate sind einheitlich benannt.
  - Absendefirmen und Empfänger teilen sich die Basisklasse `MasterDetailViewModel<T>`.
  - `InputText` ersetzt Hilfsfunktionen, die es dreifach gab.
  - `AppServices.cs` ist aufgeteilt (`IUiService`, `De`).
  - `IsCorrectionText` heißt jetzt `KindTitle`.
  - Sichtprüfung aller Fenster im Demo-Modus: ohne Befund.
- **Tests:**
  - Die Testdateien sind fachlich gegliedert; es gibt keine Phasen-Namen mehr.
  - Neues Projekt `Ferdinand.TestSupport` (Samples, Test-Briefbögen, `RepoPaths`, `TempDirectory`), dazu die
    App-Testbasis `AppTestContext`.
  - 7 Dubletten sind entfernt bzw. zusammengeführt.
  - Tests: 603, alle grün (Core 176, Data 77, Output 73, App 167, Integration 110 mit Mustang).
- **Befund (behoben, eigener Commit):** Neue Kundennummern wurden als MAX+1 vergeben. Nach dem Löschen des Kunden mit der höchsten Nummer
  bekommt der nächste neue Kunde dieselbe Nummer. Ein alter Entwurf des gelöschten Kunden würde beim Öffnen mit dem
  neuen Kunden verknüpft.
  Jetzt merkt sich `settings` (Schlüssel `recipients.highest_customer_number`) die höchste je vergebene numerische
  Nummer; Anlegen, Umnummerieren und Löschen halten sie aktuell. Neue Nummer = Maximum aus diesem Wert und den
  vorhandenen Nummern + 1. Bestehende Datenbanken starten beim bisherigen Maximum. Tests: 605, alle grün.
