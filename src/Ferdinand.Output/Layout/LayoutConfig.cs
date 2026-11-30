using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Ferdinand.Core.Model;

namespace Ferdinand.Output.Layout;

/// <summary>Position eines Blocks auf der Seite in Millimetern (Ursprung oben links).</summary>
public sealed record Block(double X, double Y, double Width);

/// <summary>Aufbau der Rechnungsseite.</summary>
public enum LayoutKind
{
    /// <summary>Angaben als Liste im Informationsblock rechts neben der Anschrift (DIN 5008, bisheriges Layout).</summary>
    InfoBlock,
    /// <summary>
    /// Im Informationsblock nur das Datum; die übrigen Angaben stehen in einer Bezugszeile zwischen zwei Linien unter
    /// dem Titel. Tabelle mit kleinen Spaltenköpfen, Endbetrag über die volle Breite zwischen Linien.
    /// </summary>
    ReferenceLine,
}

/// <summary>
/// Beschriftungen auf dem PDF, je Absendefirma änderbar; <c>null</c> = Vorgabetext. Nur Beschriftungen – die Bedeutung
/// der Felder im XML (z. B. BT-13 Bestellnummer, BT-10 Käuferreferenz) bleibt.
/// </summary>
public sealed record LayoutLabels
{
    public const string DefaultOrderNumber = "Ihre Bestellung", DefaultBuyerReference = "Ihre Referenz",
        DefaultServiceDate = "Leistungsdatum", DefaultSellerOrderReference = "Unsere Auftragsnummer", DefaultOfferReference = "Unser Angebot",
        DefaultSellerVatId = "Unsere USt-IdNr.", DefaultNetTotal = "Nettobetrag",
        DefaultPositionHeader = "Pos.", DefaultNameHeader = "Bezeichnung", DefaultQuantityHeader = "Menge",
        DefaultTaxHeader = "USt", DefaultTotalHeader = "Gesamt", DefaultContactPrefix = "z. Hd.";

    /// <summary>Platzhalter für den Steuersatz in <see cref="GrandTotal"/> und <see cref="TaxLine"/>.</summary>
    public const string RatePlaceholder = "{Satz}";

    public string? OrderNumber { get; init; }
    public string? BuyerReference { get; init; }
    public string? ServiceDate { get; init; }
    public string? SellerOrderReference { get; init; }
    /// <summary>Auf der Rechnung: Nummer des Angebots, aus dem sie entstanden ist („Unser Angebot“).</summary>
    public string? OfferReference { get; init; }
    public string? SellerVatId { get; init; }
    /// <summary>Vor dem Ansprechpartner im Anschriftfeld („z. Hd.“); leer = nur der Name.</summary>
    public string? ContactPrefix { get; init; }
    public string? PositionHeader { get; init; }
    public string? NameHeader { get; init; }
    public string? QuantityHeader { get; init; }
    public string? TaxHeader { get; init; }
    /// <summary>Vorgabe: „Einzelpreis brutto“ bzw. „Einzelpreis netto“ (<see cref="PriceTexts.UnitPriceHeader"/>).</summary>
    public string? UnitPriceHeader { get; init; }
    public string? TotalHeader { get; init; }
    /// <summary>
    /// Endbetrag, z. B. „Rechnungsbetrag inkl. {Satz} % ges. MwSt.“; gilt nur für Rechnungen (keine Korrekturen) mit
    /// genau einem Steuersatz und ohne Rundungsdifferenz – sonst die Vorgabe („Gesamtbetrag“, „Zahlbetrag“ …).
    /// </summary>
    public string? GrandTotal { get; init; }
    public string? NetTotal { get; init; }
    /// <summary>Steuerzeile im Summenblock, muss {Satz} enthalten (Vorgabe „darin enthalten 19 % USt“ bzw. „zzgl. …“).</summary>
    public string? TaxLine { get; init; }

    /// <summary>Beschriftungen, die nicht leer sein dürfen (Name für Meldungen, Wert).</summary>
    internal IEnumerable<(string Name, string? Value)> Required() =>
    [
        ("Bestellnummer", OrderNumber), ("Referenz", BuyerReference), ("Leistungsdatum", ServiceDate),
        ("Unsere Auftragsnummer", SellerOrderReference), ("Unser Angebot", OfferReference),
        ("Eigene USt-IdNr.", SellerVatId), ("Nettobetrag", NetTotal), ("Endbetrag", GrandTotal), ("Steuerzeile", TaxLine),
    ];

