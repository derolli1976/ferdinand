using System.Text.Json;

namespace ERechnung.Output.Layout;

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

    public string FontFamily { get; init; } = "Arial";
    public double FontSize { get; init; } = 9;
    /// <summary>Absenderzeile drucken (falls nicht schon im Briefbogen enthalten).</summary>
    public bool PrintSenderLine { get; init; } = true;
    /// <summary>USt-IdNr./Steuernummer der Absendefirma im Infoblock drucken.</summary>
    public bool PrintSellerTaxId { get; init; } = true;

    public static LayoutConfig Default { get; } = new();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static LayoutConfig FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json) ? Default : JsonSerializer.Deserialize<LayoutConfig>(json, Json) ?? Default;
}
