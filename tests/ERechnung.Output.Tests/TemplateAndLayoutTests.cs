using ERechnung.Core.Calculation;
using ERechnung.Output.Layout;
using ERechnung.Output.Pdf;
using PdfSharp.Pdf.IO;
using static ERechnung.Output.Tests.Samples;

namespace ERechnung.Output.Tests;

public class TemplateInspectorTests
{
    private static byte[] Mock(string name) =>
        File.ReadAllBytes(Path.Combine(RepoRoot(), "assets", "vorlagen", $"briefbogen-muster-{name}.pdf"));

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ERechnung.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    public static TheoryData<string, bool> Cases()
    {
        var data = new TheoryData<string, bool>();
        foreach (var (name, rejected) in TestTemplates.Cases()) data.Add(name, rejected);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Inspect_FindsExpectedProblem(string name, bool rejected)
    {
        var r = TemplateInspector.Inspect(TestTemplates.Create(name));
        Assert.True(rejected != r.Accepted, $"{name}: {string.Join(" | ", r.Errors)}");
        if (rejected) Assert.Contains(r.Errors, e => e.Contains("PDF/A") || e.Contains("neu exportieren"));
    }

    [Theory]
    [InlineData("etiketten")]
    [InlineData("service")]
    public void MockLetterheads_AreAccepted_InterpolateNoted(string name)
    {
        var r = TemplateInspector.Inspect(Mock(name));
        Assert.True(r.Accepted, string.Join(" | ", r.Errors));
        Assert.Contains(r.Notes, n => n.Contains("Interpolate"));
    }

    [Fact]
    public void Specific_Messages()
    {
        Assert.Contains(TemplateInspector.Inspect(TestTemplates.Create("schrift_nicht_eingebettet")).Errors, e => e.Contains("Helvetica"));
        Assert.Contains(TemplateInspector.Inspect(TestTemplates.Create("lzw_grafik")).Errors, e => e.Contains("LZW"));
        Assert.Contains(TemplateInspector.Inspect(TestTemplates.Create("cmyk_bild")).Errors, e => e.Contains("CMYK"));
        Assert.Contains(TemplateInspector.Inspect(TestTemplates.Create("javascript_links")).Notes, n => n.Contains("Links"));
    }

    [Fact]
    public void PasswordProtected_IsRejected()
    {
        var r = TemplateInspector.Inspect(TestTemplates.Create("kennwort"));
        Assert.False(r.Accepted);
        Assert.Contains(r.Errors, e => e.Contains("kennwort"));
    }

    [Fact]
    public void NotAPdf_IsRejected() =>
        Assert.False(TemplateInspector.Inspect("Hallo"u8.ToArray()).Accepted);

    [Fact]
    public void Sanitizer_RemovesLinksAndPageActions()
    {
        var clean = PdfASanitizer.Sanitize(TestTemplates.Create("javascript_links"), out var n);
        Assert.True(n >= 2);
        var page = PdfReader.Open(new MemoryStream(clean), PdfDocumentOpenMode.Import).Pages[0];
        Assert.False(page.Elements.ContainsKey("/Annots"));
        Assert.False(page.Elements.ContainsKey("/AA"));
    }
}

public class LayoutTests
{
    private static RenderResult Render(LayoutConfig layout, ERechnung.Core.Model.Invoice? inv = null)
    {
        inv ??= LayoutSample.WorstCase(1, new DateOnly(2026, 11, 22));
        return InvoicePdfRenderer.Render(new RenderRequest(inv, Sender(), InvoiceCalculator.Calculate(inv.Lines), null, layout, Draft: true));
    }

    [Fact]
    public void WorstCaseSample_FitsDefaultLayout_WithRoundingRow()
    {
        var inv = LayoutSample.WorstCase(1, new DateOnly(2026, 11, 22));
        Assert.Equal(3, inv.Lines.Count);
        Assert.NotEqual(0m, InvoiceCalculator.Calculate(inv.Lines).RoundingAmount);
        var r = Render(LayoutConfig.Default);
        Assert.False(r.Overflow);
        Assert.True(r.Warnings.Count == 0, string.Join(" | ", r.Warnings));
        Assert.InRange(r.Extents.ContentBottom, 180, LayoutConfig.Default.BodyBottom);
    }

    [Fact]
    public void Extents_AreMeasured()
    {
        var e = Render(LayoutConfig.Default).Extents;
        var l = LayoutConfig.Default;
        Assert.True(e.SenderLineBottom > l.SenderLine.Y);
        Assert.True(e.AddressBottom > l.Address.Y + 20); // 7 Zeilen
        Assert.True(e.InfoBottom > l.Info.Y + 20);
        Assert.True(e.ContentBottom > l.Body.Y);
    }

    [Fact]
    public void Overlaps_AreReported()
    {
        var l = LayoutConfig.Default with { Info = LayoutConfig.Default.Info with { X = 60 } };
        Assert.Contains(Render(l).Warnings, w => w.Contains("überlappen sich"));

        l = LayoutConfig.Default with { Body = LayoutConfig.Default.Body with { Y = 70 } };
        Assert.Contains(Render(l).Warnings, w => w.Contains("Anschriftfeld reicht bis"));
    }

    [Fact]
    public void Validate_DefaultIsValid_BadValuesReported()
    {
        Assert.Empty(LayoutConfig.Default.Validate());
        var bad = LayoutConfig.Default with
        {
            Address = new Block(150, 56, 85),
            Body = new Block(25, 103, 80),
            BodyBottom = 310,
            FontSize = 20,
            FontFamily = "Comic Sans MS",
        };
        var p = bad.Validate();
        Assert.Contains(p, x => x.StartsWith("Anschriftfeld: ragt rechts"));
        Assert.Contains(p, x => x.StartsWith("Rechnungsinhalt: Breite"));
        Assert.Contains(p, x => x.Contains("unterhalb der Seite"));
        Assert.Contains(p, x => x.Contains("Schriftgröße"));
        Assert.Contains(p, x => x.Contains("Comic Sans"));
    }

    [Fact]
    public void Json_RoundTrip_AndOldJsonKeepsDefaults()
    {
        var l = LayoutConfig.Default with { Info = new Block(120, 45, 70), FontFamily = "Calibri", PrintSenderLine = false };
        Assert.Equal(l, LayoutConfig.FromJson(l.ToJson()));

        // Älteres JSON ohne neuere Eigenschaften → Standardwerte
        var old = LayoutConfig.FromJson("""{ "Address": { "X": 20, "Y": 60, "Width": 80 } }""");
        Assert.Equal(new Block(20, 60, 80), old.Address);
        Assert.Equal(LayoutConfig.Default.Body, old.Body);
        Assert.Equal(LayoutConfig.Default.FontFamily, old.FontFamily);
    }
}
