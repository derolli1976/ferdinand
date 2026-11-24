using Dapper;
using static Ferdinand.Data.InvoiceMapping;

namespace Ferdinand.Data;

/// <summary>Vorschlagslisten aus bisherigen Rechnungen (Positionen, Zahlungsbedingungen, Freitexte).</summary>
public sealed partial class InvoiceRepository
{
    public IReadOnlyList<string> RecentPaymentTerms(int limit = 20) => RecentTexts("payment_terms", limit);

    public IReadOnlyList<string> RecentFreeTexts(int limit = 20) => RecentTexts("free_text", limit);

    /// <summary>
    /// Zuletzt verwendete Positionen ohne Wiederholungen, neueste zuerst, je Preisart bis zu <paramref name="limit"/>
    /// Einträge. Eindeutigkeit und Begrenzung erledigt die Datenbank (Fensterfunktionen), es werden nicht alle Positionen
    /// geladen.
    /// </summary>
    public IReadOnlyList<LineSuggestion> RecentLines(int limit = 30)
    {
        // Dezimaltexte ohne Nullen am Ende vergleichen ("10.50" = "10.5"), wie die decimal-Gleichheit der Vorschläge
        static string Number(string column) =>
            $"(CASE WHEN instr({column}, '.') > 0 THEN rtrim(rtrim({column}, '0'), '.') ELSE {column} END)";
        var newest = $"{DbText.Chronological("i.created_at")} DESC, i.id DESC, l.position";
        using var c = db.Open();
        return c.Query<SuggestionRow>($"""
                WITH lines AS (
                    SELECT {LineColumns}, i.price_mode, i.created_at, i.id AS invoice_order,
                           ROW_NUMBER() OVER (PARTITION BY l.name, l.description, l.unit_key, {Number("l.gross_unit_price")},
                                                           l.tax_category, {Number("l.tax_rate")}, l.exemption_reason, i.price_mode
                                              ORDER BY {newest}) AS occurrence
                    FROM invoice_lines l JOIN invoices i ON i.id = l.invoice_id
                ),
                distinct_lines AS (
                    SELECT *, ROW_NUMBER() OVER (PARTITION BY price_mode
                                                 ORDER BY {DbText.Chronological("created_at")} DESC, invoice_order DESC, position) AS suggestion_rank
                    FROM lines WHERE occurrence = 1
                )
                SELECT * FROM distinct_lines WHERE suggestion_rank <= @limit
                ORDER BY {DbText.Chronological("created_at")} DESC, invoice_order DESC, position;
                """, new { limit })
            .Select(ToSuggestion)
            .Distinct() // nur zur Sicherheit, die Datenbank liefert bereits eindeutige Einträge
            .GroupBy(s => s.PriceMode)
            .SelectMany(g => g)
            .ToList();
    }

    private IReadOnlyList<string> RecentTexts(string column, int limit)
    {
        using var c = db.Open();
        return c.Query<string>($"""
            SELECT {column} FROM invoices WHERE {column} IS NOT NULL AND trim({column}) <> ''
            GROUP BY {column} ORDER BY MAX({DbText.Chronological("created_at")}) DESC, MAX(id) DESC LIMIT @limit;
            """, new { limit }).ToList();
    }
}