    /// <summary>Beschriftungen, die leer sein dürfen (z. B. „Bezeichnung“ ohne Spaltenüberschrift).</summary>
    internal IEnumerable<(string Name, string? Value)> Optional() =>
    [
        ("Zu Händen", ContactPrefix),
        ("Spalte Position", PositionHeader), ("Spalte Bezeichnung", NameHeader), ("Spalte Menge", QuantityHeader),
        ("Spalte USt", TaxHeader), ("Spalte Einzelpreis", UnitPriceHeader), ("Spalte Gesamt", TotalHeader),
    ];
}

/// <summary>
/// Gestaltung der Rechnungsseite auf dem Briefbogen. Wird je Absendefirma als JSON gespeichert
/// (<c>senders.layout_json</c>). Standardwerte nach DIN 5008, Form B. Alle Eigenschaften haben Vorgabewerte, die das
/// Layout vor Version 0.9 ergeben – ältere Layouts sehen unverändert aus.
/// </summary>
public sealed partial record LayoutConfig
{
    public LayoutKind Kind { get; init; } = LayoutKind.InfoBlock;

    /// <summary>Kleine Absenderzeile über dem Anschriftfeld.</summary>
    public Block SenderLine { get; init; } = new(25, 50, 85);
    /// <summary>Anschriftfeld (Empfänger).</summary>
    public Block Address { get; init; } = new(25, 56, 85);
    /// <summary>Informationsblock rechts (Rechnungsnummer, Datum …; bei <see cref="LayoutKind.ReferenceLine"/> nur das Datum).</summary>
    public Block Info { get; init; } = new(125, 50, 65);
    /// <summary>Beginn von Titel, Positionen, Summen und Texten; der Inhalt fließt nach unten.</summary>
    public Block Body { get; init; } = new(25, 103, 165);
    /// <summary>Untere Grenze des Inhalts (Oberkante der Fußzeile des Briefbogens).</summary>
    public double BodyBottom { get; init; } = 262;

    /// <summary>Standardschrift der Rechnung; auch Ersatzschrift und Schrift der Listen und Wasserzeichen.</summary>
    public const string DefaultFontFamily = "Arial";

    public string FontFamily { get; init; } = DefaultFontFamily;
    /// <summary>Grundschrift (Anschrift, Positionen, Texte).</summary>
    public double FontSize { get; init; } = 9;
    /// <summary>Kleine Schrift (Absenderzeile, Informationsblock, Hinweise); <c>null</c> = Grundschrift − 1,5 pt.</summary>
    public double? SmallFontSize { get; init; }
    /// <summary>Titel („Rechnung“); <c>null</c> = Grundschrift + 5 pt.</summary>
    public double? TitleFontSize { get; init; }
    /// <summary>Endbetrag im Summenblock; <c>null</c> = Grundschrift.</summary>
    public double? TotalFontSize { get; init; }
    /// <summary>Endbetrag fett.</summary>
    public bool TotalBold { get; init; } = true;
    /// <summary>Nettobetrag, Steuer- und Rundungszeilen in der kleinen Schrift.</summary>
    public bool SmallTotalDetails { get; init; }
    /// <summary>Zeilenabstand als Vielfaches des Schriftabstands (1 = eng wie bisher).</summary>
    public double LineSpacing { get; init; } = 1;

    /// <summary>Farbe des Titels als <c>#RRGGBB</c>; <c>null</c> = schwarz.</summary>
    public string? TitleColor { get; init; }
    /// <summary>Titel in Großbuchstaben („RECHNUNG“).</summary>
    public bool TitleUppercase { get; init; }
    /// <summary>Belegnummer hinter dem Titel in Titelschrift statt im Informationsblock bzw. in der Bezugszeile.</summary>
    public bool NumberInTitle { get; init; }
    /// <summary>Einzug in mm: Nummer hinter dem Titel und Werte in der Bezugszeile beginnen hier (mindestens hinter dem Titel).</summary>
    public double ValueIndent { get; init; } = 34;
    /// <summary>Farbe der Linien als <c>#RRGGBB</c>; <c>null</c> = grau.</summary>
    public string? LineColor { get; init; }

