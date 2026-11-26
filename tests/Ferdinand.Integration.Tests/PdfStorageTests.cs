using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.TestSupport;

namespace Ferdinand.Integration.Tests;

/// <summary>
/// PDF-Ablage bei SQL Server (LocalDB): PDF in der Datenbank (maßgeblich) und/oder als Datei, Prüfen beider Kopien,
/// Wiederherstellen der Datei aus der Datenbank; Einstellung für alle Benutzer. SQLite bleibt bei der Datei.
/// </summary>
public sealed class PdfStorageTests : IDisposable
{
    private readonly TempDirectory _temp = new("ferdinand-it");
    private readonly LocalDb.TestDatabase _sql = LocalDb.Rent();
    private readonly InvoiceRepository _invoices;
    private readonly PdfStorage _storage;
    private readonly long _senderId;

    public PdfStorageTests()
    {
        _invoices = new InvoiceRepository(_sql.Db);
        _storage = new PdfStorage(new SettingsRepository(_sql.Db), _invoices.SupportsPdfStorage);
        _senderId = new SenderRepository(_sql.Db).Insert(Samples.Sender() with { Id = 0 });
    }

    public void Dispose()
    {
        _sql.Dispose();
        _temp.Dispose();
    }

    private string Archive => _temp.Combine("Ablage");

    private InvoiceWorkflow Workflow(string? archive = null) => new(_sql.Db, archive ?? Archive) { StorageMode = () => _storage.Mode };

    private long Draft(string number = "RE-2026-0001") =>
        _invoices.CreateDraft(Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with { SenderId = _senderId, Number = number });

    /// <summary>Manipulation „am Programm vorbei“ als Datenbankbesitzer (Sperr-Trigger kurz aus).</summary>
    private void Tamper(string sql) => _sql.RunScript(
        $"DISABLE TRIGGER ferdinand.trg_invoice_documents_locked ON ferdinand.invoice_documents;\n{sql}\n" +
        "ENABLE TRIGGER ferdinand.trg_invoice_documents_locked ON ferdinand.invoice_documents;");

    private static void AssertSuccess(FinalizeResult r) => Assert.True(r.Success, string.Join("; ", r.Issues.Select(i => i.Message)));

    // ------------------------------------------------------------------ Einstellung

    [Fact]
    public void Setting_DefaultsToDatabaseAndFile_AndIsSharedByAllSessions()
    {
        Assert.True(_storage.IsSelectable);
        Assert.Equal(PdfStorageMode.DatabaseAndFile, _storage.Mode);
        _storage.Set(PdfStorageMode.DatabaseOnly);
        var otherSession = new PdfStorage(new SettingsRepository(_sql.Db), databaseSupportsPdf: true);
        Assert.Equal(PdfStorageMode.DatabaseOnly, otherSession.Mode);
        Assert.Throws<InvalidOperationException>(() => _storage.Set(PdfStorageMode.File));
    }

    [Fact]
    public void Setting_Sqlite_IsAlwaysFile_AndNotSelectable()
    {
        var db = new SqliteDatabase(_temp.Combine("sqlite", "daten.db"));
        Directory.CreateDirectory(_temp.Combine("sqlite"));
        db.EnsureCreated();
        var storage = new PdfStorage(new SettingsRepository(db), new InvoiceRepository(db).SupportsPdfStorage);
        Assert.False(storage.IsSelectable);
        Assert.Equal(PdfStorageMode.File, storage.Mode);
        Assert.Throws<InvalidOperationException>(() => storage.Set(PdfStorageMode.DatabaseOnly));
    }

    // ------------------------------------------------------------------ Finalisieren

    [Fact]
    public void DatabaseAndFile_StoresSamePdfInBoth()
    {
        var id = Draft();
        var result = Workflow().Finalize(id);
        AssertSuccess(result);

        var file = File.ReadAllBytes(result.PdfPath!);
        Assert.Equal(file, _invoices.GetPdf(id));
        Assert.Equal(new ArchiveCheck(PdfCopyState.Ok, PdfCopyState.Ok, result.PdfPath), Workflow().CheckArchive(id));
        Assert.Equal(file, Workflow().LoadPdf(id).Pdf);
        Assert.True(Mustang.Validate(result.PdfPath!).Passed);
    }

    [Fact]
    public void DatabaseOnly_WritesNoFile_ButReservesThePath()
    {
        _storage.Set(PdfStorageMode.DatabaseOnly);
        var id = Draft();
        var result = Workflow().Finalize(id);
        AssertSuccess(result);

        Assert.Null(result.PdfPath);
        Assert.False(Directory.Exists(Archive));
        Assert.Equal(Path.Combine("Etiketten", "2026", "RE-2026-0001.pdf"), _invoices.Get(id)!.PdfPath);
        var check = Workflow().CheckArchive(id);
        Assert.Equal((PdfCopyState.Ok, PdfCopyState.NotStored), (check.Database, check.File));
        Assert.True(check.IsIntact);
        Assert.False(check.CanRestoreFile);
        Assert.NotNull(Workflow().LoadPdf(id).Pdf);

        // ohne Ablage genauso
        var other = Draft("RE-2026-0002");
        AssertSuccess(Workflow(archive: "").Finalize(other));
        Assert.Equal((PdfCopyState.Ok, PdfCopyState.NotStored),
                     (Workflow(archive: "").CheckArchive(other).Database, Workflow(archive: "").CheckArchive(other).File));
    }

