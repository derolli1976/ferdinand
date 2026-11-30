using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Dapper;

namespace Ferdinand.Data;

/// <summary>
/// Suche der Rechnungsliste: Der Suchtext wird in Wörter zerlegt, <b>jedes</b> Wort muss irgendwo in der Rechnung
/// vorkommen (Kopfdaten, Empfänger, Lieferadresse, Positionen). Sieht ein Wort wie ein Datum aus (<c>26.11.2026</c>,
/// <c>26.11.</c>, <c>11.2026</c>, <c>2026</c>), passt es zusätzlich zu Rechnungs-, Leistungs- und Fälligkeitsdatum;
/// sieht es wie ein Betrag aus (<c>348,75</c>, <c>1.234,50</c>, <c>99</c>), zum Gesamtbetrag.
/// </summary>
internal static partial class InvoiceSearch
{
    /// <summary>Höchstzahl ausgewerteter Wörter (schützt vor übergroßen Abfragen bei eingefügtem Text).</summary>
    internal const int MaxTerms = 8;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Ein Suchwort mit LIKE-Muster und ggf. erkanntem Datums- bzw. Betragsmuster.</summary>
    internal sealed record Term(string Text, string? DatePattern, string? Amount);

    internal static IReadOnlyList<Term> Parse(string? search)
    {
        if (string.IsNullOrWhiteSpace(search)) return [];
        return search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t != "€")                                            // „677,01 €“: Währung allein ist kein Suchwort
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxTerms)
            .Select(t => new Term(t, DatePattern(t), Amount(t)))
            .ToList();
    }

    /// <summary>
    /// LIKE-Muster für die gespeicherte Form <c>yyyy-MM-dd</c>, oder <c>null</c>, wenn das Wort kein Datum ist.
    /// </summary>
    internal static string? DatePattern(string term)
    {
        Match m;
        if ((m = FullDate().Match(term)).Success)
        {
            var year = int.Parse(m.Groups[3].Value, Inv);
            if (year < 100) year += 2000;
            return IsDate(year, m.Groups[2].Value, m.Groups[1].Value, out var d) ? d.ToString("yyyy-MM-dd", Inv) : null;
        }
        if ((m = DayMonth().Match(term)).Success)
            return IsDate(2000, m.Groups[2].Value, m.Groups[1].Value, out var d) ? d.ToString("'____'-MM-dd", Inv) : null; // 2000: Schaltjahr, 29.02. gültig
        if ((m = MonthYear().Match(term)).Success)
            return IsDate(int.Parse(m.Groups[2].Value, Inv), m.Groups[1].Value, "1", out var d) ? d.ToString("yyyy-MM", Inv) + "-%" : null;
        if ((m = Year().Match(term)).Success)
            return m.Value + "-%";
        return null;
    }

    private static bool IsDate(int year, string month, string day, out DateOnly date)
    {
        date = default;
        var mo = int.Parse(month, Inv);
        var da = int.Parse(day, Inv);
        if (year is < 1900 or > 2999 || mo is < 1 or > 12 || da < 1 || da > DateTime.DaysInMonth(year, mo)) return false;
        date = new DateOnly(year, mo, da);
        return true;
    }

    /// <summary>
    /// Betrag in der gespeicherten Form (Punkt als Dezimaltrenner, ohne Nullen am Ende), oder <c>null</c>.
    /// Deutsche Schreibweise: Komma als Dezimaltrenner, Punkt als Tausendertrenner, „€“ am Ende erlaubt.
    /// </summary>
    internal static string? Amount(string term)
    {
        var t = term.TrimEnd('€').TrimEnd();
        if (!GermanAmount().IsMatch(t)) return null;
        var value = decimal.Parse(t.Replace(".", "", StringComparison.Ordinal).Replace(',', '.'), NumberStyles.AllowDecimalPoint, Inv);
        return value.ToString("0.############################", Inv);
    }

    /// <summary>
    /// Bedingung für die WHERE-Klausel (Alias <c>i</c> für die Rechnung) und die Parameter dazu; leer ohne Suchwörter.
    /// </summary>
    internal static string Condition(SqlDialect sql, IReadOnlyList<Term> terms, DynamicParameters parameters)
    {
        if (terms.Count == 0) return "";
        var text = new[]
        {
            "i.number", "i.order_number", "i.buyer_reference", "i.seller_order_reference", "i.contact_person", "i.free_text", "i.intro_text", "i.payment_terms",
            "i.corrected_invoice_number",
            sql.JsonValue("i.recipient", "$.CustomerNumber"), sql.JsonValue("i.recipient", "$.Address.Name"),
            sql.JsonValue("i.recipient", "$.Address.Line2"), sql.JsonValue("i.recipient", "$.Address.Street"),
            sql.JsonValue("i.recipient", "$.Address.Postcode"), sql.JsonValue("i.recipient", "$.Address.City"),
            sql.JsonValue("i.delivery_address", "$.Name"), sql.JsonValue("i.delivery_address", "$.Line2"),
        };
        string[] dates = ["i.invoice_date", "i.service_date", "i.service_period_start", "i.service_period_end", "i.due_date", "i.valid_until"];

        var where = new StringBuilder();
        for (var n = 0; n < terms.Count; n++)
        {
            var term = terms[n];
            var p = $"@search{n}";
            parameters.Add(p[1..], sql.LikeContains(term.Text));
            var any = new List<string>();
            any.AddRange(text.Select(e => $"{sql.SearchText(e)} LIKE {p} ESCAPE '\\'"));
            any.Add($"EXISTS (SELECT 1 FROM {sql.InvoiceLines} l WHERE l.invoice_id = i.id AND " +
                    $"({sql.SearchText("l.name")} LIKE {p} ESCAPE '\\' OR {sql.SearchText("l.description")} LIKE {p} ESCAPE '\\'))");
            if (term.DatePattern is not null)
            {
                parameters.Add($"searchDate{n}", term.DatePattern);
                any.AddRange(dates.Select(d => $"{d} LIKE @searchDate{n}"));
            }
            if (term.Amount is not null)
            {
                parameters.Add($"searchAmount{n}", term.Amount);
                any.Add($"{sql.TrimDecimal("i.gross_total")} = @searchAmount{n}");
            }
            where.Append($"\n  AND ({string.Join("\n       OR ", any)})");
        }
        return where.ToString();
    }

    [GeneratedRegex(@"^(\d{1,2})\.(\d{1,2})\.(\d{2}|\d{4})$")]
    private static partial Regex FullDate();

    [GeneratedRegex(@"^(\d{1,2})\.(\d{1,2})\.$")]
    private static partial Regex DayMonth();

    [GeneratedRegex(@"^(\d{1,2})\.(\d{4})$")]
    private static partial Regex MonthYear();

    [GeneratedRegex(@"^(19|2\d)\d{2}$")]
    private static partial Regex Year();

    [GeneratedRegex(@"^(\d{1,3}(\.\d{3})+|\d+)(,\d{1,2})?$")]
    private static partial Regex GermanAmount();
}
