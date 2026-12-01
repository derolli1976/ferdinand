using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Xml;
using static Ferdinand.TestSupport.Samples;

namespace Ferdinand.Output.Tests;

/// <summary>XML nach EN 16931 (ZUGFeRD/Factur-X) und Zahlungsbedingung im erzeugten Dokument.</summary>
public class ZugferdWriterTests
{
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
    private static readonly XNamespace Rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";

    private static XDocument Xml(Invoice inv, SenderCompany? sender = null)
    {
        var bytes = new ZugferdCsharpWriter().CreateXml(inv, sender ?? Sender(), InvoiceCalculator.Calculate(inv));
        return XDocument.Load(new MemoryStream(bytes));
    }

    private static string? Val(XDocument x, string local) => x.Descendants(Ram + local).FirstOrDefault()?.Value;
    private static decimal Dec(string s) => decimal.Parse(s, CultureInfo.InvariantCulture);

    [Fact]
    public void AllSamples_AreValidPerCoreValidator_AndProduceXml()
    {
        foreach (var (name, inv) in All())
        {
            Assert.True(InvoiceValidator.Validate(inv, Sender()).Count == 0,
                $"{name}: {string.Join("; ", InvoiceValidator.Validate(inv, Sender()).Select(i => i.Message))}");
            Assert.NotNull(Xml(inv).Root);
        }
    }

    [Fact]
    public void Rounding_IsWrittenAsBT114_AndDueEqualsGross()
    {
        var x = Xml(All().Single(c => c.Name == "rundung_122").Invoice);
        Assert.Equal(-0.01m, Dec(Val(x, "RoundingAmount")!));
        Assert.Equal(1.23m, Dec(Val(x, "GrandTotalAmount")!));
        Assert.Equal(1.22m, Dec(Val(x, "DuePayableAmount")!));
    }

    [Fact]
    public void NoRounding_OmitsBT114()
    {
        var x = Xml(All().Single(c => c.Name == "gemischt_tsd").Invoice);
        Assert.Null(Val(x, "RoundingAmount"));
    }

    [Fact]
    public void LinePrices_AreReproducibleFromXml()
    {
        foreach (var (name, inv) in All())
        {
            var x = Xml(inv);
            foreach (var item in x.Descendants(Ram + "IncludedSupplyChainTradeLineItem"))
            {
                var price = item.Descendants(Ram + "NetPriceProductTradePrice").Single();
                var amount = Dec(price.Element(Ram + "ChargeAmount")!.Value);
                var basis = price.Element(Ram + "BasisQuantity") is { } b ? Dec(b.Value) : 1m;
                var billed = Dec(item.Descendants(Ram + "BilledQuantity").Single().Value);
                var total = Dec(item.Descendants(Ram + "LineTotalAmount").Single().Value);
                Assert.True(Math.Round(amount * billed / basis, 2, MidpointRounding.AwayFromZero) == total,
                    $"{name}: {amount} × {billed} / {basis} ≠ {total}");
            }
        }
    }

    [Fact]
    public void ThousandUnit_HasBasis1000AndH87()
    {
        var x = Xml(All().Single(c => c.Name == "gemischt_tsd").Invoice);
        var first = x.Descendants(Ram + "IncludedSupplyChainTradeLineItem").First();
        Assert.Equal(1000m, Dec(first.Descendants(Ram + "BasisQuantity").Single().Value));
        var billed = first.Descendants(Ram + "BilledQuantity").Single();
        Assert.Equal(25000m, Dec(billed.Value));
        Assert.Equal("H87", billed.Attribute("unitCode")!.Value);
    }

    [Fact]
    public void Correction_HasType381AndReference()
    {
        var x = Xml(All().Single(c => c.Name == "korrektur_381").Invoice);
        Assert.Equal("381", x.Descendants(Rsm + "ExchangedDocument").Single().Element(Ram + "TypeCode")!.Value);
        var reference = x.Descendants(Ram + "InvoiceReferencedDocument").Single();
        Assert.Equal("RE-2026-0001", reference.Element(Ram + "IssuerAssignedID")!.Value);
    }

