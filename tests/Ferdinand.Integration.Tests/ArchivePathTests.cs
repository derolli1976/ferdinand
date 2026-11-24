using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.TestSupport;

namespace Ferdinand.Integration.Tests;

/// <summary>Pfade in der Ablage: Aufbau Firma/Jahr/Nummer und Auflösen gespeicherter Pfade nur innerhalb der Ablage.</summary>
public sealed class ArchivePathTests : IDisposable
{
    private readonly TempDirectory _temp = new("ferdinand-it");
    private readonly InvoiceWorkflow _workflow;

    public ArchivePathTests()
    {
        var db = new SqliteDatabase(_temp.Combine("daten.db"));
        db.EnsureCreated();
        _workflow = new InvoiceWorkflow(db, _temp.Combine("Ablage"));
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void RelativeArchivePath_EscapesReservedNames_AndLimitsLength()
    {
        var invoice = Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with { SenderId = 1, Number = "nul" };
        var sender = Samples.Sender() with { ShortName = "", Address = Samples.Sender().Address with { Name = new string('X', 80) } };
        var path = InvoiceWorkflow.RelativeArchivePath(sender, invoice);
        Assert.Equal(Path.Combine(new string('X', 60), invoice.InvoiceDate.Year.ToString(), "_nul.pdf"), path);
    }

    [Theory]
    [InlineData(@"..\..\Windows\notepad.pdf")]
    [InlineData(@"Etiketten\..\..\x.pdf")]
    [InlineData(@"C:\Windows\x.pdf")]
    [InlineData(@"\Windows\x.pdf")]
    [InlineData(@"C:x.pdf")]
    [InlineData(@"Etiketten\2026\RE-1.exe")]
    [InlineData(@"Etiketten\2026\RE-1.pdf.lnk")]
    [InlineData("")]
    public void ResolveArchivePath_RejectsPathsOutsideArchive_OrNonPdf(string stored) =>
        Assert.Null(_workflow.ResolveArchivePath(new Invoice { PdfPath = stored }));

    [Fact]
    public void ResolveArchivePath_AcceptsPdfInArchive_CaseInsensitive() =>
        Assert.Equal(Path.Combine(_workflow.ArchiveRoot, "Etiketten", "2026", "RE-1.PDF"),
            _workflow.ResolveArchivePath(new Invoice { PdfPath = @"Etiketten\.\2026\RE-1.PDF" }));

    [Fact]
    public void ResolveArchivePath_ArchiveRootIsPrefixOfSibling_IsRejected()
    {
        // „Ablage2“ beginnt mit „Ablage“, liegt aber nicht darin
        Assert.Null(_workflow.ResolveArchivePath(new Invoice { PdfPath = @"..\Ablage2\x.pdf" }));
    }
}
