using Ferdinand.Core.Model;

namespace Ferdinand.Core.Calculation;

/// <summary>Berechnete Werte einer Position.</summary>
/// <param name="Amount">
/// Positionswert in der Preisart der Rechnung = round(Menge × Einzelpreis): brutto bei <see cref="PriceMode.Gross"/>,
/// netto bei <see cref="PriceMode.Net"/>. So steht er in der Spalte „Gesamt“ von PDF und Maske.
/// </param>
/// <param name="Net">Positionswert netto (BT-131); bei Bruttopreisen aus der Steuergruppe verteilt.</param>
/// <param name="NetPrice">Nettopreis (BT-146), max. 4 Nachkommastellen, bezogen auf <paramref name="BasisQuantity"/>.</param>
/// <param name="BasisQuantity">Basismenge (BT-149) in UN/ECE-Einheiten.</param>
/// <param name="BilledQuantity">Abgerechnete Menge (BT-129) in UN/ECE-Einheiten.</param>
public sealed record LineCalculation(
    decimal Amount, decimal Net, decimal NetPrice, decimal BasisQuantity, decimal BilledQuantity,
    string UneceCode, TaxCategory Category, decimal Rate);

/// <summary>Eine Zeile der Umsatzsteueraufschlüsselung (BG-23). <c>Gross</c> = Netto + Steuer der Gruppe (bei Bruttopreisen: erfasstes Brutto).</summary>
public sealed record TaxBreakdown(
    TaxCategory Category, decimal Rate, decimal Gross, decimal Net, decimal Tax, string? ExemptionReason);

/// <param name="PriceMode">Preisart, mit der gerechnet wurde.</param>
/// <param name="GrossTotal">Bruttosumme = Zahlbetrag (bei Bruttopreisen: Summe der Bruttopositionen).</param>
/// <param name="NetTotal">Summe netto (BT-106 = BT-109).</param>
/// <param name="TaxTotal">Summe USt (BT-110).</param>
/// <param name="GrandTotal">Netto + USt (BT-112).</param>
/// <param name="RoundingAmount">Rundungsbetrag (BT-114) = Zahlbetrag − BT-112; bei Nettopreisen immer 0.</param>
/// <param name="DuePayable">Zahlbetrag (BT-115).</param>
public sealed record InvoiceCalculation(
    IReadOnlyList<LineCalculation> Lines,
    IReadOnlyList<TaxBreakdown> TaxBreakdowns,
    decimal GrossTotal, decimal NetTotal, decimal TaxTotal, decimal GrandTotal,
    decimal RoundingAmount, decimal DuePayable,
    PriceMode PriceMode = PriceMode.Gross);

/// <summary>
/// Rechnet die erfassten Positionen in die netto-basierte Darstellung von EN 16931 um.
/// <para>
/// <b>Bruttopreise</b>: Je Steuergruppe wird ein Netto gesucht, für das
/// <c>Netto + round(Netto × Satz) = Brutto</c> gilt. Existiert keins, wird die Steuer
/// BR-CO-17-konform aus dem Netto berechnet und die Differenz über BT-114 ausgeglichen,
/// sodass der Zahlbetrag exakt dem erfassten Brutto entspricht.
/// </para>
/// <para>
/// <b>Nettopreise</b>: Positionsnetto = round(Menge × Preis), Steuer je Gruppe =
/// round(Gruppennetto × Satz), Zahlbetrag = Netto + Steuer – ohne Rundungsbetrag.
/// </para>
/// </summary>
public static class InvoiceCalculator
{
    /// <summary>Maximale Nachkommastellen für Preise im XML.</summary>
    public const int PriceDecimals = 4;

    /// <summary>Berechnet eine Rechnung in ihrer gespeicherten Preisart.</summary>
    public static InvoiceCalculation Calculate(Invoice invoice) => Calculate(invoice.Lines, invoice.PriceMode);