    [Fact]
    public void DatabaseAndFile_WithoutArchive_RefusesToFinalize()
    {
        var id = Draft();
        var result = Workflow(archive: "").Finalize(id);
        Assert.False(result.Success);
        Assert.Contains("keine Ablage", Assert.Single(result.Issues).Message);
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(id)!.Status);
    }

    [Fact]
    public void DatabaseOnly_SameFileNameAsAnotherInvoice_IsStillRejected()
    {
        _storage.Set(PdfStorageMode.DatabaseOnly);
        AssertSuccess(Workflow().Finalize(Draft("A/1")));
        var result = Workflow().Finalize(Draft("A_1"));
        Assert.False(result.Success);
        Assert.Contains("denselben Dateinamen", result.Issues[0].Message);
    }

    // ------------------------------------------------------------------ Prüfen und Wiederherstellen

    [Fact]
    public void ModifiedFile_DatabaseStaysAuthoritative_FileIsRestored_OldOneKeptAside()
    {
        var id = Draft();
        var path = Workflow().Finalize(id).PdfPath!;
        var original = File.ReadAllBytes(path);
        File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllBytes(path, [.. original, 0x20]);
        File.SetAttributes(path, FileAttributes.ReadOnly); // wie in der Ablage: schreibgeschützt

        var check = Workflow().CheckArchive(id);
        Assert.Equal((PdfCopyState.Ok, PdfCopyState.Modified), (check.Database, check.File));
        Assert.True(check.IsIntact);
        Assert.True(check.CanRestoreFile);
        Assert.Equal(original, Workflow().LoadPdf(id).Pdf); // Öffnen/Drucken nutzen das PDF der Datenbank
        Assert.Contains("verändert", check.Describe());

        Assert.Equal(path, Workflow().RestoreFile(id));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
        var aside = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, "RE-2026-0001.abweichend-*.pdf"));
        Assert.Equal(original.Length + 1, new FileInfo(aside).Length);
        Assert.Equal(PdfCopyState.Ok, Workflow().CheckArchive(id).File);
    }

    [Fact]
    public void MissingFile_IsRestored()
    {
        var id = Draft();
        var path = Workflow().Finalize(id).PdfPath!;
        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path);

        var check = Workflow().CheckArchive(id);
        Assert.Equal(PdfCopyState.Missing, check.File);
        Assert.True(check.CanRestoreFile);
        Workflow().RestoreFile(id);
        Assert.Equal(_invoices.GetPdf(id), File.ReadAllBytes(path));

        // Bearbeitungsprotokoll: angelegt, finalisiert, Datei wiederhergestellt
        Assert.Equal([AuditActions.Created, AuditActions.Finalized, AuditActions.FileRestored],
                     new AuditRepository(_sql.Db).ForEntity(AuditEntity.Invoice, id).Select(e => e.Action));
    }

    [Fact]
    public void SwitchFromDatabaseOnlyToFile_MissingFileCanBeWrittenLater()
    {
        _storage.Set(PdfStorageMode.DatabaseOnly);
        var id = Draft();
        AssertSuccess(Workflow().Finalize(id));
        _storage.Set(PdfStorageMode.DatabaseAndFile);

        var check = Workflow().CheckArchive(id);
        Assert.Equal(PdfCopyState.Missing, check.File);
        var path = Workflow().RestoreFile(id);
        Assert.Equal(Path.Combine(Archive, "Etiketten", "2026", "RE-2026-0001.pdf"), path);
    }

    [Fact]
    public void ModifiedDatabasePdf_IsNotUsed_EvenIfFileIsIntact()
    {
        var id = Draft();
        AssertSuccess(Workflow().Finalize(id));
        Tamper($"UPDATE ferdinand.invoice_documents SET pdf = 0x255044462D WHERE invoice_id = {id};");

        var (pdf, check) = Workflow().LoadPdf(id);
        Assert.Null(pdf);
        Assert.Equal((PdfCopyState.Modified, PdfCopyState.Ok), (check.Database, check.File));
        Assert.False(check.IsIntact);
        Assert.False(check.CanRestoreFile);
        Assert.Throws<InvalidOperationException>(() => Workflow().RestoreFile(id));
    }

    [Fact]
    public void InvoiceWithoutDatabasePdf_FallsBackToFile()
    {
        // z. B. vor M4b auf SQL Server finalisiert (nur Datei)
        var id = Draft();
        var path = Workflow().Finalize(id).PdfPath!;
        Tamper($"DELETE FROM ferdinand.invoice_documents WHERE invoice_id = {id};");

        var (pdf, check) = Workflow().LoadPdf(id);
        Assert.Equal((PdfCopyState.NotStored, PdfCopyState.Ok), (check.Database, check.File));
        Assert.Equal(File.ReadAllBytes(path), pdf);
        Assert.False(check.CanRestoreFile);
    }
}
