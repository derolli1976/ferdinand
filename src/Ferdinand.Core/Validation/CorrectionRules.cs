using System.Globalization;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;

namespace Ferdinand.Core.Validation;

/// <summary>
/// Prüfregeln für Korrekturen und Stornos mit festem Bezug auf eine Rechnung dieses Programms. Korrekturen zu
/// Altrechnungen (ohne Bezug) werden nicht geprüft, da deren Beträge dem Programm nicht bekannt sind.
/// <para>Beträge werden je Steuergruppe (Kategorie + Satz) brutto verglichen: Die Summe aller finalisierten
/// Korrekturen darf das Brutto der Ursprungsrechnung in keiner Gruppe übersteigen. Eine Korrektur verwendet stets die
/// Preisart der Ursprungsrechnung (brutto oder netto), damit die Beträge vergleichbar bleiben.</para>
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
        if (original.Status == InvoiceStatus.Draft || original.Kind != InvoiceKind.Invoice || original.DocumentType != DocumentType.Invoice)
            Error(nameof(Invoice.CorrectedInvoiceId), "Korrigiert werden können nur finalisierte Rechnungen (keine Korrekturen).");
        if (original.SenderId != correction.SenderId)
            Error(nameof(Invoice.SenderId), "Die Absendefirma muss die der Ursprungsrechnung sein.");
        if (original.PriceMode != correction.PriceMode)
            Error(nameof(Invoice.PriceMode), $"Die Korrektur muss wie Rechnung {original.Number} mit {PriceTexts.Plural(original.PriceMode)} erfasst werden.");

        // Bezug (BT-25/26) muss der Ursprungsrechnung entsprechen; beim Finalisieren wird er zusätzlich daraus übernommen
        var number = original.Number ?? "";
        if (correction.CorrectedInvoiceNumber?.Trim() != original.Number?.Trim())
            Error(nameof(Invoice.CorrectedInvoiceNumber), $"Die Nummer der Ursprungsrechnung muss „{number}“ lauten.");
        if (correction.CorrectedInvoiceDate != original.InvoiceDate)
            Error(nameof(Invoice.CorrectedInvoiceDate), $"Das Datum der Ursprungsrechnung muss der {Date(original.InvoiceDate)} sein.");
        if (correction.InvoiceDate < original.InvoiceDate)
            Error(nameof(Invoice.InvoiceDate), $"Das Datum der Korrektur darf nicht vor dem Datum der Ursprungsrechnung ({Date(original.InvoiceDate)}) liegen.");

        // Ein Storno hebt die Rechnung gegenüber demselben Empfänger auf. Bei einer Teilkorrektur ist ein abweichender
        // Name (z. B. Umfirmierung) zulässig, aber auffällig → Hinweis.
        if (correction.IsCancellation && !SameRecipient(correction.Recipient, original.Recipient))
            Error("Recipient", "Ein Storno muss an denselben Empfänger (Name, Anschrift, USt-IdNr.) gehen wie die Ursprungsrechnung.");
        else if (!correction.IsCancellation
                 && !string.Equals(correction.Recipient.Address.Name.Trim(), original.Recipient.Address.Name.Trim(), StringComparison.OrdinalIgnoreCase))
            issues.Add(new ValidationIssue("Recipient.Address.Name",
                $"Der Empfänger weicht von der Ursprungsrechnung ab („{original.Recipient.Address.Name.Trim()}“) – bitte prüfen (z. B. Umfirmierung).",
                IssueSeverity.Warning));

        issues.AddRange(ValidateBalance(correction, original, priorCorrections));
        return issues;
    }

    /// <summary>
    /// Nur der Bestand: bereits storniert, Storno nach Teilkorrektur, Storno vollständig, Betragsgrenze je Steuergruppe.
    /// Wird beim Finalisieren in der Sperr-Transaktion erneut geprüft (gleichzeitige Korrekturen).
    /// </summary>
    public static IReadOnlyList<ValidationIssue> ValidateBalance(Invoice correction, Invoice original, IReadOnlyList<Invoice> priorCorrections)
    {
        var issues = new List<ValidationIssue>();
        void Error(string field, string message) => issues.Add(new ValidationIssue(field, message));

        if (correction.Kind != InvoiceKind.Correction || correction.CorrectedInvoiceId is null) return issues;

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
            if (correction.PriceMode != original.PriceMode || !SameLines(correction.Lines, original.Lines))
                Error(nameof(Invoice.Lines), "Ein Storno muss alle Positionen der Ursprungsrechnung unverändert enthalten.");
            return issues;
        }

        // Teilkorrektur: je Steuergruppe höchstens den Restbetrag
        Dictionary<(TaxCategory Category, decimal Rate), decimal> correctionGroups;
        try
        {
            correctionGroups = Groups(correction);
        }
        catch (OverflowException)
        {
            Error(nameof(Invoice.Lines), "Die Beträge der Korrektur sind zu groß.");
            return issues;
        }
        var originalGroups = Groups(original);
        var priorGroups = prior.SelectMany(Groups).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        foreach (var (key, gross) in correctionGroups)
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

    private static bool SameRecipient(Recipient a, Recipient b) =>
        a.Address == b.Address && NormalizedVatId(a.VatId) == NormalizedVatId(b.VatId);

    private static string NormalizedVatId(string? vatId) => string.IsNullOrWhiteSpace(vatId) ? "" : VatIdFormat.Normalize(vatId);

    private static string Date(DateOnly d) => d.ToString("dd.MM.yyyy", De);

    /// <summary>
    /// Korrekturstand einer Rechnung aus ihren finalisierten Korrekturen (Entwürfe zählen nicht): keine → <see cref="CorrectionState.None"/>;
    /// ein Storno darunter → <see cref="CorrectionState.Cancelled"/>; Summe der Korrekturbeträge (brutto) mindestens so hoch
    /// wie das Brutto der Ursprungsrechnung → <see cref="CorrectionState.FullyCorrected"/>; sonst
    /// <see cref="CorrectionState.Partial"/>.
    /// </summary>
    /// <param name="finalCorrections">Anzahl der finalisierten Korrekturen und Stornos.</param>
    /// <param name="anyCancellation">Mindestens eine davon ist ein Storno.</param>
    /// <param name="originalGross">Bruttobetrag der Ursprungsrechnung.</param>
    /// <param name="correctedGross">Summe der Bruttobeträge aller finalisierten Korrekturen.</param>
    public static CorrectionState StateOf(long finalCorrections, bool anyCancellation, decimal originalGross, decimal correctedGross)
    {
        if (finalCorrections == 0) return CorrectionState.None;
        if (anyCancellation) return CorrectionState.Cancelled;
        return correctedGross >= originalGross ? CorrectionState.FullyCorrected : CorrectionState.Partial;
    }

    /// <summary>Noch nicht korrigierter Bruttobetrag der Rechnung.</summary>
    public static decimal Remaining(Invoice original, IEnumerable<Invoice> priorCorrections) =>
        InvoiceCalculator.Calculate(original).GrossTotal
        - priorCorrections.Where(p => p.Status != InvoiceStatus.Draft).Sum(p => InvoiceCalculator.Calculate(p).GrossTotal);

    private static Dictionary<(TaxCategory Category, decimal Rate), decimal> Groups(Invoice invoice) =>
        InvoiceCalculator.Calculate(invoice).TaxBreakdowns
            .GroupBy(t => (t.Category, t.Rate))
            .ToDictionary(g => g.Key, g => g.Sum(t => t.Gross));

    private static bool SameLines(IReadOnlyList<InvoiceLine> a, IReadOnlyList<InvoiceLine> b) =>
        a.Count == b.Count && a.Zip(b).All(p =>
            p.First.Name == p.Second.Name && p.First.Quantity == p.Second.Quantity && p.First.UnitKey == p.Second.UnitKey
            && p.First.UnitPrice == p.Second.UnitPrice && p.First.TaxCategory == p.Second.TaxCategory
            && p.First.TaxRate == p.Second.TaxRate);

    private static string Label((TaxCategory Category, decimal Rate) key) =>
        key.Category == TaxCategory.S ? $"Steuersatz {key.Rate.ToString("0.##", De)} %" : TaxTexts.Label(key.Category);

    private static string Euro(decimal v) => v.ToString("N2", De) + " €";
}
