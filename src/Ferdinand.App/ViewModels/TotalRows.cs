using Ferdinand.App.Services;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;

namespace Ferdinand.App.ViewModels;

/// <summary>Zeile des Summenblocks der Rechnungsmaske.</summary>
public sealed record TotalRow(string Label, string Amount, bool Bold = false);

/// <summary>Summenblock der Rechnungsmaske – dieselben Zeilen wie auf der Rechnung (<see cref="TotalsBlock"/>).</summary>
internal static class TotalRows
{
    public static IReadOnlyList<TotalRow> For(Invoice invoice, InvoiceCalculation calc) =>
        [.. TotalsBlock.Lines(invoice, calc).Select(l => new TotalRow(l.Label, De.Euro(l.Amount), l.Bold))];
}
