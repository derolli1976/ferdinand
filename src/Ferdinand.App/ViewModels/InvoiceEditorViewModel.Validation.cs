using Ferdinand.App.Services;
using Ferdinand.Application;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using static Ferdinand.App.ViewModels.InputText;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Rechnungsmaske – Rechnen und Prüfen: Rechnung aus den Feldern bauen, Summen, Fehler und Hinweise, Prüfung der
/// Rechnungsnummer.
/// </summary>
public sealed partial class InvoiceEditorViewModel
{
    /// <summary>Meldung, wenn Beträge den Zahlenbereich sprengen (statt des allgemeinen Fehlerdialogs).</summary>
    public const string AmountTooLarge = "Betrag zu groß – bitte Menge und Einzelpreis prüfen.";

    /// <summary>Meldung bei leerem Rechnungsdatum (früher still durch heute ersetzt).</summary>
    public const string InvoiceDateMissing = "Rechnungsdatum fehlt.";

    // Nicht bei jedem Tastendruck die Datenbank fragen: Das Fenster ruft CheckNumber entprellt auf (mit der Vorschau)
    partial void OnNumberChanged(string value) => _numberIssue = null;

    /// <summary>
    /// Prüft, ob die Rechnungsnummer für die Absendefirma schon vergeben ist oder denselben Dateinamen in der Ablage
    /// ergibt wie eine andere Rechnung (Datenbankabfrage). Wird entprellt nach Eingaben, beim Wechsel der
    /// Absendefirma und vor dem Finalisieren aufgerufen.
    /// </summary>
    public void CheckNumber(bool recalculate = true)
    {
        var issue = SelectedSender is null || string.IsNullOrWhiteSpace(Number) || InvoiceDate is null
            ? null
            : _services.Workflow.NumberIssue(SelectedSender, new Invoice
            {
                Id = InvoiceId ?? 0, SenderId = SelectedSender.Id, Number = Number, DocumentType = DocumentType,
                InvoiceDate = DateOnly.FromDateTime(InvoiceDate.Value),
            });
        if (issue?.Message == _numberIssue?.Message) return;
        _numberIssue = issue;
        if (recalculate && !_loading) Recalculate();
    }