    /// <summary>Absenderzeile drucken (falls nicht schon im Briefbogen enthalten).</summary>
    public bool PrintSenderLine { get; init; } = true;
    /// <summary>USt-IdNr./Steuernummer der Absendefirma im Informationsblock drucken.</summary>
    public bool PrintSellerTaxId { get; init; } = true;
    public bool ShowCustomerNumber { get; init; } = true;
    public bool ShowDueDate { get; init; } = true;
    /// <summary>Hinweis „Alle Beträge in Euro inkl. Umsatzsteuer.“ bzw. „… zzgl. …“ über der Tabelle.</summary>
    public bool ShowPriceNote { get; init; } = true;
    /// <summary>
    /// Spalte USt in der Positionstabelle. Ausgeblendet wird sie nur, wenn alle Positionen denselben Steuersatz haben –
    /// sonst wäre nicht erkennbar, welcher Satz für welche Position gilt.
    /// </summary>
    public bool ShowTaxColumn { get; init; } = true;
    /// <summary>Bezeichnung der Position fett.</summary>
    public bool BoldItemName { get; init; } = true;
    /// <summary>Rechnungsdatum ausgeschrieben („10. Januar 2025“).</summary>
    public bool LongDate { get; init; }
    /// <summary>Einheit „1000 Stück“: Menge in Stück ohne Einheit („57.556“), der Einzelpreis gilt weiter je 1000.</summary>
    public bool QuantityInPieces { get; init; }
    /// <summary>Zahlungsbedingungen in kleiner Schrift am unteren Rand des Inhalts statt unter den Summen.</summary>
    public bool PaymentTermsAtBottom { get; init; }
    /// <summary>Währungszeichen hinter Beträgen: „€“ oder „EUR“.</summary>
    public string Currency { get; init; } = "€";

    public LayoutLabels Labels { get; init; } = new();

    public static LayoutConfig Default { get; } = new();

    /// <summary>
    /// Vorlage „Bezugszeile“: Datum neben der Anschrift, Titel mit Nummer, Bezugszeile zwischen Linien, Arial 11/8 pt,
    /// Endbetrag über die volle Breite, Netto und Steuer klein darunter, Zahlungsbedingungen am unteren Rand.
    /// </summary>
    public static LayoutConfig ReferenceLineTemplate { get; } = new()
    {
        Kind = LayoutKind.ReferenceLine,
        SenderLine = new(25.9, 51.3, 85),
        Address = new(25.9, 59, 85),
        Info = new(125.3, 80.2, 61.9),
        Body = new(25.9, 117.4, 161.3),
        BodyBottom = 273.8,
        FontFamily = "Arial",
        FontSize = 11,
        SmallFontSize = 8,
        TitleFontSize = 11,
        TotalFontSize = 11,
        TotalBold = false,
        SmallTotalDetails = true,
        LineSpacing = 1.19,
        TitleColor = "#C00000",
        TitleUppercase = true,
        NumberInTitle = true,
        ValueIndent = 34,
        LineColor = "#000000",
        ShowCustomerNumber = false,
        ShowDueDate = false,
        ShowPriceNote = false,
        ShowTaxColumn = false,
        BoldItemName = false,
        LongDate = true,
        QuantityInPieces = true,
        PaymentTermsAtBottom = true,
        Currency = "EUR",
        Labels = new()
        {
            SellerVatId = "USt-IdNr.",
            ContactPrefix = "",
            PositionHeader = "Position",
            NameHeader = "",
            QuantityHeader = "Auflage",
            UnitPriceHeader = "Preis o/oo",
            TotalHeader = "Preis gesamt",
            GrandTotal = "Rechnungsbetrag inkl. {Satz} % ges. MwSt.",
            NetTotal = "Nettobetrag EUR",
            TaxLine = "MwSt. {Satz}%",
        },
    };

    /// <summary>A4-Seite in mm.</summary>
    public const double PageWidth = 210, PageHeight = 297;
    public const double MinFontSize = 7, MaxFontSize = 12;
    /// <summary>Grenzen für kleine Schrift, Titel und Endbetrag in pt.</summary>
    public const double MinDerivedFontSize = 6, MaxDerivedFontSize = 24;
    public const double MinLineSpacing = 1, MaxLineSpacing = 1.6;
    public const int MaxLabelLength = 60;
    /// <summary>Mindestbreiten der Blöcke in mm (Positionstabelle braucht Platz für ihre Spalten).</summary>
    public const double MinSenderLineWidth = 30, MinAddressWidth = 50, MinInfoWidth = 40, MinBodyWidth = 120;
    /// <summary>Mindesthöhe des Bereichs für den Rechnungsinhalt in mm.</summary>
    public const double MinBodyHeight = 60;
    /// <summary>
    /// Mindestbreite der Spalte „Bezeichnung“ in mm – unter dem, was der bisherige Aufbau bei der Mindestbreite des
    /// Inhalts (120 mm) übrig lässt (29 mm), damit kein älteres Layout ungültig wird.
    /// </summary>
    public const double MinNameColumnWidth = 25;

