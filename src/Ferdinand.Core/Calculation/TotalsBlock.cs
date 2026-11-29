using System.Globalization;
using Ferdinand.Core.Model;

namespace Ferdinand.Core.Calculation;

/// <summary>Art einer Zeile des Summenblocks (für Beschriftungen und Gestaltung im PDF).</summary>
public enum TotalLineKind { Net, Tax, Subtotal, Rounding, Final }

/// <summary>Zeile des Summenblocks: Bezeichnung, Betrag, fett (Endbetrag), Trennlinie darüber.</summary>
/// <param name="Rate">Steuersatz einer Steuerzeile.</param>
public sealed record TotalLine(string Label, decimal Amount, bool Bold = false, bool LineAbove = false,
    TotalLineKind Kind = TotalLineKind.Net, decimal? Rate = null);

/// <summary>
/// Summenblock einer Rechnung – eine Quelle für das PDF und die Rechnungsmaske, damit beide dieselben Zeilen in
/// derselben Reihenfolge zeigen.
/// <list type="bullet">
/// <item>Nettopreise: Nettobetrag, zzgl. USt je Satz, Gesamtbetrag.</item>
/// <item>Bruttopreise: Gesamtbetrag, darin enthaltene USt je Satz, Nettobetrag.</item>
/// <item>Bruttopreise mit Rundungsdifferenz (BT-114): vom Netto aufgebaut, damit die Zeilen rechnerisch aufgehen –
/// Nettobetrag, zzgl. USt, Summe, Rundungsdifferenz, Zahlbetrag.</item>
/// </list>
/// Steuerzeilen gibt es nur für die Kategorie S; bei Korrekturen heißt der Endbetrag „Korrekturbetrag“ bzw.
/// „Stornobetrag“ (<see cref="CorrectionTexts.TotalLabel"/>).
/// </summary>
public static class TotalsBlock
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public static IReadOnlyList<TotalLine> Lines(Invoice invoice, InvoiceCalculation calc)
    {
        var lines = new List<TotalLine>();
        var standard = calc.TaxBreakdowns.Where(t => t.Category == TaxCategory.S).ToList();
        void AddTaxes(string prefix) => lines.AddRange(standard.Select(t => new TotalLine($"{prefix} {t.Rate.ToString("0.##", De)} % USt", t.Tax, Kind: TotalLineKind.Tax, Rate: t.Rate)));

        if (invoice.PriceMode == PriceMode.Net)
        {
            if (standard.Count > 0)
            {
                lines.Add(new("Nettobetrag", calc.NetTotal));
                AddTaxes("zzgl.");
            }
            lines.Add(new(CorrectionTexts.TotalLabel(invoice, withRounding: false), calc.DuePayable, Bold: true, LineAbove: standard.Count > 0, Kind: TotalLineKind.Final));
        }
        else if (calc.RoundingAmount == 0m)
        {
            lines.Add(new(CorrectionTexts.TotalLabel(invoice, withRounding: false), calc.DuePayable, Bold: true, Kind: TotalLineKind.Final));
            AddTaxes("darin enthalten");
            if (standard.Count > 0) lines.Add(new("Nettobetrag", calc.NetTotal));
        }
        else
        {
            lines.Add(new("Nettobetrag", calc.NetTotal));
            AddTaxes("zzgl.");
            lines.Add(new("Summe", calc.GrandTotal, LineAbove: true, Kind: TotalLineKind.Subtotal));
            lines.Add(new("Rundungsdifferenz", calc.RoundingAmount, Kind: TotalLineKind.Rounding));
            lines.Add(new(CorrectionTexts.TotalLabel(invoice, withRounding: true), calc.DuePayable, Bold: true, LineAbove: true, Kind: TotalLineKind.Final));
        }
        return lines;
    }
}
