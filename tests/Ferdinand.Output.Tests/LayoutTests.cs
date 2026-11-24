using Ferdinand.Core.Calculation;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Pdf;
using static Ferdinand.TestSupport.Samples;

namespace Ferdinand.Output.Tests;

/// <summary>Layout je Absendefirma: ungünstigste Beispielrechnung, gemessene Ausdehnung, Überlappungen, Prüfregeln, JSON.</summary>
public class LayoutTests
{
    private static RenderResult Render(LayoutConfig layout, Ferdinand.Core.Model.Invoice? inv = null)
    {
        inv ??= LayoutSample.WorstCase(1, new DateOnly(2026, 11, 22));
        return InvoicePdfRenderer.Render(new RenderRequest(inv, Sender(), InvoiceCalculator.Calculate(inv), null, layout, Draft: true));
    }

    [Fact]
    public void WorstCaseSample_FitsDefaultLayout_WithRoundingRow()
    {
        var inv = LayoutSample.WorstCase(1, new DateOnly(2026, 11, 22));
        Assert.Equal(3, inv.Lines.Count);
        Assert.NotEqual(0m, InvoiceCalculator.Calculate(inv).RoundingAmount);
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
        Assert.Equal(LayoutConfig.Default, LayoutConfig.FromJson(null)); // kein gespeichertes Layout → Standard

        // Älteres JSON ohne neuere Eigenschaften → Standardwerte
        var old = LayoutConfig.FromJson("""{ "Address": { "X": 20, "Y": 60, "Width": 80 } }""");
        Assert.Equal(new Block(20, 60, 80), old.Address);
        Assert.Equal(LayoutConfig.Default.Body, old.Body);
        Assert.Equal(LayoutConfig.Default.FontFamily, old.FontFamily);
    }
}
