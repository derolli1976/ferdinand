using Ferdinand.Output.Layout;
using Ferdinand.Output;
using Ferdinand.TestSupport;

namespace Ferdinand.Integration.Tests;

/// <summary>
/// Erzeugt jede fachliche Beispielrechnung als PDF/A-3 mit XML auf einem Mock-up-Briefbogen
/// und prüft sie mit Mustang. Die PDFs liegen danach unter artifacts/beispiele/ zur Sichtprüfung.
/// </summary>
public class ValidatorTests
{
    private static readonly string OutDir = RepoPaths.File(Path.Combine("artifacts", "beispiele"));

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var (name, _) in Samples.All()) data.Add(name, "etiketten");
        data.Add("gemischt_tsd", "service");
        data.Add("rundung_122", "service");
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void FinalDocument_PassesMustang(string sample, string letterhead)
    {
        var invoice = Samples.All().Single(c => c.Name == sample).Invoice;
        var template = File.ReadAllBytes(RepoPaths.Letterhead(letterhead));

        var sender = letterhead == "service" ? Samples.ServiceSender() : Samples.Sender();
        var doc = new InvoiceDocumentGenerator().CreateFinal(invoice, sender, template, LayoutConfig.Default);

        Directory.CreateDirectory(OutDir);
        var path = Path.Combine(OutDir, $"{sample}_{letterhead}.pdf");
        File.WriteAllBytes(path, doc.Pdf);
        File.WriteAllBytes(Path.ChangeExtension(path, ".xml"), doc.Xml);

        var result = Mustang.Validate(path);
        Assert.True(result.Passed,
            $"PDF/A: {result.PdfACompliant}, XML gültig: {result.XmlValid}, Meldungen: {string.Join(" | ", result.Messages)}");
    }

    /// <summary>Aufbau „Bezugszeile“ (farbiger Titel, schwarze Linien, eigene Beschriftungen) bleibt PDF/A-3 und gültig.</summary>
    [Theory]
    [InlineData("rundung_003")]
    [InlineData("storno")]
    public void ReferenceLineLayout_PassesMustang(string sample)
    {
        // mit eigener Auftragsnummer (BT-14) – sie steht in der Bezugszeile und im XML
        var invoice = Samples.All().Single(c => c.Name == sample).Invoice with
        {
            PaymentTerms = "Zahlungsziel: 30 Tage", SellerOrderReference = "11330-25-001",
        };
        var template = File.ReadAllBytes(RepoPaths.Letterhead("etiketten"));
        var doc = new InvoiceDocumentGenerator().CreateFinal(invoice, Samples.Sender(), template, LayoutConfig.ReferenceLineTemplate);

        Directory.CreateDirectory(OutDir);
        var path = Path.Combine(OutDir, $"{sample}_bezugszeile.pdf");
        File.WriteAllBytes(path, doc.Pdf);

        var result = Mustang.Validate(path);
        Assert.True(result.Passed,
            $"PDF/A: {result.PdfACompliant}, XML gültig: {result.XmlValid}, Meldungen: {string.Join(" | ", result.Messages)}");
    }

    /// <summary>Gegenprobe: Ohne PDF/A-Bereinigung muss die Prüfung durchfallen – sonst prüft der Test nichts.</summary>
    [Fact]
    public void WithoutSanitizer_PdfACheckFails()
    {
        var invoice = Samples.All().First().Invoice;
        var template = File.ReadAllBytes(RepoPaths.Letterhead("etiketten"));
        var calc = Ferdinand.Core.Calculation.InvoiceCalculator.Calculate(invoice);
        var visual = Ferdinand.Output.Pdf.InvoicePdfRenderer.Render(
            new(invoice, Samples.Sender(), calc, template, LayoutConfig.Default, Draft: false)).Pdf;
        var pdf = new Ferdinand.Output.Xml.ZugferdCsharpWriter().CreatePdfA3(visual, invoice, Samples.Sender(), calc);

        Directory.CreateDirectory(OutDir);
        var path = Path.Combine(OutDir, "gegenprobe_ohne_bereinigung.pdf");
        File.WriteAllBytes(path, pdf);

        var result = Mustang.Validate(path);
        Assert.False(result.PdfACompliant);
        Assert.False(result.Passed);
    }

    /// <summary>
    /// Angebot auf dem Briefbogen: gültiges PDF/A-3, aber keine E-Rechnung (kein XML). Gegenprobe: Dieselbe Seite ohne
    /// die PDF/A-Aufbereitung fällt durch – sonst prüfte der Test nichts.
    /// </summary>
    [Theory]
    [InlineData("standard")]
    [InlineData("bezugszeile")]
    public void Offer_IsPdfA3_WithoutXml(string layoutName)
    {
        var offer = Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with
        {
            DocumentType = Ferdinand.Core.Model.DocumentType.Offer, Number = "AN-2026-0001", ServiceDate = null, DueDate = null,
            ValidUntil = new DateOnly(2026, 12, 21), IntroText = "Gern bieten wir Ihnen wie besprochen an:",
            PaymentTerms = "Zahlbar innerhalb von 14 Tagen nach Rechnungserhalt.", FreeText = "Wir freuen uns auf Ihren Auftrag.",
        };
        // untere Grenze passend zum Muster-Briefbogen (die der Vorlage gehört zum Briefbogen des Kunden)
        var layout = layoutName == "bezugszeile"
            ? LayoutConfig.ReferenceLineTemplate with { BodyBottom = 266 }
            : LayoutConfig.Default;
        var template = File.ReadAllBytes(RepoPaths.Letterhead("etiketten"));
        var generator = new InvoiceDocumentGenerator();
        var doc = generator.CreateFinal(offer, Samples.Sender(), template, layout);

        Directory.CreateDirectory(OutDir);
        var path = Path.Combine(OutDir, $"angebot_{layoutName}.pdf");
        File.WriteAllBytes(path, doc.Pdf);
        var result = Mustang.Validate(path);
        Assert.True(result.PdfACompliant, result.Raw);
        Assert.False(result.XmlValid, result.Raw);

        var plain = Path.Combine(OutDir, $"gegenprobe_angebot_{layoutName}.pdf");
        File.WriteAllBytes(plain, generator.Preview(offer, Samples.Sender(), template, layout, watermark: false).Pdf);
        Assert.False(Mustang.Validate(plain).PdfACompliant);
    }

    [Fact]
    public void Preview_IsWrittenForVisualCheck()
    {
        var invoice = Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with { Number = null };
        var template = File.ReadAllBytes(RepoPaths.Letterhead("etiketten"));
        var preview = new InvoiceDocumentGenerator().Preview(invoice, Samples.Sender(), template, LayoutConfig.Default);

        Directory.CreateDirectory(OutDir);
        File.WriteAllBytes(Path.Combine(OutDir, "vorschau_entwurf.pdf"), preview.Pdf);
        Assert.Empty(preview.Warnings);
    }
}