    /// <summary>Wählbare Schriften (werden eingebettet).</summary>
    public static IReadOnlyList<string> FontFamilies { get; } = [DefaultFontFamily, "Calibri", "Segoe UI", "Georgia", "Verdana", "Tahoma"];
    /// <summary>Wählbare Währungszeichen.</summary>
    public static IReadOnlyList<string> Currencies { get; } = ["€", "EUR"];

    // ------------------------------------------------------------------ wirksame Werte

    // berechnet – nicht im gespeicherten JSON (sonst erschienen sie auch im Bearbeitungsprotokoll)
    [JsonIgnore] public double EffectiveSmallFontSize => SmallFontSize ?? FontSize - 1.5;
    [JsonIgnore] public double EffectiveTitleFontSize => TitleFontSize ?? FontSize + 5;
    [JsonIgnore] public double EffectiveTotalFontSize => TotalFontSize ?? FontSize;

    /// <summary>Breiten der Tabellenspalten in mm (ohne Bezeichnung): Position, Menge, USt (0 = ausgeblendet), Einzelpreis, Gesamt.</summary>
    public (double Pos, double Qty, double Tax, double Price, double Total) ColumnWidths(bool taxColumn)
    {
        if (Kind == LayoutKind.InfoBlock) return (8, 26, taxColumn ? 11 : 0, 22, 24);
        // Bezugszeile: Maße der Vorlage bei 11 pt, mit der Schrift skaliert
        var f = FontSize / 11;
        return (11.4 * f, 17 * f, taxColumn ? 12 * f : 0, 28.9 * f, 40.2 * f);
    }

