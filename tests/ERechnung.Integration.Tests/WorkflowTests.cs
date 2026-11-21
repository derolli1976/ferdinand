using ERechnung.Application;
using ERechnung.Core.Model;
using ERechnung.Data;
using ERechnung.Output.Layout;
using ERechnung.Output.Tests;
using Microsoft.Data.Sqlite;

namespace ERechnung.Integration.Tests;

/// <summary>Ende-zu-Ende: Entwurf → Vorschau → Finalisieren → Ablage → Sperre → Versendet.</summary>
public sealed class WorkflowTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "erechnung-it", Guid.NewGuid().ToString("N"));
    private readonly Database _db;
    private readonly InvoiceRepository _invoices;
    private readonly SenderRepository _senders;
    private readonly InvoiceWorkflow _workflow;
    private readonly long _senderId;

    public WorkflowTests()
    {
        _db = new Database(Path.Combine(_dir, "daten.db"));
        _db.EnsureCreated();
        _invoices = new InvoiceRepository(_db);
        _senders = new SenderRepository(_db);
        _workflow = new InvoiceWorkflow(_db, Path.Combine(_dir, "Ablage"));

        _senderId = _senders.Insert(Samples.Sender() with { Id = 0 });
        var template = File.ReadAllBytes(Path.Combine(Mustang.RepoRoot, "assets", "vorlagen", "briefbogen-muster-etiketten.pdf"));
        _senders.SetTemplate(_senderId, "briefbogen-muster-etiketten.pdf", template, LayoutConfig.Default.ToJson());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in Directory.Exists(_dir) ? Directory.GetFiles(_dir, "*", SearchOption.AllDirectories) : [])
            File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private long Draft(string? number = "RE-2026-0001", Invoice? from = null) =>
        _invoices.CreateDraft((from ?? Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice) with { SenderId = _senderId, Number = number });

    [Fact]
    public void Finalize_ArchivesValidPdf_LocksInvoice_AndAllowsSentMarker()
    {
        var id = Draft();
        var result = _workflow.Finalize(id);

        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));
        Assert.Equal(Path.Combine(_dir, "Ablage", "Etiketten", "2026", "RE-2026-0001.pdf"), result.PdfPath);
        Assert.True(File.GetAttributes(result.PdfPath!).HasFlag(FileAttributes.ReadOnly));
        Assert.True(_workflow.VerifyArchive(id));
        Assert.True(Mustang.Validate(result.PdfPath!).Passed);

        var inv = _invoices.Get(id)!;
        Assert.Equal(InvoiceStatus.Finalized, inv.Status);
        Assert.NotNull(inv.SenderSnapshot);
        Assert.Throws<InvoiceLockedException>(() => _invoices.UpdateDraft(inv with { FreeText = "x" }));
        Assert.False(_workflow.Finalize(id).Success);

        _invoices.MarkSent(id, DateTimeOffset.Now);
        Assert.Equal(InvoiceStatus.Sent, _invoices.Get(id)!.Status);
    }

    [Fact]
    public void Finalize_InvalidInvoice_ReturnsIssues_AndWritesNothing()
    {
        var id = Draft(number: null);
        var result = _workflow.Finalize(id);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Number");
        Assert.False(Directory.Exists(Path.Combine(_dir, "Ablage")));
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(id)!.Status);
    }

    [Fact]
    public void Finalize_DuplicateNumber_IsRejected()
    {
        Assert.True(_workflow.Finalize(Draft("RE-1")).Success);
        var second = Draft("RE-1");

        var result = _workflow.Finalize(second);
        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Number");
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(second)!.Status);
    }

    [Fact]
    public void Finalize_Overflow_IsRejected()
    {
        var longText = string.Join("\n", Enumerable.Repeat("Langer Freitext, der die Seite sprengt.", 80));
        var id = _invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, FreeText = longText });

        var result = _workflow.Finalize(id);
        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Layout");
    }

    [Fact]
    public void Finalize_ReplacesOrphanedArchiveFile()
    {
        var id = Draft("RE-ORPHAN");
        var inv = _invoices.Get(id)!;
        var path = _workflow.ArchivePath(_senders.Get(_senderId)!, inv);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "Rest eines abgebrochenen Laufs");

        var result = _workflow.Finalize(id);
        Assert.True(result.Success);
        Assert.True(_workflow.VerifyArchive(id));
    }

    [Fact]
    public void VerifyArchive_DetectsTampering()
    {
        var id = Draft();
        var path = _workflow.Finalize(id).PdfPath!;
        File.SetAttributes(path, FileAttributes.Normal);
        File.AppendAllText(path, "manipuliert");

        Assert.False(_workflow.VerifyArchive(id));
    }

    [Fact]
    public void Preview_WorksForUnsavedDraft_WithoutNumber()
    {
        var draft = Samples.All().First().Invoice with { SenderId = _senderId, Number = null };
        var preview = _workflow.Preview(draft);
        Assert.True(preview.Pdf.Length > 0);
        Assert.False(preview.Overflow);
    }

    [Fact]
    public void Correction_CanBeFinalized_AfterOriginal()
    {
        var original = Draft("RE-10");
        Assert.True(_workflow.Finalize(original).Success);

        var corr = _invoices.CreateCorrection(original, new DateOnly(2026, 12, 1));
        _invoices.UpdateDraft(_invoices.Get(corr)! with { Number = "RK-10" });
        var result = _workflow.Finalize(corr);

        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));
        Assert.True(Mustang.Validate(result.PdfPath!).Passed);
    }

    [Fact]
    public void Archive_CanBeRelocated_PathIsStoredRelative()
    {
        var id = Draft("RE-MOVE");
        Assert.True(_workflow.Finalize(id).Success);
        Assert.Equal(Path.Combine("Etiketten", "2026", "RE-MOVE.pdf"), _invoices.Get(id)!.PdfPath);

        // Ablage auf neues "Laufwerk" kopieren und dort pruefen
        var newRoot = Path.Combine(_dir, "NeuerServer", "Ablage");
        foreach (var file in Directory.GetFiles(Path.Combine(_dir, "Ablage"), "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(newRoot, Path.GetRelativePath(Path.Combine(_dir, "Ablage"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        var moved = new InvoiceWorkflow(_db, newRoot);
        Assert.True(moved.VerifyArchive(id));
        Assert.Equal(Path.Combine(newRoot, "Etiketten", "2026", "RE-MOVE.pdf"), moved.ResolveArchivePath(_invoices.Get(id)!));
    }

    [Fact]
    public void Finalize_UnknownCountry_ReturnsIssue_InsteadOfCrash()
    {
        var inv = Samples.All().First().Invoice;
        var id = _invoices.CreateDraft(inv with
        {
            SenderId = _senderId,
            Recipient = inv.Recipient with { Address = inv.Recipient.Address with { CountryCode = "UK" } },
        });

        var result = _workflow.Finalize(id);
        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Recipient.Address.CountryCode");
    }

    [Fact]
    public void SafeName_ReplacesInvalidCharacters() =>
        Assert.Equal("RE_2026_01", InvoiceWorkflow.SafeName("RE/2026:01"));
}
