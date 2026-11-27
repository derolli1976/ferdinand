# FERDInAND – Bedienungsanleitung

Mit **FERDInAND** schreiben Sie Rechnungen Ihrer Firmen als **E-Rechnung im ZUGFeRD-Format** (Profil EN 16931).
Jede Rechnung ist eine normale PDF-Datei, die Ihre Kunden wie gewohnt lesen und drucken können. In die PDF sind
zusätzlich die Rechnungsdaten in maschinenlesbarer Form (XML) eingebettet. Damit erfüllt die Rechnung die Pflicht
zur E-Rechnung im Geschäftsverkehr. Das Programm rechnet, prüft die Pflichtangaben und legt jede fertige Rechnung
unveränderlich ab. Der Name ist Programm: **FERDInAND** steht für „**F**akturierung **E**lektronischer
**R**echnungen **D**urch **I**ntegrierte **A**usgabe **N**ach **D**IN EN 16931“.

Diese Anleitung richtet sich an alle, die Rechnungen schreiben. Wie das Programm eingerichtet wird (Datenbank und
Speicherorte, Absendefirmen, Briefbogen, Layout), steht in der Anleitung **„FERDInAND – Einrichtung“**. Beide Anleitungen öffnen
Sie auch im Programm über das Menü **Hilfe**.

Alle Firmen, Kunden und Beträge in den Bildern sind erfunden.

[[INHALT]]

## Überblick

### Der Weg einer Rechnung

| Schritt | Status in der Liste | Was passiert |
|---|---|---|
| Erfassen | **Entwurf** | Sie erfassen die Rechnung und speichern sie. Ein Entwurf lässt sich beliebig ändern und auch löschen. |
| Finalisieren | **Finalisiert** | Das Programm erzeugt die E-Rechnung (PDF mit eingebettetem XML) und legt sie schreibgeschützt ab. Danach ist die Rechnung unveränderlich. |
| Versenden | **Versendet** | Sie schicken die PDF selbst an den Kunden, z. B. per E-Mail, und markieren die Rechnung als versendet. |
| Korrigieren | z. B. **Finalisiert** + **storniert** | Fehler in einer finalisierten Rechnung werden nur per Storno oder Rechnungskorrektur behoben. Die Originalrechnung bleibt unverändert. |

### Programmstart

Starten Sie **FERDInAND** über das Startmenü. Während das Programm die Daten öffnet, zeigt es kurz ein Startbild
mit der **Versionsnummer**; sie steht auch in der Titelleiste (z. B. „FERDInAND 0.4.0“) und unter
**Hilfe → Über FERDInAND…**. Geben Sie sie bei Rückfragen bitte mit an. Beim ersten Start fragt das Programm
einmalig nach Datenbank und Speicherorten; das erledigt in der Regel die Einrichtung.

> **Erst einmal ausprobieren?** Mit dem **Demo-Modus** arbeiten Sie gefahrlos mit erfundenen Beispieldaten – siehe
> Kapitel „Ausprobieren im Demo-Modus“.

> **Einzelplatz oder mehrere Personen?** Im **Einzelplatzbetrieb** (Datenordner) arbeitet immer nur eine Person
> gleichzeitig. Ist das Programm schon bei jemand anderem geöffnet, erscheint „Der Datenbestand wird gerade von …
> verwendet“. Bitten Sie die Kollegin oder den Kollegen, das Programm zu schließen, und wählen Sie dann „Ja“ (erneut
> versuchen). Auf dem Terminal Server reicht es nicht, die Sitzung nur zu trennen – das Programm muss beendet bzw. die
> Sitzung abgemeldet werden. Im **Mehrbenutzerbetrieb** (SQL Server) arbeiten mehrere Personen gleichzeitig – siehe
> „Mit mehreren Personen arbeiten“. Welche Betriebsart eingerichtet ist, zeigt die Statusleiste.

## Das Hauptfenster

Nach dem Start sehen Sie oben das **Menü**, darunter die **Werkzeugleiste** mit den häufigsten Aktionen, die
**Filter** und die **Liste aller Rechnungen**, die neuesten oben. Ganz unten steht die **Statusleiste**.

![Rechnungsliste](bilder/b01-rechnungsliste.png)
*Abb. 1: Hauptfenster mit Entwürfen, finalisierten und versendeten Rechnungen, einem Storno und einer Korrektur*{.bild}

### Die Liste

- **Art**: Rechnung, Storno oder Korrektur. Bei Stornos und Korrekturen steht dahinter die Ursprungsrechnung
  („Storno zu RE-2026-0104“).
- **Betrag**: Rechnungsbetrag brutto (Zahlbetrag) – auch bei Rechnungen mit Nettopreisen.
- **Status** als farbiges Etikett: **Entwurf** (grau), **Finalisiert** (blau) oder **Versendet** (grün). Ist eine
  Rechnung storniert oder korrigiert worden, steht daneben ein orangefarbenes Etikett: „storniert“, „teilweise
  korrigiert“ oder „vollständig korrigiert“.
- **Versendet am**: Datum, an dem Sie die Rechnung als versendet markiert haben.
- **Zuletzt bearbeitet**: wer die Rechnung zuletzt geändert hat und wann, z. B. „mmuster, 26.11. 14:32“ (siehe
  „Bearbeitungshistorie und Protokoll“).

Ein Klick auf eine Spaltenüberschrift sortiert die Liste danach, ein zweiter Klick umgekehrt. **Doppelklick** oder
**Eingabetaste** öffnet die markierte Rechnung. Mit der **rechten Maustaste** auf eine Zeile erscheinen alle
Aktionen, die für diese Rechnung möglich sind.

### Spalten anpassen

