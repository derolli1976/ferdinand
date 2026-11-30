using System.Text;
using System.Xml.Linq;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Pdf;
using Ferdinand.Output.Xml;
using PdfSharp.Pdf.IO;
using static Ferdinand.TestSupport.Samples;

namespace Ferdinand.Output.Tests;

/// <summary>Angebot: Seite, PDF/A-3 ohne XML; Rechnung aus einem Angebot: Bezug auf dem PDF und im XML.</summary>
public class OfferTests
{
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    private static Invoice Offer() => Invoice("AN-2026-0007", Line("Etiketten", 25, "TSD", 12.50m)) with
    {
        DocumentType = DocumentType.Offer, ServiceDate = null, DueDate = null, PaymentTerms = null,
        ValidUntil = new DateOnly(2026, 12, 21), IntroText = "Gern bieten wir Ihnen wie besprochen an:",
        FreeText = "Wir freuen uns auf Ihren Auftrag.",
    };

    private static RenderResult Render(Invoice inv, LayoutConfig? layout = null) =>
        InvoicePdfRenderer.Render(new RenderRequest(inv, Sender(), InvoiceCalculator.Calculate(inv), null, layout ?? LayoutConfig.Default, Draft: false));

    // ------------------------------------------------------------------ Seite

    [Fact]
    public void Offer_HasItsOwnTitleAndLabels_NoZahlbetrag()
    {
        var offer = Offer();
        Assert.Equal("Angebot", InvoicePdfRenderer.Title(offer));
        Assert.Equal("Angebotsnr.", CorrectionTexts.NumberLabel(offer));
        // auch bei Rundungsdifferenz kein „Zahlbetrag“, und die eigene Beschriftung des Endbetrags gilt nur für Rechnungen
        var rounding = offer with { Lines = [Line("Kleinteil", 1, "STK", 1.22m)] };
        var calc = InvoiceCalculator.Calculate(rounding);
        Assert.NotEqual(0m, calc.RoundingAmount);
        var final = TotalsBlock.Lines(rounding, calc).Single(t => t.Kind == TotalLineKind.Final);
        Assert.Equal("Gesamtbetrag", final.Label);
        var labels = new LayoutLabels { GrandTotal = "Rechnungsbetrag inkl. {Satz} % ges. MwSt." };
        var offerFinal = TotalsBlock.Lines(offer, InvoiceCalculator.Calculate(offer)).Single(t => t.Kind == TotalLineKind.Final);
        Assert.Equal("Gesamtbetrag", InvoicePdfRenderer.TotalLabel(offerFinal, offer, InvoiceCalculator.Calculate(offer), labels));
    }

    [Fact]
    public void Offer_ShowsValidity_AndIntroAboveThePositions_InBothLayouts()
    {
        var offer = Offer();
        var full = Render(offer);
        Assert.Empty(full.Warnings);
        // „Gültig bis“ ist eine Zeile im Informationsblock; Leistungsdatum und Fälligkeit erscheinen nie
        var withoutValidity = Render(offer with { ValidUntil = null });
        Assert.InRange(full.Extents.InfoBottom - withoutValidity.Extents.InfoBottom, 2.5, 4);
        Assert.Equal(full.Extents, Render(offer with { ServiceDate = new DateOnly(2026, 11, 20), DueDate = new DateOnly(2026, 12, 5) }).Extents);
        // die Einleitung verlängert den Inhalt
        Assert.True(full.Extents.ContentBottom > Render(offer with { IntroText = null }).Extents.ContentBottom + 3);

        var reference = Render(offer, LayoutConfig.ReferenceLineTemplate);
        Assert.Empty(reference.Warnings);
        Assert.True(reference.Extents.ContentBottom > Render(offer with { IntroText = null }, LayoutConfig.ReferenceLineTemplate).Extents.ContentBottom + 3);
    }

    // ------------------------------------------------------------------ PDF/A-3 ohne XML

    [Fact]
    public void FinalOffer_IsPdfA3WithoutEmbeddedXml_AndWithoutDefaultPaymentTerms()
    {
        var offer = Offer();
        var final = new InvoiceDocumentGenerator().CreateFinal(offer, Sender(), null, LayoutConfig.Default);

        Assert.Empty(final.Xml);
        Assert.Equal(64, final.Sha256.Length);
        var pdf = PdfReader.Open(new MemoryStream(final.Pdf), PdfDocumentOpenMode.Import);
        var catalog = pdf.Internals.Catalog.Elements;
        Assert.True(catalog.ContainsKey("/OutputIntents"));
        Assert.False(catalog.ContainsKey("/AF"));     // keine zugehörige Datei
        Assert.False(catalog.ContainsKey("/Names"));  // keine eingebetteten Dateien
        var xmp = Encoding.UTF8.GetString(catalog.GetDictionary("/Metadata")!.Stream.UnfilteredValue);
        Assert.Contains("<pdfaid:part>3</pdfaid:part>", xmp);
        Assert.Contains("<pdfaid:conformance>B</pdfaid:conformance>", xmp);
        Assert.Contains("Angebot AN-2026-0007", xmp);
        Assert.DoesNotContain("fx:", xmp);            // keine Factur-X-Angaben

        // ein Angebot fordert keine Zahlung: keine Vorgabe „Zahlbar sofort“
        Assert.Same(offer, InvoiceDocumentGenerator.WithPaymentTerms(offer, InvoiceCalculator.Calculate(offer)));
    }

    // ------------------------------------------------------------------ Rechnung aus einem Angebot

    [Fact]
    public void InvoiceFromOffer_ShowsOfferNumber_OnPdfAndInXml()
    {
        var invoice = Invoice("RE-1", Line("Etiketten", 25, "TSD", 12.50m));
        var fromOffer = invoice with { OfferId = 7, Offer = new OfferReference("AN-2026-0007", new DateOnly(2026, 11, 3)) };

        // eine Zeile mehr im Informationsblock
        Assert.InRange(Render(fromOffer).Extents.InfoBottom - Render(invoice).Extents.InfoBottom, 2.5, 4);

        var bytes = new ZugferdCsharpWriter().CreateXml(fromOffer, Sender(), InvoiceCalculator.Calculate(fromOffer));
        var reference = XDocument.Load(new MemoryStream(bytes)).Descendants(Ram + "AdditionalReferencedDocument").Single();
        Assert.Equal("AN-2026-0007", reference.Element(Ram + "IssuerAssignedID")!.Value);
        Assert.Equal("916", reference.Element(Ram + "TypeCode")!.Value);
        Assert.Equal("Angebot vom 03.11.2026", reference.Element(Ram + "Name")!.Value);

        var plain = new ZugferdCsharpWriter().CreateXml(invoice, Sender(), InvoiceCalculator.Calculate(invoice));
        Assert.Empty(XDocument.Load(new MemoryStream(plain)).Descendants(Ram + "AdditionalReferencedDocument"));
    }
}
