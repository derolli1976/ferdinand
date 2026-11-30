using System.Text.Json;

namespace Ferdinand.App.ViewModels;

/// <summary>Gespeicherte Einstellung einer Spalte der Rechnungsliste: Schlüssel, sichtbar, Breite in Pixeln (leer = Standard).</summary>
public sealed record ColumnSetting(string Key, bool Visible, double? Width = null);

/// <summary>
/// Spalten der Rechnungsliste: Katalog mit Standardreihenfolge und -sichtbarkeit sowie das Bereinigen gespeicherter
/// Einstellungen (unbekannte Schlüssel entfallen, neue Spalten kommen an ihre Standardstelle, Pflichtspalten bleiben
/// sichtbar). Die Spalten selbst stehen in <c>MainWindow.xaml</c> (<c>Tag</c> = Schlüssel).
/// </summary>
public static class InvoiceListColumns
{
    /// <summary>Spalte im Katalog. <paramref name="Required"/>: lässt sich nicht ausblenden.</summary>
    public sealed record Column(string Key, string Header, bool DefaultVisible, bool Required = false);

    /// <summary>Schlüssel in <c>user_settings</c>.</summary>
    public const string SettingKey = "invoice_list.columns";

    /// <summary>Alle Spalten in Standardreihenfolge; sichtbar wie bis 0.7.x und „Belegart“ (ab 0.9), die übrigen ausgeblendet.</summary>
    public static IReadOnlyList<Column> All { get; } =
    [
        new("number", "Nummer", true, Required: true),
        new("document_type", "Belegart", true),
        new("kind", "Art", true),
        new("date", "Datum", true),
        new("sender", "Firma", true),
        new("recipient", "Empfänger", true),
        new("amount", "Betrag", true),
        new("status", "Status", true, Required: true),
        new("sent_at", "Versendet am", true),
        new("last_edited", "Zuletzt bearbeitet", true),
        new("customer_number", "Kundennummer", false),
        new("service_date", "Leistungsdatum", false),
        new("due_date", "Fällig am", false),
        new("valid_until", "Gültig bis", false),
        new("order_number", "Bestellnummer", false),
        new("buyer_reference", "Ihre Referenz", false),
        new("seller_order_reference", "Unsere Auftragsnr.", false),
        new("contact_person", "Ansprechpartner", false),
        new("payment_terms", "Zahlungsbedingungen", false),
        new("delivery_address", "Lieferadresse", false),
        new("corrected_invoice", "Ursprungsrechnung", false),
        new("price_mode", "Preisart", false),
        new("created_at", "Erstellt am", false),
        new("finalized_at", "Finalisiert am", false),
    ];

    private static readonly Dictionary<string, Column> ByKey = All.ToDictionary(c => c.Key, StringComparer.Ordinal);

    public static Column Get(string key) => ByKey[key];

    public static IReadOnlyList<ColumnSetting> Default => All.Select(c => new ColumnSetting(c.Key, c.DefaultVisible)).ToList();

    /// <summary>
    /// Vollständige, gültige Spaltenliste aus gespeicherten Einstellungen: bekannte Schlüssel in gespeicherter
    /// Reihenfolge (doppelte nur einmal), fehlende an ihrer Standardstelle (hinter ihrem Vorgänger im Katalog) mit
    /// Standardsichtbarkeit, Pflichtspalten sichtbar, unsinnige Breiten entfernt.
    /// </summary>
    public static IReadOnlyList<ColumnSetting> Normalize(IEnumerable<ColumnSetting>? saved)
    {
        var result = new List<ColumnSetting>();
        foreach (var s in saved ?? [])
        {
            if (s?.Key is null || !ByKey.TryGetValue(s.Key, out var column) || result.Any(r => r.Key == s.Key)) continue;
            var width = s.Width is > 0 and < 5000 ? s.Width : null;
            result.Add(new ColumnSetting(s.Key, s.Visible || column.Required, width));
        }
        for (var i = 0; i < All.Count; i++)
        {
            if (result.Any(r => r.Key == All[i].Key)) continue;
            var after = i == 0 ? -1 : result.FindIndex(r => r.Key == All[i - 1].Key);
            result.Insert(after + 1, new ColumnSetting(All[i].Key, All[i].DefaultVisible));
        }
        return result;
    }

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string Serialize(IEnumerable<ColumnSetting> columns) => JsonSerializer.Serialize(columns, Json);

    /// <summary>Gespeicherter Text als Spaltenliste; <c>null</c> bei leerem oder unlesbarem Text.</summary>
    public static IReadOnlyList<ColumnSetting>? Deserialize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return JsonSerializer.Deserialize<List<ColumnSetting>>(text, Json); }
        catch (JsonException) { return null; }
    }
}