Welche Spalten die Liste zeigt und in welcher Reihenfolge, stellen Sie selbst ein: **Rechtsklick auf eine
Spaltenüberschrift → Spalten auswählen…** (oder **Rechnung → Spalten auswählen…**). Ein Haken blendet eine Spalte
ein; zum Verschieben auf den Namen der Spalte klicken und **Nach oben**/**Nach unten** wählen. **Standard** stellt die
ursprüngliche Ansicht wieder her.
Zur Auswahl stehen außer den obigen Spalten alle Kopfdaten einer Rechnung: Kundennummer, Leistungsdatum (bzw.
-zeitraum), Fällig am, Bestellnummer, Ihre Referenz, Ansprechpartner, Zahlungsbedingungen, Lieferadresse,
Ursprungsrechnung, Preisart (brutto/netto), Erstellt am und Finalisiert am. **Nummer** und **Status** bleiben immer
sichtbar.

Außerdem können Sie eine Spaltenüberschrift mit der Maus an eine andere Stelle **ziehen** und die **Breite** am
rechten Rand einer Überschrift ändern. FERDInAND merkt sich all das für Sie – im Mehrbenutzerbetrieb an jedem
Arbeitsplatz, an dem Sie sich anmelden. Excel- und PDF-Export der Liste bleiben davon unberührt.

![Spalten auswählen](bilder/b19-spalten.png)
*Abb. 2: Spalten auswählen – hier zusätzlich Kundennummer und Bestellnummer*{.bild}

Die **Statusleiste** zeigt die Anzahl der angezeigten Rechnungen, die Summe der **offenen** Rechnungen (finalisiert,
aber noch nicht versendet; Stornos und Korrekturen sind abgezogen), die Datenbank („Daten: <Datenordner>“ bzw.
„Datenbank: SQL Server …“), die Ablage und die Version.

### Filter und Suche

Mit **Status**, **Firma** und **Empfänger** schränken Sie die Liste ein, z. B. auf alle noch nicht versendeten
Rechnungen eines Kunden. Die Empfänger stehen als „Kundennummer – Name“ in der Auswahl, sortiert nach Name; bei
geöffneter Auswahl springt das Tippen der ersten Buchstaben zum passenden Namen.

Das **Suchfeld** durchsucht alle Angaben einer Rechnung: Rechnungsnummer, Empfänger (Name, Kundennummer, Anschrift),
Lieferadresse, Bestellnummer, Ihre Referenz, Ansprechpartner, Zahlungsbedingungen, Freitext, die Nummer der
Ursprungsrechnung bei Korrekturen sowie Bezeichnung und Beschreibung der Positionen. Groß- und Kleinschreibung spielt
keine Rolle, ein Teil des Wortes genügt.

- **Datum**: `26.11.2026` (oder `26.11.26`) findet Rechnungen mit diesem Rechnungs-, Leistungs- oder
  Fälligkeitsdatum, `26.11.` diesen Tag in jedem Jahr, `11.2026` den ganzen Monat und `2026` das ganze Jahr.
- **Betrag**: `348,75` oder `1.234,50 €` findet Rechnungen mit genau diesem Gesamtbetrag.
- **Mehrere Wörter** müssen alle vorkommen: `Kunde 11.2026 Etiketten` findet Rechnungen an „Kunde …“ aus dem
  November 2026 mit einer Position „Etiketten“.

Das **×** leert die Suche.
Mit **F5** laden Sie die Liste neu; außerdem lädt sie sich selbst neu, sobald Sie aus einem anderen Programm zu
FERDInAND zurückkehren.

### Werkzeugleiste und Menü

Die Werkzeugleiste enthält **Neue Rechnung**, **Öffnen**, **Duplizieren**, **PDF öffnen**, **Drucken**, **Als versendet
markieren**, **Stornieren** und **Rechnungskorrektur**. Alle Aktionen stehen außerdem im Menü:

| Menü | Eintrag | Wirkung |
|---|---|---|
| Datei | Neue Rechnung (Strg+N) | Öffnet eine leere Rechnungsmaske. |
| | Ablage öffnen | Öffnet den Ordner mit allen abgelegten Rechnungen im Explorer. |
| | Datenbank und Speicherorte… | Datenbank (Datenordner oder SQL Server) und Ablage ändern (siehe Anleitung „Einrichtung“). |
| | Protokoll… | Wer hat wann was geändert – für alle Rechnungen, Firmen, Empfänger und Einstellungen, mit Filtern und Excel-Export. |
| | PDF-Ablage (alle Benutzer)… | Nur im Mehrbenutzerbetrieb, für die Einrichtung: PDFs in Datenbank und Datei oder nur in der Datenbank. |
| | Rechnungsliste ▸ Als Excel exportieren… / Als PDF speichern… / Drucken… | Die Rechnungsliste exportieren oder drucken (siehe „Rechnungsliste exportieren und drucken“). |
| | Beenden | Schließt das Programm. |
| Rechnung | Öffnen (Eingabe) | Entwurf bearbeiten bzw. bei finalisierten Rechnungen die PDF anzeigen. |
| | Duplizieren | Legt einen neuen Entwurf als Kopie an – ohne Rechnungsnummer und mit heutigem Datum. Ideal für wiederkehrende Rechnungen. |
| | Stornieren | Storniert eine finalisierte Rechnung vollständig (siehe Kapitel „Storno und Rechnungskorrektur“). |
| | Rechnungskorrektur | Erstattet einen Teil einer finalisierten Rechnung. |
| | Korrektur Altrechnung… | Korrektur zu einer Rechnung, die nicht mit diesem Programm geschrieben wurde. |
| | Als versendet markieren | Vermerkt, dass die Rechnung verschickt wurde – mit Versanddatum (vorgeschlagen: heute). |
| | PDF öffnen | Zeigt die PDF einer finalisierten Rechnung. |
| | Im Explorer zeigen | Zeigt die PDF-Datei im Explorer markiert – zum Ziehen in eine E-Mail. |
| | PDF speichern unter… | Speichert eine Kopie der PDF an einem frei gewählten Ort. |
| | Drucken… (Strg+P) | Druckt die PDF einer finalisierten Rechnung über den Windows-Druckdialog. |
| | Unverändert prüfen | Prüft, ob die PDF noch genau der finalisierten Fassung entspricht. |
| | Entwurf löschen (Entf) | Löscht einen Entwurf. Finalisierte Rechnungen lassen sich nicht löschen. |
| | Aktualisieren (F5) | Lädt die Liste neu. |
| Stammdaten | Absendefirmen… / Empfänger… | Öffnet die Stammdaten in einem eigenen Fenster. Absendefirmen sind ggf. durch die Admin-PIN gesperrt (siehe Anleitung „Einrichtung“). |
| | Admin-PIN… | Nur für die Einrichtung: PIN festlegen, ändern oder entfernen. |
| Hilfe | Bedienungsanleitung (F1) / Einrichtung | Öffnet die Anleitungen als PDF. |
| | Über FERDInAND… | Version, Datenbank und Speicherorte, Haftungsausschluss und verwendete Bibliotheken. |

Aktionen, die für die markierte Rechnung nicht passen, sind ausgegraut – z. B. „Stornieren“ bei einem Entwurf.

## Empfänger verwalten

Häufige Kunden legen Sie einmal unter **Stammdaten → Empfänger…** an und übernehmen sie dann in jede Rechnung.

![Empfänger](bilder/b02-empfaenger.png)
*Abb. 3: Empfänger-Stamm*{.bild}

- **Neuer Empfänger**, Felder ausfüllen, **Speichern** (unten rechts).
- Jeder Kunde hat eine **Kundennummer**. Bleibt das Feld leer, vergibt das Programm beim Speichern die nächste freie
  Nummer (10001, 10002 …). Sie können auch eine eigene Nummer eintragen oder eine vorhandene ändern, z. B. „K-0815“
  (höchstens 20 Zeichen). Jede Nummer gibt es nur einmal; Groß- und Kleinschreibung zählen dabei nicht.
- Die Kundennummer steht auf der Rechnung im Infoblock und in der E-Rechnung als Kennung des Käufers. Die Suche
  findet Kunden über den Namen oder die Kundennummer.
- **Land** als zweistelliger Ländercode: DE, AT, CH, FR … (Großbritannien ist **GB**, nicht UK).
- Die **USt-IdNr.** des Kunden ist Pflicht bei Reverse Charge und bei innergemeinschaftlichen Lieferungen. Sie
  beginnt immer mit dem Länderkürzel (z. B. ATU12345678); Leerzeichen entfernt das Programm beim Speichern.
- Wechseln Sie zu einem anderen Empfänger, ändern Sie die Suche oder schließen Sie das Fenster, ohne gespeichert zu
  haben, fragt das Programm nach: **Ja** speichert, **Nein** verwirft die Änderungen, **Abbrechen** bleibt beim
  bisherigen Empfänger.
- **Löschen** entfernt den Kunden nur aus dem Stamm. Bereits geschriebene Rechnungen behalten ihre Anschrift.

Kunden lassen sich auch direkt in der Rechnungsmaske anlegen: Ist dort „Im Empfänger-Stamm speichern/aktualisieren“
angehakt, wird der Empfänger beim Speichern der Rechnung in den Stamm übernommen bzw. aktualisiert. Welcher Kunde
aktualisiert wird, richtet sich nach der **Kundennummer**, nicht nach dem Namen – ein korrigierter Tippfehler im Namen
legt also keinen zweiten Kunden an (Einzelheiten im nächsten Kapitel).

## Eine Rechnung schreiben

### Das Beispiel

In diesem Kapitel schreiben wir folgende Rechnung der Muster Etiketten GmbH an die Kunde AG. Die Muster Etiketten
GmbH erfasst ihre Preise **brutto**; wie es bei einer Firma mit Nettopreisen aussieht, zeigt der Abschnitt
„Wie gerechnet wird“.

| Pos. | Leistung | Menge | Einzelpreis brutto | USt | Gesamt |
|---|---|---|---|---|---|
| 1 | Etiketten 50 × 30 mm | 25 Tsd. Stk | 12,50 € je 1000 Stück | 19 % | 312,50 € |
| 2 | Fachbuch | 3 Stk | 24,99 € | 7 % | 74,97 € |
| 3 | Montage vor Ort | 2,5 Std | 89,25 € | 19 % | 223,13 € |
| | **Gesamtbetrag** | | | | **610,60 €** |

### Schritt für Schritt

Klicken Sie in der Rechnungsliste auf **Neue Rechnung**. Links erfassen Sie die Rechnung, rechts sehen Sie laufend
die Summen, die offenen Hinweise und eine Vorschau der fertigen Rechnung.

![Rechnungsmaske](bilder/b03-rechnungsmaske.png)
*Abb. 4: Rechnungsmaske mit dem Beispiel – rechts Summen, Prüfstatus und Vorschau*{.bild}

1. **Rechnung**
   - **Absendefirma**: die Firma, die die Rechnung stellt. Danach richten sich Briefbogen, Layout und die
     **Preisart** – ob Sie Einzelpreise brutto oder netto eingeben (siehe „Wie gerechnet wird“).
   - **Rechnungsnummer**: von Ihnen vergeben, z. B. RE-2026-0105. Jede Nummer darf je Absendefirma nur einmal
     vorkommen; das Programm warnt kurz nach der Eingabe, wenn sie schon vergeben ist. Erlaubt sind Buchstaben ohne
     Umlaute, Ziffern, Leerzeichen und `- _ . /`, höchstens 40 Zeichen. Im Entwurf darf die Nummer noch fehlen.
   - **Rechnungsdatum** (Pflicht) und optional **Fällig am**.
2. **Empfänger**
   - Unter **Aus Stamm** den Kunden auswählen – die Anschrift wird übernommen und kann für diese Rechnung noch
     angepasst werden. Alternativ die **Kundennummer** eintippen: Beim Verlassen des Feldes wird der Kunde mit
     dieser Nummer übernommen.
   - Die Rechnung ist mit diesem Kunden **verknüpft**. Beim Speichern werden Änderungen an Name oder Anschrift in
     seinen Stammsatz übernommen (Kundennummer bleibt gleich). Weicht der Name deutlich vom bisherigen ab (mehr als
     ein Tippfehler), fragt das Programm nach: **Ja** benennt den Kunden um, **Nein** legt einen neuen Kunden mit
     eigener Kundennummer an, **Abbrechen** speichert nicht.
   - Für einen **anderen, neuen Kunden** – z. B. nach „Duplizieren“ – zuerst **Neuer Kunde** klicken. Das löst die
     Verknüpfung und leert die Empfängerfelder. Die Kundennummer wird beim Speichern automatisch vergeben; eine eigene
     Nummer können Sie vorher eintragen.
   - Die Nummer eines vorhandenen Kunden ändern Sie unter **Stammdaten → Empfänger…**, nicht in der Rechnungsmaske.
   - **Ansprechpartner** erscheint als „z. Hd.“ im Anschriftfeld. Wählen Sie einen anderen Kunden, wird der
     Ansprechpartner des vorigen Kunden ersetzt und eine Lieferanschrift zurückgesetzt.
   - **Abweichende Lieferanschrift** nur anhaken, wenn die Ware an eine andere Adresse geht. Sie muss vollständig
     sein (Name, Straße, PLZ, Ort, Land) und wird auf der Rechnung unter den Positionen gedruckt
     („Lieferanschrift: …“).
3. **Leistung und Referenzen**
   - **Leistungsdatum** (Tag der Lieferung/Leistung) oder **Leistungszeitraum** (von – bis). Eins von beiden ist Pflicht.
   - **Bestellnr.** und **Referenz** des Kunden, falls vorhanden. Sie erscheinen im Infoblock der Rechnung.
4. **Positionen** (höchstens drei)
   - Zunächst ist nur **Position 1** zu sehen. **+ Weitere Position** blendet die nächste ein (bis drei).
   - **Bezeichnung** und optional eine mehrzeilige **Beschreibung**.
   - Rechts neben der Bezeichnung bietet eine Auswahlliste **frühere Positionen** an. Ein Klick übernimmt
     Bezeichnung, Beschreibung, Einheit, Preis und Steuer. Angeboten werden nur Positionen aus Rechnungen mit
     derselben Preisart – ein Bruttopreis wird nie als Nettopreis übernommen.
   - **Menge**, **Einheit** und **Preis**. Ob der Preis **brutto** (inkl. Umsatzsteuer) oder **netto** (zzgl.
     Umsatzsteuer) gemeint ist, legt die Absendefirma fest. Neben dem Preisfeld steht „€ brutto“ bzw. „€ netto“,
     über den Positionen ein Hinweis wie „Einzelpreise brutto – die Umsatzsteuer ist enthalten.“
   - Bei der Einheit **Tsd. Stk** gilt der Preis **je 1000 Stück**: 25 Tsd. Stk zu 12,50 € ergeben 312,50 €.
   - **Umsatzsteuer**: „Steuerpflichtig“ mit 19 % oder 7 %, oder ein steuerfreier Fall (siehe Kapitel „Steuerfälle“).
   - **Leeren** (Position 1) löscht die Eingaben, **Entfernen** (Position 2 und 3) nimmt die Position heraus – eine
     folgende Position rückt nach.
5. **Zahlungsbedingungen und Freitext**, z. B. „Zahlbar innerhalb von 14 Tagen ohne Abzug.“ Auch hier schlägt das
   Programm zuletzt verwendete Texte vor. Bleiben Zahlungsbedingung **und** Fälligkeitsdatum leer, druckt das
   Programm „Zahlbar sofort ohne Abzug.“ (das verlangt die E-Rechnungs-Norm).
6. **Speichern** – die Rechnung ist jetzt ein Entwurf in der Liste.

Weitere Einheiten: Stk, Std, Tag, kg, m, m², l und pauschal.

> **Zahlen immer mit Komma.** Mengen und Preise geben Sie mit Komma ein (2,5 oder 1.234,56). Ein Punkt ist nur als
> Tausendertrenner erlaubt. Eine Eingabe wie „9.99“ lehnt das Programm ab („Bitte Komma als Dezimaltrenner
> verwenden“), damit daraus nicht versehentlich 999 € werden.

Texte, die Sie aus Word oder E-Mails einfügen, können unsichtbare Steuerzeichen enthalten. Das Programm entfernt sie
beim Übernehmen automatisch.

### Wie gerechnet wird

Jede Absendefirma ist auf **Bruttopreise** oder **Nettopreise** eingestellt (Anleitung „Einrichtung“, Kapitel
„Absendefirmen anlegen“). Die Rechnung merkt sich beim Anlegen, mit welcher Preisart sie erfasst wurde.

#### Bruttopreise (inkl. Umsatzsteuer)

Das Programm rechnet für jeden Steuersatz die enthaltene Umsatzsteuer heraus – so wie im Beispiel oben:

| | Beispiel |
|---|---|
| Gesamtbetrag (Summe aller Positionen) | 610,60 € |
| darin enthalten 19 % USt (aus 535,63 €) | 85,52 € |
| darin enthalten 7 % USt (aus 74,97 €) | 4,90 € |
| Nettobetrag | 520,18 € |

> **Rundungsdifferenz:** Bei manchen Bruttobeträgen geht die Rückrechnung auf den Cent nicht genau auf. Beispiel
> 1,22 € brutto bei 19 %: Netto 1,03 € plus 19 % ergibt 1,23 €. Dann zeigt die Rechnung „Nettobetrag 1,03 €,
> zzgl. 19 % USt 0,20 €, Summe 1,23 €, Rundungsdifferenz −0,01 €, Zahlbetrag 1,22 €“. Der Kunde zahlt immer genau
> den Bruttobetrag, den Sie erfasst haben. Das ist so gewollt und korrekt.

#### Nettopreise (zzgl. Umsatzsteuer)

Die Positionen werden netto addiert, die Umsatzsteuer wird je Steuersatz auf die Nettosumme aufgeschlagen. Eine
Rundungsdifferenz gibt es hier nicht. Beispiel der Muster Service GmbH (Entwurf SV-2026-0041 in den Demodaten):

| Pos. | Leistung | Menge | Einzelpreis netto | USt | Gesamt |
|---|---|---|---|---|---|
| 1 | Etiketten 50 × 30 mm | 25 Tsd. Stk | 10,50 € je 1000 Stück | 19 % | 262,50 € |
| 2 | Fachbuch | 3 Stk | 23,36 € | 7 % | 70,08 € |
| 3 | Montage vor Ort | 2,5 Std | 75,00 € | 19 % | 187,50 € |
| | Nettobetrag | | | | 520,08 € |
| | zzgl. 19 % USt (auf 450,00 €) | | | | 85,50 € |
| | zzgl. 7 % USt (auf 70,08 €) | | | | 4,91 € |
| | **Gesamtbetrag** | | | | **610,49 €** |

![Rechnungsmaske mit Nettopreisen](bilder/b11-nettopreise.png)
*Abb. 5: Rechnungsmaske einer Firma mit Nettopreisen – „€ netto“ am Preisfeld, Summen von netto zum Gesamtbetrag*{.bild}

Auf der fertigen Rechnung heißt die Spalte dann „Einzelpreis netto“, darüber steht „Einzelpreise und Positionswerte
in Euro zzgl. Umsatzsteuer“:

![Rechnung mit Nettopreisen](bilder/b12-netto-pdf.png)
*Abb. 6: Fertige Rechnung mit Nettopreisen*{.bild}

#### Wechsel der Preisart

- Wählen Sie in der Rechnungsmaske eine **andere Absendefirma**, übernimmt die Rechnung deren Preisart. Waren schon
  Preise eingetragen, gelten sie danach in der neuen Preisart – das Programm weist darauf hin („… gelten jetzt als
  netto. Bitte prüfen.“). Die Summen rechts zeigen sofort den neuen Betrag.
- Wird die Einstellung einer Firma später geändert, behalten **finalisierte Rechnungen und gespeicherte Entwürfe**
  ihre Preisart. Ein solcher Entwurf zeigt einen Hinweis; er wird weiter mit seiner bisherigen Preisart berechnet.
  Soll er die neue Preisart verwenden, legen Sie die Rechnung neu an.
- **Duplizieren** übernimmt die Preisart der kopierten Rechnung, damit die Beträge gleich bleiben.
- **Storno und Rechnungskorrektur** verwenden immer die Preisart der Ursprungsrechnung.

## Prüfen, Vorschau und Finalisieren

### Fehler und Hinweise

Oben rechts zeigt die Maske laufend, ob die Rechnung vollständig ist. Es gibt zwei Arten von Meldungen:

- **Fehler (rot)**: Pflichtangaben fehlen oder sind falsch, oder die Rechnung passt nicht auf die Seite. Der Status
  lautet dann z. B. „1 Fehler – noch nicht finalisierbar“. Speichern als Entwurf geht trotzdem jederzeit.
- **Hinweise (gelb, „bitte prüfen“)**: Angaben, die ungewöhnlich, aber erlaubt sind – z. B. ein Steuersatz über 30 %,
  ein Fälligkeitsdatum vor dem Rechnungsdatum, ein Rechnungsdatum mehr als ein Jahr zurück oder mehr als 30 Tage in
  der Zukunft, oder eine Rechnungskorrektur an einen anderen Empfängernamen. Hinweise verhindern das Finalisieren
  nicht; der Status lautet dann „Bereit zum Finalisieren – 1 Hinweis(e) prüfen“.

![Hinweise](bilder/b04-hinweise.png)
*Abb. 7: Entwurf mit einem offenen Fehler – die Rechnungsnummer fehlt noch*{.bild}

Gibt es weder Fehler noch Hinweise, erscheint in Grün **„Bereit zum Finalisieren“**.

### Vorschau

Die Vorschau zeigt die Rechnung so, wie sie gedruckt wird – auf dem Briefbogen der Absendefirma und mit dem
Wasserzeichen „ENTWURF“. Sie aktualisiert sich kurz nach jeder Eingabe. **Drucken…** öffnet den Windows-Druckdialog
für die angezeigte Vorschau (mit dem Aufdruck „ENTWURF“ – ein Entwurf ist noch keine gültige Rechnung).
**Vorschau extern öffnen** zeigt sie im PDF-Programm.

Passt der Inhalt nicht auf die Seite (z. B. bei sehr langen Beschreibungen) oder überdeckt eine lange Anschrift den
Rechnungsinhalt, erscheint das sofort als **Fehler**. Kürzen Sie dann die Texte. Die Rechnung ist immer einseitig.

### Finalisieren

Klicken Sie auf **Finalisieren…** und bestätigen Sie die Rückfrage. Gibt es noch gelbe Hinweise, stehen sie in der
Rückfrage – prüfen Sie sie, bevor Sie mit „Ja“ bestätigen. Das Programm

1. speichert die Rechnung und prüft sie ein letztes Mal,
2. erzeugt die E-Rechnung (PDF/A-3 mit eingebettetem ZUGFeRD-XML),
3. legt sie schreibgeschützt in der Ablage ab, z. B. `Ablage\Etiketten\2026\RE-2026-0105.pdf` – im
   Mehrbenutzerbetrieb zusätzlich bzw. nur in der Datenbank (je nach Einrichtung),
4. sperrt die Rechnung gegen jede Änderung.

> **Finalisieren ist endgültig.** Eine finalisierte Rechnung lässt sich weder ändern noch löschen
> (Grundsätze ordnungsmäßiger Buchführung, GoBD). Fehler korrigieren Sie per Storno oder Rechnungskorrektur.

![Fertige Rechnung](bilder/b05-rechnung-pdf.png)
*Abb. 8: Die fertige Rechnung als PDF – ohne Wasserzeichen, mit eingebettetem XML*{.bild}

## Steuerfälle

Die Steuer wählen Sie **je Position** im Feld **Umsatzsteuer**. Bei allen steuerfreien Fällen erscheint zusätzlich das
Feld **Hinweis (Pflicht)** mit einem vorbelegten Text, der auf der Rechnung gedruckt wird. Sie können ihn anpassen.

| Auswahl | Steuer | Pflichtangaben | Vorbelegter Hinweis |
|---|---|---|---|
| Steuerpflichtig | 19 % oder 7 % | – | – |
| Steuerfrei | 0 % | Befreiungsgrund | Steuerfrei gemäß § 4 UStG |
| Reverse Charge (§ 13b UStG) | 0 % | USt-IdNr. des Kunden | Steuerschuldnerschaft des Leistungsempfängers (§ 13b UStG) |
| Innergemeinschaftliche Lieferung | 0 % | USt-IdNr. des Kunden, Lieferland in einem anderen EU-Staat | Steuerfreie innergemeinschaftliche Lieferung (§ 4 Nr. 1b i. V. m. § 6a UStG) |
| Ausfuhr (Drittland) | 0 % | Lieferland außerhalb der EU | Steuerfreie Ausfuhrlieferung (§ 4 Nr. 1a i. V. m. § 6 UStG) |
| Nicht steuerbar | – | Handelsregisternummer der Absendefirma | Nicht im Inland steuerbare Leistung |

Regeln:

- 19 % und 7 % dürfen in einer Rechnung gemischt werden, ebenso steuerpflichtige und steuerfreie Positionen.
- „Nicht steuerbar“ lässt sich mit keiner anderen Auswahl in derselben Rechnung kombinieren.
- Welcher Fall zutrifft, entscheidet die Buchhaltung bzw. die Steuerberatung – das Programm prüft nur die
  formalen Pflichtangaben.

### Beispiel: Reverse Charge

Die Muster Service GmbH berechnet einer deutschen Baufirma eine Bauleistung für pauschal 1.500,00 €.
Wählen Sie bei der Position **Reverse Charge (§ 13b UStG)** und tragen Sie beim Empfänger dessen **USt-IdNr.** ein.
Die Rechnung weist keine Umsatzsteuer aus und trägt den Hinweis „Steuerschuldnerschaft des Leistungsempfängers“
(siehe Abb. 7).

### Beispiel: Innergemeinschaftliche Lieferung

10 Tsd. Etiketten zu 9,90 € gehen an einen Kunden in Österreich. Beim Empfänger stehen Land **AT** und die
österreichische USt-IdNr. (z. B. ATU12345678). Wählen Sie **Innergemeinschaftliche Lieferung**. Als Lieferland gilt
die Anschrift des Empfängers; geht die Ware woandershin, haken Sie **Abweichende Lieferanschrift** an. Auch die
Absendefirma braucht dafür eine USt-IdNr. – das ist in der Einrichtung hinterlegt.

## Rechnungsliste exportieren und drucken

Unter **Datei → Rechnungsliste** lässt sich die Liste weitergeben, z. B. an die Buchhaltung:

- **Als Excel exportieren…** speichert eine Excel-Datei (`.xlsx`). Datum und Beträge sind echte Werte – in Excel lässt
  sich damit rechnen, sortieren und filtern. Die Kopfzeile ist fixiert und hat einen Filter, darunter steht eine
  Summenzeile.
- **Als PDF speichern…** speichert die Liste als PDF (A4 quer, bei Bedarf mehrseitig, mit Seitenzahlen und Summe).
- **Drucken…** zeigt diese PDF und öffnet den Windows-Druckdialog.

Was in der Liste steht, bestimmen **Status**, **Firma**, **Empfänger** und **Suche** – genau wie in der Rechnungsliste, aber ohne
Begrenzung der Anzahl. Die Reihenfolge entspricht der Sortierung der Liste (Klick auf einen Spaltenkopf). Spalten:
Nummer, Art, Datum, Firma, Kundennummer, Empfänger, **Netto**, **USt**, **Brutto**, Status, Korrektur und Versanddatum.
**Korrekturen und Stornos stehen mit negativem Betrag** in der Liste, damit die Summe stimmt. Nach dem Speichern
fragt FERDInAND, ob die Datei gleich geöffnet werden soll.

Netto und USt werden aus den Positionen berechnet. **Brutto** ist immer der Zahlbetrag – bei Rechnungen mit
Nettopreisen also Netto + USt. Bei Rechnungen mit Bruttopreisen und Rundungsdifferenz (siehe „Wie gerechnet wird“)
weicht Netto + USt um wenige Cent vom Brutto ab.

## Nach dem Finalisieren

- **Versenden**: **Rechnung → Im Explorer zeigen** öffnet den Ordner mit der markierten PDF – von dort ziehen Sie
  sie in die E-Mail. Alternativ speichert **PDF speichern unter…** eine Kopie an einem beliebigen Ort. Es wird **nur
  die PDF** verschickt – die XML-Daten stecken darin.
- **PDF öffnen** und **Drucken** (Strg+P): Für den Postversand die finalisierte Rechnung drucken. FERDInAND zeigt sie
  in einem eigenen Fenster und öffnet den Windows-Druckdialog; **Drucken…** im Fenster druckt erneut. Geöffnet und
  gedruckt wird nur eine **unveränderte** PDF (wie bei „Unverändert prüfen“).
- **Als versendet markieren**: Fragt nach dem **Versanddatum** – vorgeschlagen ist heute; wurde die Rechnung schon
  früher verschickt und nur das Markieren vergessen, wählen Sie den richtigen Tag (frühestens der Tag der
  Finalisierung). Danach steht in der Liste „Versendet“ mit diesem Datum. So sehen Sie jederzeit, welche
  Rechnungen noch nicht verschickt sind (Filter „Finalisiert (nicht versendet)“). Das Versanddatum lässt sich danach
  nicht mehr ändern.
- **Duplizieren**: Für wiederkehrende Rechnungen die letzte Rechnung duplizieren, neue Nummer und Leistungsdatum
  eintragen, finalisieren.
- **Rechnung → Unverändert prüfen**: Prüft per digitalem Fingerabdruck (SHA-256), ob die PDF noch genau die
  finalisierte ist. Meldet das Programm eine Abweichung, wurde die Datei verändert oder gelöscht – bitte die
  Einrichtung informieren. Im Mehrbenutzerbetrieb lässt sich eine fehlende oder veränderte Datei aus der Datenbank
  wiederherstellen (siehe „Mit mehreren Personen arbeiten“).

## Storno und Rechnungskorrektur

Eine finalisierte Rechnung wird nie geändert. Stattdessen schreiben Sie einen Korrekturbeleg, der sich auf die
Ursprungsrechnung bezieht:

| Situation | Aktion in der Liste | Ergebnis |
|---|---|---|
| Die ganze Rechnung war falsch (falscher Kunde, doppelt gestellt …) | **Stornieren** | Stornorechnung über den vollen Betrag. Danach ggf. eine neue, richtige Rechnung schreiben. |
| Ein Teil wird erstattet (Reklamation, Preisnachlass, geringere Menge) | **Rechnungskorrektur** | Rechnungskorrektur über den erstatteten Teil. |
| Die Rechnung stammt aus dem alten Programm | **Korrektur Altrechnung…** | Rechnungskorrektur mit von Hand eingetragenem Bezug. |
| Es soll **mehr** berechnet werden | **Neue Rechnung** | Normale neue Rechnung, im Freitext z. B. „Nachberechnung zu Rechnung RE-2026-0101“. |

Stornos und Korrekturen bekommen eine **eigene Nummer** (z. B. ST-2026-0001 bzw. KO-2026-0001) und werden wie eine
Rechnung finalisiert und versendet. Die Beträge stehen positiv auf dem Beleg; die Überschrift macht klar, dass es sich
um eine Erstattung handelt. Der Begriff „Gutschrift“ wird bewusst nicht verwendet – er bedeutet im Steuerrecht etwas
anderes (Abrechnung durch den Kunden).

Vorbelegt ist der Hinweis „Den Betrag erstatten wir Ihnen auf Ihr Konto bzw. verrechnen ihn mit offenen Rechnungen.“
Sie können ihn ändern. Zahlungsziel und Freitext der Ursprungsrechnung werden nicht übernommen.

### Stornieren

1. Rechnung in der Liste markieren, **Stornieren**, Rückfrage bestätigen.
2. Es öffnet sich der Entwurf einer **Stornorechnung** mit allen Positionen der Ursprungsrechnung. Positionen,
   Absendefirma und Bezug sind gesperrt.
3. Eigene **Rechnungsnummer** eintragen, ggf. den Hinweistext anpassen, **Finalisieren…**.

Ein Storno geht immer an **denselben Empfänger** wie die Ursprungsrechnung (Name, Anschrift, USt-IdNr.). Hat sich
die Anschrift des Kunden inzwischen geändert, bleibt im Storno trotzdem die alte. Das Datum eines Stornos oder einer
Korrektur darf nicht vor dem Datum der Ursprungsrechnung liegen.

![Storno](bilder/b06-storno.png)
*Abb. 9: Entwurf einer Stornorechnung (hier zu Rechnung RE-2026-0102) – Positionen und Bezug sind gesperrt*{.bild}

![Storno als PDF](bilder/b09-storno-pdf.png)
*Abb. 10: Die fertige Stornorechnung*{.bild}

In der Liste steht die Ursprungsrechnung danach als **storniert**. Weitere Korrekturen sind nicht mehr möglich.

### Rechnungskorrektur (teilweise Erstattung)

Beispiel: Der Kunde reklamiert 2 Tsd. der 25 Tsd. Etiketten aus Rechnung RE-2026-0101.

1. Rechnung RE-2026-0101 markieren, **Rechnungskorrektur**, Rückfrage bestätigen.
2. Der Entwurf enthält zunächst alle Positionen. Oben steht, welcher Betrag noch korrigiert werden kann.
3. Positionen auf das anpassen, was erstattet wird: Etiketten auf **2** Tsd. Stk ändern, Beschreibung z. B.
   „Reklamation: 2 Tsd. fehlerhaft gedruckt“, die übrigen Positionen mit **Entfernen** herausnehmen.
4. Nummer eintragen, **Finalisieren…**. Der Korrekturbetrag ist 25,00 €.

![Rechnungskorrektur](bilder/b07-teilkorrektur.png)
*Abb. 11: Entwurf einer Rechnungskorrektur (hier zu Rechnung SV-2026-0040) mit Anzeige des noch nicht korrigierten Betrags*{.bild}

![Korrektur als PDF](bilder/b10-korrektur-pdf.png)
*Abb. 12: Die fertige Rechnungskorrektur*{.bild}

Das Programm achtet darauf, dass nicht mehr erstattet wird, als berechnet wurde:

- Je Steuersatz darf die Summe aller Korrekturen den Betrag der Ursprungsrechnung nicht übersteigen.
- Es sind nur Steuersätze erlaubt, die auch in der Ursprungsrechnung vorkommen.
- Preise gelten in der Preisart der Ursprungsrechnung (brutto oder netto) – auch wenn die Firma inzwischen anders
  eingestellt ist. Verglichen wird je Steuersatz der Betrag einschließlich Umsatzsteuer.
- Nach einer Teilkorrektur ist kein Storno mehr möglich – den Rest gleichen Sie mit einer weiteren
  Rechnungskorrektur aus.

In der Liste steht die Ursprungsrechnung als **teilweise korrigiert** bzw. **vollständig korrigiert**.

### Korrektur zu einer Altrechnung

Für Rechnungen aus dem bisherigen Programm gibt es keine Ursprungsrechnung im System. Mit **Rechnung → Korrektur Altrechnung…**
öffnet sich eine leere Rechnungskorrektur. Tragen Sie **Zu Rechnung Nr.** und das Datum der Altrechnung, den
Empfänger und die zu erstattenden Positionen von Hand ein. Eine Betragsprüfung findet hier nicht statt – bitte
sorgfältig mit der Altrechnung abgleichen.

![Altrechnung](bilder/b08-altrechnung.png)
*Abb. 13: Leere Korrektur zu einer Altrechnung – Nummer und Datum der Ursprungsrechnung sind frei einzugeben*{.bild}

## Ausprobieren im Demo-Modus

Im Demo-Modus lässt sich FERDInAND gefahrlos kennenlernen oder vorführen. Er startet mit erfundenen Beispieldaten –
genau denen aus den Bildern dieser Anleitung: die Muster Etiketten GmbH (Bruttopreise) und die Muster Service GmbH
(Nettopreise) mit Briefbogen, drei Kunden und Rechnungen in allen Zuständen (Entwürfe, finalisiert, versendet, ein
Storno, eine Teilkorrektur).

**Starten:** FERDInAND mit dem Zusatz `--demo` aufrufen, z. B. über **Windows-Taste + R**:

```
"%LOCALAPPDATA%\Programs\Ferdinand\Ferdinand.exe" --demo
```

(bei einer Installation „Für alle Benutzer“: `"C:\Program Files\Ferdinand\Ferdinand.exe" --demo`). Wer den
Demo-Modus öfter braucht, legt sich eine Verknüpfung mit diesem Ziel an.

![Demo-Modus](bilder/b13-demo-modus.png)
*Abb. 14: Hauptfenster im Demo-Modus – gelbes Hinweisband, „(Demo)“ im Titel*{.bild}

Was im Demo-Modus gilt:

- Ein gelbes Band im Hauptfenster und „(Demo)“ in allen Fenstertiteln zeigen den Modus an; beim Start erscheint ein
  kurzer Hinweis.
- **Alles funktioniert wie gewohnt**: Rechnungen schreiben, finalisieren, drucken, stornieren und korrigieren,
  Stammdaten und Layout ändern, die Rechnungsliste exportieren.
- **Die Daten bleiben nicht erhalten.** Datenbank und Ablage liegen in einem temporären Ordner, der beim Beenden
  gelöscht wird. Jeder Start beginnt wieder mit denselben Beispieldaten (Datumsangaben passend zum heutigen Tag).
  Dateien, die Sie selbst speichern (z. B. eine exportierte Rechnungsliste), bleiben natürlich erhalten; Vorschau- und
  Druckkopien entfernt das Programm wie üblich nach einiger Zeit.
- **Ihre echten Daten und Einstellungen werden nicht berührt.** Der Demo-Modus läuft auch, während jemand anderes
  mit dem echten Datenbestand arbeitet. **Datei → Datenbank und Speicherorte…** ist gesperrt.
- Alle erzeugten PDFs – Vorschau, finalisierte Rechnungen, Ausdrucke, die Rechnungsliste – tragen das Wasserzeichen
  **„DEMO“**; die exportierte Excel-Liste heißt „Rechnungsliste – DEMO (fiktive Daten)“. Eine Demo-Rechnung lässt sich
  so nicht mit einer echten verwechseln.
- Eine Admin-PIN ist nicht gesetzt. Wer im Demo-Modus eine festlegt, legt sie nur für diese Demo fest.

## Mit mehreren Personen arbeiten

Im **Mehrbenutzerbetrieb** (SQL Server, von der Einrichtung festgelegt) arbeiten mehrere Personen gleichzeitig mit
denselben Rechnungen, Firmen und Empfängern. Damit niemand versehentlich die Arbeit eines anderen überschreibt, prüft
FERDInAND beim Speichern, ob der Datensatz inzwischen woanders geändert wurde.

- **Die Liste ist aktuell**: Sie lädt sich neu, sobald Sie zu FERDInAND zurückkehren, und mit **F5**.
- **Jemand hat denselben Entwurf (oder dieselbe Firma, denselben Empfänger) inzwischen geändert**: Beim Speichern
  erscheint eine Rückfrage, gespeichert wird **nichts**. **Ja** lädt den aktuellen Stand (Ihre Änderungen werden
  verworfen), **Nein** lässt Ihre Eingaben stehen – z. B. um sie abzuschreiben, nachdem Sie den aktuellen Stand
  angesehen haben.

![Konfliktrückfrage](bilder/b15-konflikt.png)
*Abb. 15: Der Entwurf wurde inzwischen in einer anderen Sitzung geändert*{.bild}

- **Der Entwurf wurde woanders gelöscht**: FERDInAND bietet an, Ihre Eingaben als neuen Entwurf zu speichern.
- **Der Entwurf wurde woanders finalisiert**: Ein Hinweis erscheint, die Maske schließt sich; die fertige Rechnung
  steht in der Liste.
- **Die Rechnungsnummer wurde inzwischen woanders vergeben**: Beim Finalisieren fragt FERDInAND nach einer neuen
  Nummer und schlägt die nächste freie vor (die Ziffern am Ende hochgezählt). Mit **OK** wird die Rechnung mit dieser
  Nummer finalisiert, mit **Abbrechen** bleibt sie Entwurf.

![Rechnungsnummer vergeben](bilder/b16-rechnungsnummer.png)
*Abb. 16: Die Rechnungsnummer ist schon vergeben – Vorschlag der nächsten freien Nummer*{.bild}

**PDFs im Mehrbenutzerbetrieb.** Die PDF jeder finalisierten Rechnung liegt in der Datenbank; je nach Einrichtung
zusätzlich als Datei in der Ablage. **PDF öffnen**, **Drucken** und **Im Explorer zeigen** funktionieren in beiden
Fällen gleich – liegt keine Datei in der Ablage, legt FERDInAND eine vorübergehende Kopie an, die nach einiger Zeit
wieder verschwindet. **Unverändert prüfen** meldet PDF in der Datenbank und Datei getrennt. Fehlt die Datei in der
Ablage oder wurde sie verändert, bietet FERDInAND an, sie aus der Datenbank wiederherzustellen.

![Datei wiederherstellen](bilder/b14-wiederherstellen.png)
*Abb. 17: Die Datei fehlt in der Ablage – Wiederherstellen aus der Datenbank*{.bild}

**Wenn der Server nicht erreichbar ist**, meldet FERDInAND beim Start die Ursache und bietet „Erneut versuchen“,
„Einstellungen ändern“ und „Beenden“ an; während der Arbeit erscheint „Die Datenbank … ist gerade nicht erreichbar.
Die Aktion wurde nicht ausgeführt.“ Wiederholen Sie die Aktion nach einem Moment; hält die Störung an, bitte die IT
verständigen.

## Bearbeitungshistorie und Protokoll

FERDInAND hält jede Änderung fest: wer (Windows-Anmeldung und Rechner) wann was geändert hat – an Rechnungen,
Absendefirmen, Empfängern und Einstellungen. Das Protokoll lässt sich nicht ändern oder löschen, auch nicht von der
Einrichtung.

**In der Rechnungsmaske** steht unten links „Zuletzt bearbeitet von … am …“. Am Ende der Eingabefelder klappt
**Bearbeitungshistorie** alle Einträge auf, die neuesten oben: Zeitpunkt, Benutzer, Aktion (angelegt, geändert,
finalisiert, als versendet markiert …) und darunter jede Änderung als „Feld: alt → neu“. Beim Anlegen stehen dort die
Anfangswerte. Dieselbe Zeile und dieselbe Historie zeigen die Fenster **Absendefirmen** und **Empfänger** für den
gewählten Eintrag. Rechnungen aus der Zeit vor dem Protokoll (vor Version 0.7.0) haben keine Einträge.

![Bearbeitungshistorie](bilder/b17-historie.png)
*Abb. 18: Bearbeitungshistorie eines Entwurfs – zuerst angelegt, dann die Bestellnummer geändert*{.bild}

**Datei → Protokoll…** zeigt alle Einträge in einem Fenster, die neuesten oben. Eingrenzen lässt sich nach
**Zeitraum** (vorbelegt: die letzten 30 Tage), **Benutzer**, **Art** (Rechnung, Absendefirma, Empfänger,
Einstellung) und einem **Suchbegriff** (z. B. Rechnungsnummer, Kunde oder ein geänderter Wert). Unten stehen alle
Änderungen des markierten Eintrags. So lässt sich auch nachvollziehen, wer einen Entwurf gelöscht hat – sein Inhalt
steht im Protokoll. **Als Excel exportieren…** speichert die angezeigten Einträge.

![Protokoll](bilder/b18-protokoll.png)
*Abb. 19: Datei → Protokoll – alle Änderungen mit Filtern*{.bild}

## Häufige Meldungen

| Meldung | Was zu tun ist |
|---|---|
| Die Rechnungsnummer fehlt. | Nummer eintragen. Im Entwurf darf sie fehlen, zum Finalisieren nicht. |
| Die Rechnungsnummer „…“ ist für diese Absendefirma bereits vergeben. | Andere Nummer wählen. In der Liste nach der Nummer suchen. |
| Die Rechnungsnummer darf nur Buchstaben (A–Z ohne Umlaute), Ziffern, Leerzeichen und - _ . / enthalten. | Sonderzeichen und Umlaute aus der Nummer entfernen. |
| Das Rechnungsdatum fehlt. | Rechnungsdatum eintragen. |
| … ist keine gültige Zahl. Bitte Komma als Dezimaltrenner verwenden (z. B. 9,99). | Zahl mit Komma statt Punkt eingeben. |
| Betrag zu groß – bitte Menge und Einzelpreis prüfen. | Meist ein Tippfehler (zu viele Nullen). |
| Empfänger: Die USt-IdNr. „…“ ist ungültig. | USt-IdNr. mit Länderkürzel eingeben, z. B. ATU12345678. |
| Lieferanschrift: … fehlt. | Lieferanschrift vervollständigen oder den Haken „Abweichende Lieferanschrift“ entfernen. |
| Leistungsdatum oder Leistungszeitraum angeben. | Unter „Leistung und Referenzen“ ein Datum bzw. Beginn und Ende eintragen. |
| Reverse Charge / Innergemeinschaftliche Lieferung: Die USt-IdNr. des Empfängers ist Pflicht. | USt-IdNr. beim Empfänger eintragen. |
| Innergemeinschaftliche Lieferung: Das Lieferland muss ein anderer EU-Staat sein. | Ländercode des Empfängers bzw. der Lieferanschrift prüfen – bei Lieferungen innerhalb Deutschlands ist der Fall „Steuerpflichtig“. |
| Ländercode ist ungültig. | Zweistelligen Code verwenden, z. B. AT, CH, GB (nicht UK). |
| Der Inhalt reicht bis … mm und überschreitet den unteren Rand. | Beschreibungen, Zahlungsbedingungen oder Freitext kürzen. |
| Das Anschriftfeld / Der Informationsblock … überlappt den Rechnungsinhalt. | Anschrift bzw. Angaben kürzen (z. B. Zusatzzeile weglassen). Tritt das oft auf, das Layout von der Einrichtung anpassen lassen. |
| Ein Storno muss an denselben Empfänger … gehen wie die Ursprungsrechnung. | Empfänger im Storno nicht ändern. |
| Das Datum der Korrektur darf nicht vor dem Datum der Ursprungsrechnung liegen. | Rechnungsdatum des Stornos bzw. der Korrektur prüfen. |
| In der Ablage liegt bereits eine Datei mit diesem Namen, die in der Datenbank nicht bekannt ist. | Nicht selbst löschen – die Einrichtung informieren (siehe Anleitung „Einrichtung“, Datensicherung). |
| Die Korrektur übersteigt den noch nicht korrigierten Betrag von Rechnung … | Menge oder Preis der Korrektur verringern. Der mögliche Restbetrag steht oben in der Maske. |
| Die Absendefirma arbeitet mit Nettopreisen/Bruttopreisen – die eingegebenen Einzelpreise gelten jetzt als … | Sie haben die Absendefirma gewechselt. Preise prüfen und ggf. auf die neue Preisart umrechnen (Hinweis, blockiert nicht). |
| Dieser Entwurf wurde mit … erfasst; die Absendefirma ist inzwischen auf … eingestellt. | Die Einstellung der Firma wurde nach dem Anlegen geändert. Der Entwurf rechnet weiter mit seiner Preisart (Hinweis, blockiert nicht). Soll er die neue verwenden: Rechnung neu anlegen – oder, wenn es mehrere Absendefirmen gibt, die Absendefirma kurz wechseln und zurückwählen und die Preise prüfen. |
| Die Korrektur muss wie Rechnung … mit Bruttopreisen/Nettopreisen erfasst werden. | Korrektur über **Rechnungskorrektur** bzw. **Stornieren** in der Liste neu anlegen – sie übernimmt die Preisart automatisch. |
| Rechnung … ist bereits storniert. | Die Rechnung ist schon vollständig storniert; keine weitere Korrektur nötig. |
| Der Briefbogen der Absendefirma ist für PDF/A-3 nicht geeignet. | Die Einrichtung muss den Briefbogen austauschen (siehe Anleitung „Einrichtung“). |
| Der Datenbestand wird gerade von … verwendet. | Jemand anderes arbeitet mit dem Programm. Warten bzw. bitten, das Programm zu schließen, dann „Ja“. |
| Der Datenordner ist nicht erreichbar. | Netzlaufwerk prüfen (VPN, Anmeldung). Mit „Ja“ lassen sich die Speicherorte neu wählen – im Zweifel die Einrichtung fragen. |
| Die Datenbank (SQL Server …) ist nicht erreichbar. | Netzwerk bzw. VPN prüfen und „Erneut versuchen“. Hält es an, die IT verständigen; die Ursache steht in der Meldung. |
| Die Datenbank … ist gerade nicht erreichbar. Die Aktion wurde nicht ausgeführt. | Kurz warten und die Aktion wiederholen. Eingaben in einer offenen Rechnungsmaske bleiben erhalten. |
| … wurde inzwischen in einer anderen Sitzung geändert. … nicht gespeichert. | Siehe „Mit mehreren Personen arbeiten“: „Ja“ lädt den aktuellen Stand, „Nein“ lässt Ihre Eingaben stehen. |
| Die Rechnungsnummer „…“ ist für diese Absendefirma bereits vergeben (z. B. inzwischen in einer anderen Sitzung finalisiert). | Vorgeschlagene Nummer übernehmen oder eine andere eingeben. |
| Das PDF fehlt oder wurde verändert – es wird nicht geöffnet / gedruckt. | **Unverändert prüfen** zeigt die Einzelheiten; die Einrichtung informieren. |
| Bitte FERDInAND aktualisieren. | Eine neuere Version hat die Datenbank schon genutzt – die aktuelle Version installieren. |
| Die Datenbank … kann mit dieser Programmversion nicht geöffnet werden. | Meist ist Ihr Programm veraltet – die aktuelle Version installieren (die Einrichtung hat den Installer). Hilft das nicht, den Support verständigen. |
| Die eingebettete Vorschau ist auf diesem Rechner nicht verfügbar. | **Vorschau extern öffnen** verwenden; alles andere funktioniert normal. |