    /// <summary>Breite der Spalte „Bezeichnung“ (bei eingeblendeter USt-Spalte, dem ungünstigsten Fall).</summary>
    [JsonIgnore]
    public double NameColumnWidth
    {
        get
        {
            var c = ColumnWidths(taxColumn: true);
            return Body.Width - c.Pos - c.Qty - c.Tax - c.Price - c.Total;
        }
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex ColorPattern();

    /// <summary>Eingabefehler, die ein Speichern verhindern (Blöcke außerhalb der Seite, zu schmal …).</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        void Check(string name, Block b, double minWidth)
        {
            if (b.X < 0 || b.Y < 0) problems.Add($"{name}: X und Y dürfen nicht negativ sein.");
            if (b.Width < minWidth) problems.Add($"{name}: Breite mindestens {minWidth:0} mm.");
            if (b.X + b.Width > PageWidth) problems.Add($"{name}: ragt rechts über die Seite hinaus (X + Breite > {PageWidth:0} mm).");
            if (b.Y > PageHeight - 10) problems.Add($"{name}: liegt unterhalb der Seite.");
        }
        Check("Absenderzeile", SenderLine, MinSenderLineWidth);
        Check("Anschriftfeld", Address, MinAddressWidth);
        Check("Informationsblock", Info, MinInfoWidth);
        Check("Rechnungsinhalt", Body, MinBodyWidth);
        if (BodyBottom > PageHeight) problems.Add($"Untere Grenze des Inhalts liegt unterhalb der Seite (max. {PageHeight:0} mm).");
        if (BodyBottom < Body.Y + MinBodyHeight) problems.Add($"Zwischen Beginn und unterer Grenze des Inhalts müssen mindestens {MinBodyHeight:0} mm liegen.");
        if (Body.Width >= MinBodyWidth && NameColumnWidth < MinNameColumnWidth)
            problems.Add($"Rechnungsinhalt: zu schmal für die Tabelle – die Spalte Bezeichnung braucht mindestens {MinNameColumnWidth:0} mm (Inhalt breiter oder Schrift kleiner).");
        if (FontSize is < MinFontSize or > MaxFontSize) problems.Add($"Schriftgröße zwischen {MinFontSize:0} und {MaxFontSize:0} pt wählen.");
        foreach (var (name, size) in new[] { ("Kleine Schrift", SmallFontSize), ("Titel", TitleFontSize), ("Endbetrag", TotalFontSize) })
            if (size is < MinDerivedFontSize or > MaxDerivedFontSize)
                problems.Add($"{name}: Schriftgröße zwischen {MinDerivedFontSize:0} und {MaxDerivedFontSize:0} pt wählen.");
        // Spaltenbreiten der Tabelle richten sich nach der Grundschrift, die Spaltenköpfe der Bezugszeile stehen in der kleinen
        if (SmallFontSize > FontSize) problems.Add("Kleine Schrift: höchstens so groß wie die Grundschrift.");
        if (LineSpacing is < MinLineSpacing or > MaxLineSpacing) problems.Add($"Zeilenabstand zwischen 1 und 1,6 wählen.");
        if (ValueIndent is < 10 or > 80) problems.Add("Einzug für Nummer und Werte zwischen 10 und 80 mm wählen.");
        if (!FontFamilies.Contains(FontFamily)) problems.Add($"Schrift „{FontFamily}“ wird nicht unterstützt.");
        if (!Currencies.Contains(Currency)) problems.Add($"Währungszeichen „{Currency}“ wird nicht unterstützt.");
        foreach (var (name, color) in new[] { ("Farbe des Titels", TitleColor), ("Farbe der Linien", LineColor) })
            if (color is not null && !ColorPattern().IsMatch(color)) problems.Add($"{name}: im Format #RRGGBB angeben (z. B. #C00000).");

        var labels = Labels ?? new LayoutLabels();
        foreach (var (name, value) in labels.Required())
        {
            if (value is null) continue;
            if (string.IsNullOrWhiteSpace(value)) problems.Add($"Beschriftung {name}: darf nicht leer sein.");
            else CheckLabel(name, value);
        }
        foreach (var (name, value) in labels.Optional())
            if (value is not null) CheckLabel(name, value);
        if (labels.TaxLine is { } tax && !string.IsNullOrWhiteSpace(tax) && !tax.Contains(LayoutLabels.RatePlaceholder, StringComparison.Ordinal))
            problems.Add($"Beschriftung Steuerzeile: muss den Platzhalter {LayoutLabels.RatePlaceholder} für den Steuersatz enthalten.");
        return problems;

        void CheckLabel(string name, string value)
        {
            if (value.Length > MaxLabelLength) problems.Add($"Beschriftung {name}: höchstens {MaxLabelLength} Zeichen.");
            if (value.Contains('\n') || value.Contains('\r') || TextCleaner.Clean(value) != value)
                problems.Add($"Beschriftung {name}: nur eine Zeile ohne Steuerzeichen.");
        }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Gespeichertes Layout; ist es nicht verwendbar, das Standardlayout (siehe <see cref="FromJson(string?, out string?)"/>).</summary>
    public static LayoutConfig FromJson(string? json) => FromJson(json, out _);

    /// <summary>
    /// Liest ein gespeichertes Layout und wirft nie. Ist es nicht verwendbar – defektes JSON, unbekannter Aufbau (z. B.
    /// von einer neueren Programmversion gespeichert), Werte außerhalb der Prüfregeln –, gilt das Standardlayout, und
    /// <paramref name="problem"/> nennt den Grund als Satz. Aufrufer, die damit Rechnungen erzeugen, müssen ihn melden.
    /// </summary>
    public static LayoutConfig FromJson(string? json, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(json)) return Default;
        LayoutConfig? layout;
        try
        {
            layout = JsonSerializer.Deserialize<LayoutConfig>(json, Json);
        }
        catch (JsonException ex)
        {
            problem = $"Die gespeicherten Angaben sind nicht lesbar ({ex.Message.TrimEnd('.')}).";
            return Default;
        }
        if (layout is null) return Default;
        // „Labels“: null in fremdem JSON wie fehlend behandeln
        if (layout.Labels is null) layout = layout with { Labels = new() };

        if (layout is not { SenderLine: not null, Address: not null, Info: not null, Body: not null, FontFamily: not null, Currency: not null })
            problem = "Es fehlen Angaben.";
        else if (!Enum.IsDefined(layout.Kind))
            problem = "Der Aufbau der Seite ist unbekannt.";
        else if (layout.Validate() is [var first, ..])
            problem = first;
        return problem is null ? layout : Default;
    }

    /// <summary>
    /// Gespeichertes JSON in die aktuelle Form bringen (fehlende Eigenschaften mit Vorgabewerten) – damit das
    /// Bearbeitungsprotokoll nur echte Änderungen zeigt, nicht die mit einer neueren Version hinzugekommenen Felder.
    /// </summary>
    public static string? Normalize(string? json) => json is null ? null : FromJson(json).ToJson();
}