    public static InvoiceCalculation Calculate(IReadOnlyList<InvoiceLine> lines, PriceMode priceMode = PriceMode.Gross)
    {
        var amount = lines.Select(l => Money.Round2(l.Quantity * l.UnitPrice)).ToArray();
        var net = priceMode == PriceMode.Net ? amount.ToArray() : new decimal[lines.Count];
        var breakdowns = new List<TaxBreakdown>();

        var groups = lines
            .Select((line, index) => (line, index))
            .GroupBy(x => (x.line.TaxCategory, Rate: x.line.TaxCategory == TaxCategory.S ? x.line.TaxRate : 0m))
            .OrderBy(g => g.Key.TaxCategory)
            .ThenByDescending(g => g.Key.Rate);

        foreach (var group in groups)
        {
            var items = group.ToList();
            decimal groupGross, groupNet, groupTax;
            if (priceMode == PriceMode.Net)
            {
                groupNet = items.Sum(x => amount[x.index]);
                groupTax = TaxOf(groupNet, group.Key.Rate);
                groupGross = groupNet + groupTax;
            }
            else
            {
                groupGross = items.Sum(x => amount[x.index]);
                (groupNet, groupTax) = SplitGross(groupGross, group.Key.Rate);
                DistributeNet(items.Select(x => x.index).ToList(), amount, groupGross, groupNet, net);
            }

            // EN 16931 erlaubt nur eine Aufschlüsselung je Kategorie+Satz: unterschiedliche Befreiungsgründe zusammenführen
            var reasons = items.Select(x => x.line.ExemptionReason?.Trim())
                .Where(r => !string.IsNullOrEmpty(r)).Distinct().ToList();
            var reason = reasons.Count == 0 ? null : string.Join("; ", reasons);
            breakdowns.Add(new TaxBreakdown(group.Key.TaxCategory, group.Key.Rate, groupGross, groupNet, groupTax,
                group.Key.TaxCategory == TaxCategory.S ? null : reason));
        }

        var lineResults = lines.Select((l, i) =>
        {
            var unit = Units.Find(l.UnitKey) ?? Units.Piece;
            var billed = l.Quantity * unit.Factor;
            // Nettopreise: Der erfasste Preis ist schon BT-146 und steht so auch im PDF; die Nachrechnung geht per
            // Konstruktion auf (Positionsnetto = round2(Menge × Preis)). Zurückgerechnet wird nur bei Bruttopreisen.
            var (price, basis) = priceMode == PriceMode.Net && billed > 0m && Money.DecimalPlaces(l.UnitPrice) <= PriceDecimals
                ? (l.UnitPrice, unit.Factor)
                : PriceFor(net[i], billed, unit.Factor);
            var rate = l.TaxCategory == TaxCategory.S ? l.TaxRate : 0m;
            return new LineCalculation(amount[i], net[i], price, basis, billed, unit.UneceCode, l.TaxCategory, rate);
        }).ToList();

        var netTotal = breakdowns.Sum(b => b.Net);
        var taxTotal = breakdowns.Sum(b => b.Tax);
        var grandTotal = netTotal + taxTotal;
        // Bruttopreise: Zahlbetrag = erfasstes Brutto (Ausgleich über BT-114); Nettopreise: Zahlbetrag = Netto + USt
        var grossTotal = priceMode == PriceMode.Net ? grandTotal : amount.Sum();
        return new InvoiceCalculation(lineResults, breakdowns, grossTotal, netTotal, taxTotal, grandTotal,
            RoundingAmount: grossTotal - grandTotal, DuePayable: grossTotal, priceMode);
    }

    /// <summary>
    /// Zerlegt einen Bruttobetrag in Netto und Steuer, sodass <c>Steuer = round(Netto × Satz)</c> (BR-CO-17) gilt.
    /// Netto + Steuer weicht dann höchstens um 0,01 vom Brutto ab.
    /// </summary>
    public static (decimal Net, decimal Tax) SplitGross(decimal gross, decimal ratePercent)
    {
        if (ratePercent == 0m) return (gross, 0m);

        var tax0 = Money.Round2(gross * ratePercent / (100m + ratePercent));
        var net0 = gross - tax0;
        foreach (var candidate in new[] { net0, net0 - 0.01m, net0 + 0.01m })
        {
            if (candidate + TaxOf(candidate, ratePercent) == gross)
                return (candidate, gross - candidate);
        }
        return (net0, TaxOf(net0, ratePercent));
    }

    public static decimal TaxOf(decimal net, decimal ratePercent) => Money.Round2(net * ratePercent / 100m);

    /// <summary>Verteilt das Gruppennetto proportional zum Brutto; Cent-Rest auf die größte Position (BR-CO-10).</summary>
    private static void DistributeNet(List<int> indexes, decimal[] gross, decimal groupGross, decimal groupNet, decimal[] net)
    {
        decimal assigned = 0m;
        foreach (var i in indexes)
        {
            net[i] = groupGross == 0m ? 0m : Money.Round2(gross[i] * groupNet / groupGross);
            assigned += net[i];
        }
        var largest = indexes.OrderByDescending(i => gross[i]).ThenBy(i => i).First();
        net[largest] += groupNet - assigned;
    }

    /// <summary>
    /// Bestimmt Nettopreis und Basismenge so, dass <c>round2(Preis × Menge / Basis) = Netto</c>
    /// mit höchstens <see cref="PriceDecimals"/> Nachkommastellen gilt. Ausgehend von der natürlichen
    /// Basis der Einheit wird die Basis in Zehnerpotenzen erhöht; als Rückfallebene dient
    /// Basis = Menge und Preis = Netto (exakt per Konstruktion).
    /// </summary>
    public static (decimal NetPrice, decimal BasisQuantity) PriceFor(decimal net, decimal billedQuantity, decimal naturalBasis)
    {
        if (billedQuantity <= 0m) return (0m, naturalBasis);

        var basis = naturalBasis;
        for (int k = 0; k <= 6; k++, basis *= 10m)
        {
            var price = Money.Round(net * basis / billedQuantity, PriceDecimals);
            if (Money.Round2(price * billedQuantity / basis) == net)
                return (price, basis);
        }
        return (net, billedQuantity);
    }
}