    /// <summary>Summen, Positionsbeträge, Fehler und Hinweise zum aktuellen Stand neu bestimmen.</summary>
    public void Recalculate()
    {
        var errors = new List<string>();
        var invoice = BuildInvoice(errors);
        try
        {
            Recalculate(invoice, errors);
        }
        catch (OverflowException)
        {
            // Sehr große Mengen/Preise: Summen nicht darstellbar – als Prüfmeldung zeigen, Status nicht „bereit“
            foreach (var line in Lines) line.LineTotal = "";
            Totals.Clear();
            Issues.Clear();
            Warnings.Clear();
            foreach (var e in errors) Issues.Add(e);
            Issues.Add(AmountTooLarge);
        }
        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(StatusText));
    }

    private void Recalculate(Invoice invoice, List<string> errors)
    {
        var calc = InvoiceCalculator.Calculate(invoice);

        int index = 0;
        foreach (var line in Lines)
            line.LineTotal = line.IsEmpty || index >= calc.Lines.Count ? "" : De.Euro(calc.Lines[index++].Amount);

        Totals.Clear();
        foreach (var row in TotalRows.For(invoice, calc)) Totals.Add(row);

        // erst vollständig prüfen, dann übernehmen – eine OverflowException darf keine halbe Liste hinterlassen
        var issues = new List<string>(errors);
        var warnings = new List<string>();
        if (errors.Count == 0)
        {
            var checks = new List<ValidationIssue>();
            if (SelectedSender is null) issues.Add("Bitte eine Absendefirma wählen.");
            else checks.AddRange(InvoiceValidator.Validate(invoice, SelectedSender, DateOnly.FromDateTime(DateTime.Today)));
            if (_numberIssue is not null) checks.Add(_numberIssue);
            if (IsLinkedCorrection) checks.AddRange(CorrectionRules.Validate(invoice, _original, _priorCorrections));
            checks.AddRange(PriceModeWarnings());
            if (ExtraChecks is { } extra) checks.AddRange(extra(invoice));
            // Fehler blockieren, Hinweise nur anzeigen
            issues.AddRange(checks.Where(i => i.IsError).Select(i => i.Message));
            warnings.AddRange(checks.Where(i => i.IsWarning).Select(i => i.Message));
        }
        // Überlauf/Überlappung aus der letzten Vorschau – verhindern das Finalisieren
        issues.AddRange(_layoutProblems);
        if (_layoutProblem is not null) issues.Add(InvoiceWorkflow.LayoutUnusable(_layoutProblem));

        Issues.Clear();
        foreach (var issue in issues) Issues.Add(issue);
        Warnings.Clear();
        foreach (var warning in warnings) Warnings.Add(warning);
    }

    /// <summary>Hinweise zur Preisart: nach einem Wechsel durch die Absendefirma und bei abweichender Firmeneinstellung.</summary>
    private IEnumerable<ValidationIssue> PriceModeWarnings()
    {
        if (_priceEntries.AnyDifferentFrom(PriceMode))
            yield return new(nameof(PriceMode),
                $"Die Absendefirma arbeitet mit {PriceTexts.Plural(PriceMode)} – die eingegebenen Einzelpreise gelten jetzt als {PriceTexts.Adjective(PriceMode)}. Bitte prüfen.",
                IssueSeverity.Warning);
        else if (SelectedSender is { } sender && sender.PriceMode != PriceMode && !IsLinkedCorrection)
            yield return new(nameof(PriceMode),
                $"Dieser Entwurf wurde mit {PriceTexts.Plural(PriceMode)} erfasst; die Absendefirma ist inzwischen auf {PriceTexts.Plural(sender.PriceMode)} eingestellt. " +
                "Der Entwurf bleibt bei seiner Preisart.",
                IssueSeverity.Warning);
    }

    /// <summary>
    /// Rechnung bzw. Angebot aus den Feldern; Eingabefehler (z. B. ungültige Zahlen) landen in <paramref name="errors"/>.
    /// Felder, die zur Belegart nicht gehören, bleiben leer – auch wenn die (ausgeblendeten) Eingaben Werte haben.
    /// </summary>
    public Invoice BuildInvoice(List<string> errors)
    {
        // Alle Texte still von Steuerzeichen bereinigen (z. B. U+000B aus Word) – im XML nicht zulässig
        if (InvoiceDate is null) errors.Add(InvoiceDateMissing);
        Address? delivery = HasDeliveryAddress
            ? new Address { Name = Text(DeliveryName), Street = Text(DeliveryStreet), Postcode = Text(DeliveryPostcode), City = Text(DeliveryCity), CountryCode = Text(DeliveryCountry).ToUpperInvariant() }
            : null;

        return new Invoice
        {
            Id = InvoiceId ?? 0,
            DocumentType = DocumentType,
            Kind = IsCorrection ? InvoiceKind.Correction : InvoiceKind.Invoice,
            PriceMode = PriceMode,
            SenderId = SelectedSender?.Id ?? 0,
            RecipientId = RecipientId,
            Recipient = new Recipient
            {
                Id = RecipientId ?? 0,
                CustomerNumber = CustomerNumbers.Normalize(RecipientCustomerNumber),
                Address = new Address
                {
                    Name = Text(RecipientName), Line2 = OrNull(RecipientLine2), Street = Text(RecipientStreet),
                    Postcode = Text(RecipientPostcode), City = Text(RecipientCity), CountryCode = Text(RecipientCountry).ToUpperInvariant(),
                },
                VatId = OrNull(RecipientVatId),
                ElectronicAddress = OrNull(RecipientEmail),
                DefaultContact = OrNull(ContactPerson),
            },
            DeliveryAddress = delivery,
            Number = OrNull(Number),
            // leer → Fehler (siehe oben); der Platzhalter dient nur Vorschau und Summen
            InvoiceDate = De.ToDateOnly(InvoiceDate) ?? DateOnly.FromDateTime(DateTime.Today),
            // Angebot: kein Leistungsdatum und keine Fälligkeit
            ServiceDate = UseServicePeriod || IsOffer ? null : De.ToDateOnly(ServiceDate),
            ServicePeriodStart = UseServicePeriod && !IsOffer ? De.ToDateOnly(ServicePeriodStart) : null,
            ServicePeriodEnd = UseServicePeriod && !IsOffer ? De.ToDateOnly(ServicePeriodEnd) : null,
            DueDate = IsOffer ? null : De.ToDateOnly(DueDate),
            ValidUntil = IsOffer ? De.ToDateOnly(ValidUntil) : null,
            IntroText = IsOffer ? OrNull(IntroText) : null,
            OfferId = IsOffer ? null : _offerId,
            Offer = IsOffer ? null : _offer,
            OrderNumber = OrNull(OrderNumber),
            BuyerReference = OrNull(BuyerReference),
            SellerOrderReference = OrNull(SellerOrderReference),
            ContactPerson = OrNull(ContactPerson),
            CorrectedInvoiceId = IsCorrection ? CorrectedInvoiceId : null,
            IsCancellation = IsCorrection && IsCancellation,
            CorrectedInvoiceNumber = IsCorrection ? OrNull(CorrectedInvoiceNumber) : null,
            CorrectedInvoiceDate = IsCorrection ? De.ToDateOnly(CorrectedInvoiceDate) : null,
            PaymentTerms = OrNull(PaymentTerms),
            FreeText = OrNull(FreeText),
            Lines = Lines.Select(l => l.ToModel(errors)).OfType<InvoiceLine>().ToList(),
        };
    }
}
