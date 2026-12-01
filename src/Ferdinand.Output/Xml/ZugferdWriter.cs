using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using s2industries.ZUGFeRD;
using s2industries.ZUGFeRD.PDF;

namespace Ferdinand.Output.Xml;

/// <summary>
/// Erzeugt die strukturierten Rechnungsdaten (ZUGFeRD/Factur-X, CII, Profil EN 16931) und bettet sie in PDF/A-3 ein.
/// Kapselt die verwendete Bibliothek: ZUGFeRD-csharp 18.0.1 ist eingefroren (Support-Ende 30.11.2026) und über die Schnittstelle austauschbar.
/// </summary>
public interface IEInvoiceWriter
{
    byte[] CreateXml(Invoice invoice, SenderCompany sender, InvoiceCalculation calculation);

    /// <summary>Wandelt das sichtbare PDF in PDF/A-3 und bettet das XML ein.</summary>
    byte[] CreatePdfA3(byte[] visualPdf, Invoice invoice, SenderCompany sender, InvoiceCalculation calculation);
}

/// <summary>Implementierung mit ZUGFeRD-csharp (Apache-2.0).</summary>
public sealed class ZugferdCsharpWriter : IEInvoiceWriter
{
    private const ZUGFeRDVersion Version = ZUGFeRDVersion.Version23;
    private const Profile ProfileEn16931 = Profile.Comfort;

    public byte[] CreateXml(Invoice invoice, SenderCompany sender, InvoiceCalculation calculation)
    {
        var descriptor = BuildDescriptor(invoice, sender, calculation);
        using var ms = new MemoryStream();
        descriptor.Save(ms, Version, ProfileEn16931, ZUGFeRDFormats.CII);
        return ms.ToArray();
    }

    public byte[] CreatePdfA3(byte[] visualPdf, Invoice invoice, SenderCompany sender, InvoiceCalculation calculation)
    {
        var descriptor = BuildDescriptor(invoice, sender, calculation);
        using var source = new MemoryStream(visualPdf);
        using var target = new MemoryStream();
        InvoicePdfProcessor.SaveToPdf(target, Version, ProfileEn16931, ZUGFeRDFormats.CII, source, descriptor);
        return target.ToArray();
    }

