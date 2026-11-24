using System.Text.Json;

namespace Ferdinand.Output.Layout;

/// <summary>Position eines Blocks auf der Seite in Millimetern (Ursprung oben links).</summary>
public sealed record Block(double X, double Y, double Width);

/// <summary>
/// Position der Inhaltsblöcke auf dem Briefbogen. Wird je Absendefirma als JSON gespeichert
/// (<c>senders.layout_json</c>). Standardwerte nach DIN 5008, Form B.
/// </summary>
public sealed record LayoutConfig
{
    /// <summary>Kleine Absenderzeile über dem Anschriftfeld.</summary>
    public Block SenderLine { get; init; } = new(25, 50, 85);
    /// <summary>Anschriftfeld (Empfänger).</summary>
    public Block Address { get; init; } = new(25, 56, 85);
    /// <summary>Informationsblock rechts (Rechnungsnummer, Datum …).</summary>
    public Block Info { get; init; } = new(125, 50, 65);
    /// <summary>Beginn von Titel, Positionen, Summen und Texten; der Inhalt fließt nach unten.</summary>
    public Block Body { get; init; } = new(25, 103, 165);
    /// <summary>Untere Grenze des Inhalts (Oberkante der Fußzeile des Briefbogens).</summary>
    public double BodyBottom { get; init; } = 262;

    /// <summary>Standardschrift der Rechnung; auch Ersatzschrift und Schrift der Listen und Wasserzeichen.</summary>
    public const string DefaultFontFamily = "Arial";

    public string FontFamily { get; init; } = DefaultFontFamily;
    public double FontSize { get; init; } = 9;
    /// <summary>Absenderzeile drucken (falls nicht schon im Briefbogen enthalten).</summary>
    public bool PrintSenderLine { get; init; } = true;
    /// <summary>USt-IdNr./Steuernummer der Absendefirma im Infoblock drucken.</summary>
    public bool PrintSellerTaxId { get; init; } = true;

    public static LayoutConfig Default { get; } = new();

    /// <summary>A4-Seite in mm.</summary>
    public const double PageWidth = 210, PageHeight = 297;
    public const double MinFontSize = 7, MaxFontSize = 12;
    /// <summary>Mindestbreiten der Blöcke in mm (Positionstabelle braucht Platz für ihre Spalten).</summary>
    public const double MinSenderLineWidth = 30, MinAddressWidth = 50, MinInfoWidth = 40, MinBodyWidth = 120;
    /// <summary>Mindesthöhe des Bereichs für den Rechnungsinhalt in mm.</summary>
    public const double MinBodyHeight = 60;

    /// <summary>Wählbare Schriften (werden eingebettet).</summary>
    public static IReadOnlyList<string> FontFamilies { get; } = [DefaultFontFamily, "Calibri", "Segoe UI", "Georgia", "Verdana", "Tahoma"];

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
        if (FontSize is < MinFontSize or > MaxFontSize) problems.Add($"Schriftgröße zwischen {MinFontSize:0} und {MaxFontSize:0} pt wählen.");
        if (!FontFamilies.Contains(FontFamily)) problems.Add($"Schrift „{FontFamily}“ wird nicht unterstützt.");
        return problems;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static LayoutConfig FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json) ? Default : JsonSerializer.Deserialize<LayoutConfig>(json, Json) ?? Default;
}
