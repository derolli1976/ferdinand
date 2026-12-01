using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Ferdinand.Output.Lists;
using PdfSharp.Pdf.IO;

namespace Ferdinand.Output.Tests;

/// <summary>Rechnungsliste als Excel und PDF.</summary>
public class InvoiceListTests
{
    private static readonly InvoiceListInfo Info = new("Rechnungsliste", "Status: Finalisiert", new DateTime(2026, 11, 23, 15, 30, 0));

    private static InvoiceListEntry Entry(string number, decimal gross, bool correction = false) => new(
        number, correction ? "Korrektur zu RE-1" : "Rechnung", new DateOnly(2026, 11, 21), "Etiketten", "10001", "Kunde AG",
        Math.Round(gross / 1.19m, 2), gross - Math.Round(gross / 1.19m, 2), gross, "Finalisiert", "", new DateOnly(2026, 11, 22));

    private static readonly InvoiceListEntry[] Sample = [Entry("RE-1", 119m), Entry("KO-1", -23.80m, correction: true)];

    [Fact]
    public void Excel_HasHeader_TypedValues_SumFormulas_AndAutofilter()
    {
        var bytes = InvoiceListExcel.Create(Sample, Info);
        using var doc = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        var sheet = doc.WorkbookPart!.WorksheetParts.Single().Worksheet!;
        var cells = sheet.Descendants<Cell>().ToDictionary(c => c.CellReference!.Value!);
        string Text(string r) => cells[r].InlineString?.InnerText ?? cells[r].CellValue?.Text ?? "";

        Assert.Equal("Rechnungsliste", Text("A1"));
        Assert.Contains("Status: Finalisiert", Text("A2"));
        Assert.Equal("Nummer", Text("A4"));
        Assert.Equal("Belegart", Text("B4"));
        Assert.Equal("Kundennr.", Text("E4"));
        Assert.Equal("RE-1", Text("A5"));
        Assert.Equal("Rechnung", Text("B5"));
        Assert.Equal("Korrektur zu RE-1", Text("B6"));
        Assert.Equal(new DateTime(2026, 11, 21).ToOADate().ToString(System.Globalization.CultureInfo.InvariantCulture), Text("C5"));
        Assert.Equal("119", Text("I5"));
        Assert.Equal("-23.80", Text("I6"));
        Assert.Equal("SUMIF(B5:B6,\"<>Angebot\",I5:I6)", cells["I8"].CellFormula!.Text);
        Assert.Equal("95.20", Text("I8"));
        Assert.Equal("Summe (2 Rechnungen)", Text("A8"));
        Assert.Equal("A4:L6", sheet.Descendants<AutoFilter>().Single().Reference!.Value);
        Assert.Equal("Rechnungen", doc.WorkbookPart.Workbook!.Descendants<Sheet>().Single().Name!.Value);
    }

    [Fact]
    public void Offers_AreListed_ButNotSummed()
    {
        var offer = Entry("AN-1", 500m) with { Kind = "Angebot", Status = "Erstellt", Note = "angenommen", IsOffer = true };
        var bytes = InvoiceListExcel.Create([.. Sample, offer], Info);
        using var doc = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        var cells = doc.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<Cell>().ToDictionary(c => c.CellReference!.Value!);
        string Text(string r) => cells[r].InlineString?.InnerText ?? cells[r].CellValue?.Text ?? "";

        Assert.Equal("Angebot", Text("B7"));
        Assert.Equal("angenommen", Text("K7"));
        Assert.Equal("SUMIF(B5:B7,\"<>Angebot\",I5:I7)", cells["I9"].CellFormula!.Text);
        Assert.Equal("95.20", Text("I9"));
        Assert.Equal("Summe (2 Rechnungen, ohne 1 Angebot)", Text("A9"));
        Assert.Equal("Summe (0 Rechnungen, ohne 2 Angebote)", InvoiceListFormat.SumLabel([offer, offer]));
        Assert.NotEmpty(InvoiceListPdf.Create([.. Sample, offer], Info));
    }

    [Fact]
    public void Excel_IsSchemaValid()
    {
        foreach (var entries in new[] { Sample, [] })
        {
            using var doc = SpreadsheetDocument.Open(new MemoryStream(InvoiceListExcel.Create(entries, Info)), false);
            var errors = new OpenXmlValidator().Validate(doc).Select(e => $"{e.Path?.XPath}: {e.Description}").ToList();
            Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
        }
    }

    [Fact]
    public void Excel_EmptyList_IsStillValid()
    {
        var bytes = InvoiceListExcel.Create([], Info);
        using var doc = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        Assert.Empty(doc.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<AutoFilter>());
    }

    [Fact]
    public void Pdf_IsLandscape_AndSpansSeveralPages()
    {
        var one = PdfReader.Open(new MemoryStream(InvoiceListPdf.Create(Sample, Info)), PdfDocumentOpenMode.Import);
        Assert.Equal(1, one.PageCount);
        Assert.True(one.Pages[0].Width.Point > one.Pages[0].Height.Point);

        var many = Enumerable.Range(1, 120).Select(i => Entry($"RE-{i}", 10m + i)).ToList();
        var multi = PdfReader.Open(new MemoryStream(InvoiceListPdf.Create(many, Info)), PdfDocumentOpenMode.Import);
        Assert.True(multi.PageCount >= 4, $"Seiten: {multi.PageCount}");
    }

    [Fact]
    public void Pdf_EmptyListAndLongTexts_Work()
    {
        Assert.Equal(1, PdfReader.Open(new MemoryStream(InvoiceListPdf.Create([], Info)), PdfDocumentOpenMode.Import).PageCount);
        var longName = Entry("RE-L", 1m) with { Recipient = new string('X', 300) + "\nzweite Zeile" };
        Assert.NotEmpty(InvoiceListPdf.Create([longName], Info));
    }

    // ---- Demo-Modus ----

    [Fact]
    public void Demo_HeadingInExcel_AndPdfStillValid()
    {
        var demo = Info with { Demo = true };
        Assert.Equal("Rechnungsliste – DEMO (fiktive Daten)", demo.Heading);
        using var doc = SpreadsheetDocument.Open(new MemoryStream(InvoiceListExcel.Create(Sample, demo)), false);
        var a1 = doc.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<Cell>().First(c => c.CellReference!.Value == "A1");
        Assert.Equal(demo.Heading, a1.InlineString?.InnerText);

        var plain = InvoiceListPdf.Create(Sample, Info);
        var marked = InvoiceListPdf.Create(Sample, demo);
        Assert.Equal(1, PdfReader.Open(new MemoryStream(marked), PdfDocumentOpenMode.Import).PageCount);
        Assert.True(marked.Length > plain.Length); // zusätzliches Wasserzeichen
    }
}
