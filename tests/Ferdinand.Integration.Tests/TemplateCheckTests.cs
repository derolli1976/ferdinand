using Ferdinand.Output;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Pdf;
using Ferdinand.Output.Tests;

namespace Ferdinand.Integration.Tests;

/// <summary>
/// Gegenprobe der Briefbogen-Prüfung mit Mustang/veraPDF: Was der <see cref="TemplateInspector"/> ablehnt,
/// ergibt ungeprüft tatsächlich kein gültiges PDF/A-3 – und was er annimmt, ist gültig.
/// </summary>
public class TemplateCheckTests
{
    private static readonly string OutDir = Path.Combine(Mustang.RepoRoot, "artifacts", "briefbogen-pruefung");

    public static TheoryData<string, bool> Cases()
    {
        var data = new TheoryData<string, bool>();
        foreach (var (name, rejected) in TestTemplates.Cases()) data.Add(name, rejected);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void InspectorVerdict_MatchesMustang(string name, bool rejected)
    {
        var template = TestTemplates.Create(name);

        var invoice = LayoutSample.WorstCase(1, new DateOnly(2026, 11, 22)) with { Recipient = Samples.Invoice("x").Recipient };
        var doc = new InvoiceDocumentGenerator().CreateFinal(invoice, Samples.Sender(), template, LayoutConfig.Default);
        Directory.CreateDirectory(OutDir);
        var path = Path.Combine(OutDir, $"{name}.pdf");
        File.WriteAllBytes(path, doc.Pdf);

        var result = Mustang.Validate(path);
        Assert.True(result.XmlValid, string.Join(" | ", result.Messages));
        var accepted = TemplateInspector.Inspect(template).Accepted;
        Assert.True(accepted == !rejected && result.PdfACompliant == !rejected,
            $"{name}: Prüfung nimmt an = {accepted}, veraPDF konform = {result.PdfACompliant}, erwartet {!rejected}. " +
            string.Join(" | ", result.Messages));
    }
}