    [Fact]
    public void Correction_HasNoPaymentInstructionToOurAccount()
    {
        var x = Xml(All().Single(c => c.Name == "korrektur_381").Invoice);
        Assert.Empty(x.Descendants(Ram + "SpecifiedTradeSettlementPaymentMeans"));
        Assert.Empty(x.Descendants(Ram + "IBANID"));

        var normal = Xml(All().Single(c => c.Name == "gemischt_tsd").Invoice);
        Assert.Equal("DE02120300000000202051", normal.Descendants(Ram + "IBANID").Single().Value);
    }

    [Fact]
    public void NotTaxable_HasNoVatIds_ButLegalRegistration()
    {
        var x = Xml(All().Single(c => c.Name == "nicht_steuerbar_O").Invoice);
        var schemes = x.Descendants(Ram + "SpecifiedTaxRegistration").Select(e => e.Element(Ram + "ID")!.Attribute("schemeID")!.Value).ToList();
        Assert.DoesNotContain("VA", schemes);
        Assert.Contains("FC", schemes);
        Assert.Equal("HRB 12345 AG Musterstadt", Val(x, "SpecifiedLegalOrganization") is null ? null
            : x.Descendants(Ram + "SpecifiedLegalOrganization").Single().Element(Ram + "ID")!.Value);
    }

    [Theory]
    [InlineData("igl", "AT")]
    [InlineData("export_G", "CH")]
    public void IntraCommunityAndExport_HaveShipToCountry(string sample, string country)
    {
        var x = Xml(All().Single(c => c.Name == sample).Invoice);
        var shipTo = x.Descendants(Ram + "ShipToTradeParty").Single();
        Assert.Equal(country, shipTo.Descendants(Ram + "CountryID").Single().Value);
    }

    [Fact]
    public void DeliveryAddress_Line2_IsWritten_LikeBuyerAndSeller()
    {
        var inv = All().First().Invoice with
        {
            DeliveryAddress = new Address { Name = "Lager", Line2 = "Tor 3", Street = "Hof 1", Postcode = "11111", City = "Woanders" },
        };
        var shipTo = Xml(inv).Descendants(Ram + "ShipToTradeParty").Single();
        Assert.Equal("Tor 3", shipTo.Descendants(Ram + "LineThree").Single().Value);
    }

    [Fact]
    public void ExemptionReason_And_Code_AreWritten()
    {
        var x = Xml(All().Single(c => c.Name == "reverse_charge").Invoice);
        var tax = x.Descendants(Ram + "ApplicableHeaderTradeSettlement").Single().Elements(Ram + "ApplicableTradeTax").Single();
        Assert.Equal("AE", tax.Element(Ram + "CategoryCode")!.Value);
        Assert.Equal("VATEX-EU-AE", tax.Element(Ram + "ExemptionReasonCode")!.Value);
        Assert.Contains("13b", tax.Element(Ram + "ExemptionReason")!.Value);
    }

    [Fact]
    public void SellerOrderReference_IsWrittenAsBT14_OnlyWhenSet()
    {
        var inv = Invoice("RE-1", Line("x", 1, "STK", 1));
        var with = Xml(inv with { SellerOrderReference = "11330-25-001" });
        Assert.Equal("11330-25-001", with.Descendants(Ram + "SellerOrderReferencedDocument").Single().Element(Ram + "IssuerAssignedID")!.Value);
        Assert.Empty(Xml(inv).Descendants(Ram + "SellerOrderReferencedDocument"));
    }

    [Fact]
    public void ServicePeriod_IsWrittenAsBillingPeriod()
    {
        var x = Xml(All().Single(c => c.Name == "zeitraum").Invoice);
        var period = x.Descendants(Ram + "BillingSpecifiedPeriod").First();
        Assert.Contains("20261101", period.ToString());
        Assert.Contains("20261130", period.ToString());
    }

    [Fact]
    public void CustomerNumber_IsWrittenAsBuyerIdentifierBT46()
    {
        var inv = Invoice("K-1", Line("x", 1, "STK", 1));
        var withNumber = Xml(inv with { Recipient = inv.Recipient with { CustomerNumber = "10023" } });
        var buyer = withNumber.Descendants(Ram + "BuyerTradeParty").Single();
        Assert.Equal("10023", buyer.Element(Ram + "ID")?.Value);

        var without = Xml(inv with { Recipient = inv.Recipient with { CustomerNumber = null } }).Descendants(Ram + "BuyerTradeParty").Single();
        Assert.Null(without.Element(Ram + "ID"));
    }

