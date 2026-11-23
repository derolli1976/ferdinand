using Ferdinand.Output;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Tests;

namespace Ferdinand.Integration.Tests;

/// <summary>
/// Erzeugt jede fachliche Beispielrechnung als PDF/A-3 mit XML auf einem Mock-up-Briefbogen
/// und prüft sie mit Mustang. Die PDFs liegen danach unter artifacts/beispiele/ zur Sichtprüfung.
/// </summary>
public class ValidatorTests
{
    private static readonly string OutDir = Path.Combine(Mustang.RepoRoot, "artifacts", "beispiele");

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
        var template = File.ReadAllBytes(Path.Combine(Mustang.RepoRoot, "assets", "vorlagen", $"briefbogen-muster-{letterhead}.pdf"));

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

    /// <summary>Gegenprobe: Ohne PDF/A-Bereinigung muss die Prüfung durchfallen – sonst prüft der Test nichts.</summary>
    [Fact]
    public void WithoutSanitizer_PdfACheckFails()
    {
        var invoice = Samples.All().First().Invoice;
        var template = File.ReadAllBytes(Path.Combine(Mustang.RepoRoot, "assets", "vorlagen", "briefbogen-muster-etiketten.pdf"));
        var calc = Ferdinand.Core.Calculation.InvoiceCalculator.Calculate(invoice.Lines);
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

    [Fact]
    public void Preview_IsWrittenForVisualCheck()
    {
        var invoice = Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with { Number = null };
        var template = File.ReadAllBytes(Path.Combine(Mustang.RepoRoot, "assets", "vorlagen", "briefbogen-muster-etiketten.pdf"));
        var preview = new InvoiceDocumentGenerator().Preview(invoice, Samples.Sender(), template, LayoutConfig.Default);

        Directory.CreateDirectory(OutDir);
        File.WriteAllBytes(Path.Combine(OutDir, "vorschau_entwurf.pdf"), preview.Pdf);
        Assert.Empty(preview.Warnings);
    }
}