    internal static InvoiceDescriptor BuildDescriptor(Invoice inv, SenderCompany sender, InvoiceCalculation calc)
    {
        if (string.IsNullOrWhiteSpace(inv.Number))
            throw new InvalidOperationException("Für die E-Rechnung ist eine Rechnungsnummer erforderlich.");

        var categories = inv.Lines.Select(l => l.TaxCategory).ToHashSet();
        bool notTaxable = categories.Contains(TaxCategory.O);

        var d = InvoiceDescriptor.CreateInvoice(inv.Number, Dt(inv.InvoiceDate), CurrencyCodes.EUR);
        d.Type = inv.Kind == InvoiceKind.Correction ? InvoiceType.CreditNote : InvoiceType.Invoice;

        // --- Verkäufer (BG-4) ---
        var s = sender.Address;
        LegalOrganization? legal = string.IsNullOrWhiteSpace(sender.CommercialRegister)
            ? null : new LegalOrganization(null, sender.CommercialRegister, s.Name); // BT-30
        d.SetSeller(s.Name, s.Postcode, s.City, s.Street, Country(s.CountryCode), legalOrganization: legal, addressLine3: s.Line2);
        // BR-O-02: bei "nicht steuerbar" keine USt-IdNr.
        if (!notTaxable && !string.IsNullOrWhiteSpace(sender.VatId))
            d.AddSellerTaxRegistration(VatIdFormat.Normalize(sender.VatId), TaxRegistrationSchemeID.VA);
        if (!string.IsNullOrWhiteSpace(sender.TaxNumber))
            d.AddSellerTaxRegistration(sender.TaxNumber, TaxRegistrationSchemeID.FC);
        if (!string.IsNullOrWhiteSpace(sender.ContactName) || !string.IsNullOrWhiteSpace(sender.ContactEmail) || !string.IsNullOrWhiteSpace(sender.ContactPhone))
            d.SetSellerContact(sender.ContactName, emailAddress: sender.ContactEmail, phoneno: sender.ContactPhone);
        if (!string.IsNullOrWhiteSpace(sender.ElectronicAddress))
            d.SetSellerElectronicAddress(sender.ElectronicAddress, ElectronicAddressSchemeIdentifiers.ElectronicMailSmtp);

        // --- Käufer (BG-7) ---
        var r = inv.Recipient;
        var a = r.Address;
        // Kundennummer als Käuferkennung (BT-46)
        d.SetBuyer(a.Name, a.Postcode, a.City, a.Street, Country(a.CountryCode),
            id: string.IsNullOrWhiteSpace(r.CustomerNumber) ? null : r.CustomerNumber.Trim(), addressLine3: a.Line2);
        var contact = inv.ContactPerson ?? r.DefaultContact;
        if (!string.IsNullOrWhiteSpace(contact)) d.SetBuyerContact(contact);
        if (!notTaxable && !string.IsNullOrWhiteSpace(r.VatId))
            d.AddBuyerTaxRegistration(VatIdFormat.Normalize(r.VatId), TaxRegistrationSchemeID.VA);
        if (!string.IsNullOrWhiteSpace(r.ElectronicAddress))
            d.SetBuyerElectronicAddress(r.ElectronicAddress, ElectronicAddressSchemeIdentifiers.ElectronicMailSmtp);

        // --- Lieferung (BG-13) ---
        // Immer schreiben: Pflicht bei innergemeinschaftlicher Lieferung (BR-IC-12), und ZUGFeRD-csharp 18.0.1 lässt
        // das Pflichtelement ApplicableHeaderTradeDelivery sonst weg, wenn nur ein Leistungszeitraum angegeben ist
        // (Schemafehler, gefunden durch den Integrationstest "zeitraum").
        var ship = inv.DeliveryAddress ?? a;
        d.ShipTo = new Party
        {
            Name = ship.Name, Street = ship.Street, Postcode = ship.Postcode, City = ship.City, Country = Country(ship.CountryCode),
            AddressLine3 = string.IsNullOrWhiteSpace(ship.Line2) ? null : ship.Line2.Trim(), // wie bei Käufer und Verkäufer
        };
        if (inv.ServiceDate is { } sd) d.ActualDeliveryDate = Dt(sd);
        if (inv.ServicePeriodStart is { } ps && inv.ServicePeriodEnd is { } pe) d.SetBillingPeriod(Dt(ps), Dt(pe));

        // --- Referenzen ---
        if (!string.IsNullOrWhiteSpace(inv.OrderNumber)) d.SetBuyerOrderReferenceDocument(inv.OrderNumber);
        if (!string.IsNullOrWhiteSpace(inv.BuyerReference)) d.ReferenceOrderNo = inv.BuyerReference; // BT-10
        if (!string.IsNullOrWhiteSpace(inv.SellerOrderReference))
            d.SellerOrderReferencedDocument = new SellerOrderReferencedDocument { ID = inv.SellerOrderReference }; // BT-14
        if (inv.Kind == InvoiceKind.Correction && !string.IsNullOrWhiteSpace(inv.CorrectedInvoiceNumber))
            d.AddInvoiceReferencedDocument(inv.CorrectedInvoiceNumber, inv.CorrectedInvoiceDate is { } cd ? Dt(cd) : null); // BT-25/26
        // Angebot, aus dem die Rechnung entstanden ist: EN 16931 hat dafür kein eigenes Feld (erst das Profil EXTENDED),
        // daher als zugehöriges Dokument (BG-24) mit Nummer (BT-122) und Beschreibung (BT-123)
        if (inv.Offer is { } offer)
            d.AddAdditionalReferencedDocument(offer.Number, AdditionalReferencedDocumentTypeCode.ReferenceDocument,
                name: $"{CorrectionTexts.Offer} vom {offer.Date.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)}");

        // --- Zahlung --- (bei Korrektur fließt Geld an den Kunden: keine Zahlungsanweisung auf unser Konto)
        if (inv.Kind != InvoiceKind.Correction)
        {
            d.SetPaymentMeans(PaymentMeansTypeCodes.SEPACreditTransfer);
            d.AddCreditorFinancialAccount(sender.Iban.Replace(" ", ""), sender.Bic?.Replace(" ", ""), bankName: sender.BankName);
        }
        if (!string.IsNullOrWhiteSpace(inv.PaymentTerms) || inv.DueDate is not null)
            d.AddTradePaymentTerms(inv.PaymentTerms?.Trim() ?? "", inv.DueDate is { } due ? Dt(due) : null);
        if (!string.IsNullOrWhiteSpace(inv.FreeText)) d.AddNote(inv.FreeText.Trim());

        // --- Positionen (BG-25) ---
        for (int i = 0; i < inv.Lines.Count; i++)
        {
            var line = inv.Lines[i];
            var lc = calc.Lines[i];
            d.AddTradeLineItem(
                lineID: (i + 1).ToString(),
                name: line.Name,
                netUnitPrice: lc.NetPrice,
                unitCode: Enum.Parse<QuantityCodes>(lc.UneceCode),
                description: string.IsNullOrWhiteSpace(line.Description) ? null : line.Description.Trim(),
                unitQuantity: lc.BasisQuantity == 1m ? null : lc.BasisQuantity,
                billedQuantity: lc.BilledQuantity,
                lineTotalAmount: lc.Net,
                taxType: TaxTypes.VAT,
                categoryCode: Category(lc.Category),
                taxPercent: lc.Rate);
        }

        // --- Umsatzsteuer (BG-23) ---
        foreach (var t in calc.TaxBreakdowns)
        {
            var code = TaxTexts.ExemptionReasonCode(t.Category);
            d.AddApplicableTradeTax(t.Net, t.Rate, t.Tax, TaxTypes.VAT, Category(t.Category),
                exemptionReasonCode: code is null ? null : Enum.Parse<TaxExemptionReasonCodes>(code.Replace('-', '_')),
                exemptionReason: t.Category == TaxCategory.S ? null : t.ExemptionReason);
        }

        // --- Summen (BG-22) ---
        d.SetTotals(
            lineTotalAmount: calc.NetTotal,
            chargeTotalAmount: 0m,
            allowanceTotalAmount: 0m,
            taxBasisAmount: calc.NetTotal,
            taxTotalAmount: calc.TaxTotal,
            grandTotalAmount: calc.GrandTotal,
            totalPrepaidAmount: 0m,
            duePayableAmount: calc.DuePayable,
            roundingAmount: calc.RoundingAmount == 0m ? null : calc.RoundingAmount);
        return d;
    }

    private static DateTime Dt(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);
    private static CountryCodes Country(string code) =>
        Enum.TryParse<CountryCodes>(code, out var c) && Enum.IsDefined(c)
            ? c : throw new DocumentGenerationException($"Ländercode „{code}“ ist ungültig.");
    private static TaxCategoryCodes Category(TaxCategory c) => Enum.Parse<TaxCategoryCodes>(c.ToString());
}
