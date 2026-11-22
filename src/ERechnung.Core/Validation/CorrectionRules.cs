using System.Globalization;
using ERechnung.Core.Calculation;
using ERechnung.Core.Model;

namespace ERechnung.Core.Validation;

/// <summary>
/// Prüfregeln für Korrekturen und Stornos mit festem Bezug auf eine Rechnung dieses Programms
/// (Entscheidung Phase 5, 3a). Korrekturen zu Altrechnungen (ohne Bezug) werden nicht geprüft.
/// <para>Beträge werden je Steuergruppe (Kategorie + Satz) brutto verglichen: Die Summe aller finalisierten
/// Korrekturen darf das Brutto der Ursprungsrechnung in keiner Gruppe übersteigen.</para>
/// </summary>
public static class CorrectionRules
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    /// <param name="correction">Die zu prüfende Korrektur (Entwurf).</param>
    /// <param name="original">Ursprungsrechnung; <c>null</c>, wenn sie nicht (mehr) gefunden wurde.</param>
    /// <param name="priorCorrections">Bereits finalisierte Korrekturen/Stornos dieser Rechnung (ohne die zu prüfende).</param>
    public static IReadOnlyList<ValidationIssue> Validate(Invoice correction, Invoice? original, IReadOnlyList<Invoice> priorCorrections)
    {
        var issues = new List<ValidationIssue>();
        void Error(string field, string message) => issues.Add(new ValidationIssue(field, message));

        if (correction.Kind != InvoiceKind.Correction || correction.CorrectedInvoiceId is null) return issues;
        if (original is null)
        {
            Error(nameof(Invoice.CorrectedInvoiceId), "Die Ursprungsrechnung wurde nicht gefunden.");
            return issues;
        }
        if (original.Status == InvoiceStatus.Draft || original.Kind != InvoiceKind.Invoice)
            Error(nameof(Invoice.CorrectedInvoiceId), "Korrigiert werden können nur finalisierte Rechnungen (keine Korrekturen).");
        if (original.SenderId != correction.SenderId)
            Error(nameof(Invoice.SenderId), "Die Absendefirma muss die der Ursprungsrechnung sein.");

        var prior = priorCorrections.Where(p => p.Id != correction.Id && p.Status != InvoiceStatus.Draft).ToList();
        var number = original.Number ?? "";

        if (prior.Any(p => p.IsCancellation))
        {
            Error(nameof(Invoice.CorrectedInvoiceId), $"Rechnung {number} ist bereits storniert.");
            return issues;
        }

        if (correction.IsCancellation)
        {
            if (prior.Count > 0)
                Error(nameof(Invoice.CorrectedInvoiceId),
                    $"Rechnung {number} wurde bereits teilweise korrigiert – ein Storno ist nicht mehr möglich. Bitte den Restbetrag per Rechnungskorrektur ausgleichen.");
            if (!SameLines(correction.Lines, original.Lines))
                Error(nameof(Invoice.Lines), "Ein Storno muss alle Positionen der Ursprungsrechnung unverändert enthalten.");
            return issues;
        }

        // Teilkorrektur: je Steuergruppe höchstens den Restbetrag
        var originalGroups = Groups(original);
        var priorGroups = prior.SelectMany(Groups).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        foreach (var (key, gross) in Groups(correction))
        {
            if (!originalGroups.TryGetValue(key, out var originalGross))
            {
                Error(nameof(Invoice.Lines), $"{Label(key)} kommt in Rechnung {number} nicht vor – eine Korrektur muss die Steuersätze der Ursprungsrechnung verwenden.");
                continue;
            }
            var remaining = originalGross - priorGroups.GetValueOrDefault(key);
            if (gross > remaining)
                Error(nameof(Invoice.Lines),
                    $"{Label(key)}: Die Korrektur ({Euro(gross)}) übersteigt den noch nicht korrigierten Betrag von Rechnung {number} ({Euro(remaining)}).");
        }
        return issues;
    }

    /// <summary>Noch nicht korrigierter Bruttobetrag der Rechnung.</summary>
    public static decimal Remaining(Invoice original, IEnumerable<Invoice> priorCorrections) =>
        InvoiceCalculator.Calculate(original.Lines).GrossTotal
        - priorCorrections.Where(p => p.Status != InvoiceStatus.Draft).Sum(p => InvoiceCalculator.Calculate(p.Lines).GrossTotal);

    private static Dictionary<(TaxCategory Category, decimal Rate), decimal> Groups(Invoice invoice) =>
        InvoiceCalculator.Calculate(invoice.Lines).TaxBreakdowns
            .GroupBy(t => (t.Category, t.Rate))
            .ToDictionary(g => g.Key, g => g.Sum(t => t.Gross));

    private static bool SameLines(IReadOnlyList<InvoiceLine> a, IReadOnlyList<InvoiceLine> b) =>
        a.Count == b.Count && a.Zip(b).All(p =>
            p.First.Name == p.Second.Name && p.First.Quantity == p.Second.Quantity && p.First.UnitKey == p.Second.UnitKey
            && p.First.GrossUnitPrice == p.Second.GrossUnitPrice && p.First.TaxCategory == p.Second.TaxCategory
            && p.First.TaxRate == p.Second.TaxRate);

    private static string Label((TaxCategory Category, decimal Rate) key) =>
        key.Category == TaxCategory.S ? $"Steuersatz {key.Rate.ToString("0.##", De)} %" : TaxTexts.Label(key.Category);

    private static string Euro(decimal v) => v.ToString("N2", De) + " €";
}