    [Fact]
    public void MissingNumber_Throws() =>
        Assert.Throws<InvalidOperationException>(() => Xml(Invoice(" ", Line("x", 1, "STK", 1))));

    // ---- Nettoeinzelpreise ----

    [Fact]
    public void NetPrices_LineNetEqualsEntered_TaxAdded_NoRounding()
    {
        var x = Xml(All().Single(c => c.Name == "netto_gemischt_tsd").Invoice);
        Assert.Null(Val(x, "RoundingAmount"));
        Assert.Equal(520.08m, Dec(Val(x, "TaxBasisTotalAmount")!));
        Assert.Equal(90.41m, Dec(x.Descendants(Ram + "TaxTotalAmount").First().Value));
        Assert.Equal(610.49m, Dec(Val(x, "GrandTotalAmount")!));
        Assert.Equal(610.49m, Dec(Val(x, "DuePayableAmount")!));
        var lineTotals = x.Descendants(Ram + "IncludedSupplyChainTradeLineItem")
            .Select(i => Dec(i.Descendants(Ram + "LineTotalAmount").Single().Value));
        Assert.Equal([262.50m, 70.08m, 187.50m], lineTotals);
    }

    [Fact]
    public void NetPrices_SimplePrice_IsWrittenUnchanged()
    {
        var x = Xml(Invoice("N-9", Line("Wartung", 3, "STD", 75m)) with { PriceMode = PriceMode.Net });
        Assert.Equal(75m, Dec(x.Descendants(Ram + "NetPriceProductTradePrice").Single().Descendants(Ram + "ChargeAmount").Single().Value));
    }

    // ---- Zahlungsbedingung, wenn weder Fälligkeit noch Bedingung angegeben sind (BR-CO-25) ----

    [Fact]
    public void PaymentTerms_DefaultWhenNeitherDueDateNorTerms()
    {
        var inv = Simple() with { DueDate = null, PaymentTerms = null };
        var calc = InvoiceCalculator.Calculate(inv);
        Assert.Equal(InvoiceDocumentGenerator.DefaultPaymentTerms, InvoiceDocumentGenerator.WithPaymentTerms(inv, calc).PaymentTerms);

        var correction = inv with { Kind = InvoiceKind.Correction, CorrectedInvoiceNumber = "RE-0", CorrectedInvoiceDate = new DateOnly(2026, 11, 1) };
        Assert.Equal(CorrectionTexts.RefundNote, InvoiceDocumentGenerator.WithPaymentTerms(correction, calc).PaymentTerms);

        var due = inv with { DueDate = new DateOnly(2026, 12, 5) };
        Assert.Same(due, InvoiceDocumentGenerator.WithPaymentTerms(due, calc));
        var terms = inv with { PaymentTerms = "Zahlbar in 30 Tagen." };
        Assert.Same(terms, InvoiceDocumentGenerator.WithPaymentTerms(terms, calc));

        var zero = Simple(Line("Kostenlos", 1, "STK", 0m)) with { DueDate = null, PaymentTerms = null };
        Assert.Null(InvoiceDocumentGenerator.WithPaymentTerms(zero, InvoiceCalculator.Calculate(zero)).PaymentTerms);
    }

    [Fact]
    public void PaymentTerms_DefaultIsInPdfAndXml()
    {
        var inv = Simple() with { DueDate = null, PaymentTerms = null };
        var gen = new InvoiceDocumentGenerator();
        var final = gen.CreateFinal(inv, Sender(), null, LayoutConfig.Default);
        Assert.Contains(InvoiceDocumentGenerator.DefaultPaymentTerms, Encoding.UTF8.GetString(final.Xml));
        // Vorschau druckt den Text ebenfalls (Inhalt wird höher als mit Fälligkeit ohne Zahlungsbedingung)
        var preview = gen.Preview(inv, Sender(), null, LayoutConfig.Default);
        var withDue = gen.Preview(inv with { DueDate = new DateOnly(2026, 12, 5) }, Sender(), null, LayoutConfig.Default);
        Assert.True(preview.Extents.ContentBottom > withDue.Extents.ContentBottom + 3);
        Assert.Null(inv.PaymentTerms); // gespeicherte Rechnung unverändert
    }

    private static Invoice Simple(params InvoiceLine[] lines) =>
        Invoice("RE-1", lines.Length > 0 ? lines : [Line("Etiketten", 1, "STK", 10m)]);
}
