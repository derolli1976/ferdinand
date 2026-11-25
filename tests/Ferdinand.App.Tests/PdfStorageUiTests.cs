using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>
/// PDF aus der Datenbank (SQL Server, LocalDB) öffnen, drucken, im Explorer zeigen, speichern und prüfen; PDF-Ablage
/// für alle Benutzer wählen (Admin-PIN).
/// </summary>
public sealed class PdfStorageUiTests : IDisposable
{
    private readonly TempDirectory _temp = new("ferdinand-app-tests");
    private readonly LocalDb.TestDatabase _sql = LocalDb.CreateDatabase();
    private readonly string _copies;
    private readonly AppServices _services;
    private readonly long _senderId;
    private readonly FakeUi _ui = new();

    public PdfStorageUiTests()
    {
        _services = new AppServices(new AppSettings
        {
            DatabaseKind = DatabaseKind.SqlServer, SqlServerConnectionString = _sql.ConnectionString, ArchiveDirectory = _temp.Combine("Ablage"),
        });
        _senderId = _services.Senders.Insert(Samples.Sender() with { Id = 0 });
        _copies = PdfCopies.Folder;
    }

    public void Dispose()
    {
        _sql.Dispose();
        _temp.Dispose();
    }

    private (MainViewModel Main, long Id) FinalizedSelected(string number = "RE-2026-0001")
    {
        var id = _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = number });
        var result = _services.Workflow.Finalize(id);
        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));
        var main = new MainViewModel(_services, _ui);
        main.Selected = main.Invoices.Single(r => r.Number == number);
        return (main, id);
    }

    private byte[] DatabasePdf(long id) => _services.Invoices.GetPdf(id)!;

    private string ArchiveFile(long id) => _services.Workflow.ResolveArchivePath(_services.Invoices.Get(id)!)!;

    // ------------------------------------------------------------------ Öffnen, Drucken, Versand

    [Fact]
    public void OpenAndPrint_UseTemporaryCopyOfDatabasePdf_NamedLikeTheInvoice()
    {
        var (main, id) = FinalizedSelected();
        main.OpenPdfCommand.Execute(null);
        main.PrintCommand.Execute(null);

        foreach (var path in new[] { Assert.Single(_ui.OpenedFiles), Assert.Single(_ui.PrintedFiles) })
        {
            Assert.StartsWith(_copies, path);
            Assert.Equal("RE-2026-0001.pdf", Path.GetFileName(path));
            Assert.Equal(DatabasePdf(id), File.ReadAllBytes(path));
            Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
        }
    }

    [Fact]
    public void ShowInExplorer_DatabaseAndFile_ShowsArchiveFile()
    {
        var (main, id) = FinalizedSelected();
        main.ShowPdfInExplorerCommand.Execute(null);
        Assert.Equal(ArchiveFile(id), Assert.Single(_ui.ShownInExplorer));
    }

    [Fact]
    public void ShowInExplorer_DatabaseOnly_ShowsTemporaryCopy()
    {
        _services.PdfStorage.Set(PdfStorageMode.DatabaseOnly);
        var (main, id) = FinalizedSelected();
        main.ShowPdfInExplorerCommand.Execute(null);
        var path = Assert.Single(_ui.ShownInExplorer);
        Assert.StartsWith(_copies, path);
        Assert.Equal(DatabasePdf(id), File.ReadAllBytes(path));
        Assert.False(Directory.Exists(_temp.Combine("Ablage")));
    }

    [Fact]
    public void ShowInExplorer_ModifiedArchiveFile_ShowsCopyFromDatabaseInstead()
    {
        var (main, id) = FinalizedSelected();
        var file = ArchiveFile(id);
        File.SetAttributes(file, FileAttributes.Normal);
        File.AppendAllText(file, "manipuliert");
        main.ShowPdfInExplorerCommand.Execute(null);
        var path = Assert.Single(_ui.ShownInExplorer);
        Assert.StartsWith(_copies, path);
        Assert.Equal(DatabasePdf(id), File.ReadAllBytes(path));
    }

    [Fact]
    public void SaveAs_WritesDatabasePdf()
    {
        var (main, id) = FinalizedSelected();
        _ui.SaveFile = _temp.Combine("versand", "rechnung.pdf");
        Directory.CreateDirectory(_temp.Combine("versand"));
        main.SavePdfAsCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.StartsWith("SAVE: ") && m.EndsWith("RE-2026-0001.pdf"));
        Assert.Equal(DatabasePdf(id), File.ReadAllBytes(_ui.SaveFile));
    }

    // ------------------------------------------------------------------ Prüfen und Wiederherstellen

    [Fact]
    public void Verify_Intact_ReportsBoth()
    {
        var (main, _) = FinalizedSelected();
        main.VerifyCommand.Execute(null);
        var info = Assert.Single(_ui.Messages);
        Assert.StartsWith("INFO: ", info);
        Assert.Contains("PDF in der Datenbank ist unverändert", info);
        Assert.Contains("Datei in der Ablage ist unverändert", info);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Verify_MissingFile_OffersRestore(bool restore)
    {
        var (main, id) = FinalizedSelected();
        var file = ArchiveFile(id);
        File.SetAttributes(file, FileAttributes.Normal);
        File.Delete(file);
        _ui.ConfirmAnswer = restore;

        main.VerifyCommand.Execute(null);
        Assert.Contains("Datei in der Ablage fehlt", _ui.Messages[0]);
        Assert.Contains("wiederherstellen?", _ui.Messages[0]);
        Assert.Equal(restore, File.Exists(file));
        if (restore) Assert.Contains("wurde wiederhergestellt", _ui.Messages[1]);
    }

    [Fact]
    public void Verify_DatabaseOnly_NoFileExpected()
    {
        _services.PdfStorage.Set(PdfStorageMode.DatabaseOnly);
        var (main, _) = FinalizedSelected();
        main.VerifyCommand.Execute(null);
        var info = Assert.Single(_ui.Messages);
        Assert.StartsWith("INFO: ", info);
        Assert.Contains("nicht vorgesehen", info);
    }

    // ------------------------------------------------------------------ PDF-Ablage wählen

    [Fact]
    public void EditPdfStorage_ChoosesForAllUsers()
    {
        var main = new MainViewModel(_services, _ui);
        Assert.True(main.CanChoosePdfStorage);
        _ui.ChoiceAnswers.Enqueue(1);
        main.EditPdfStorageCommand.Execute(null);
        Assert.Equal(PdfStorageMode.DatabaseOnly, _services.PdfStorage.Mode);
        Assert.Contains(_ui.Messages, m => m.Contains("nur in der Datenbank gespeichert"));

        main.EditPdfStorageCommand.Execute(null); // Abbrechen
        Assert.Equal(PdfStorageMode.DatabaseOnly, _services.PdfStorage.Mode);
    }

    [Fact]
    public void EditPdfStorage_NeedsAdminPin()
    {
        _services.AdminLock.SetPin("1234");
        var services = new AppServices(_services.Settings); // neue Sitzung: gesperrt
        var main = new MainViewModel(services, _ui);

        _ui.PinAnswers.Enqueue("falsch");
        main.EditPdfStorageCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.Contains("PIN ist falsch"));
        Assert.DoesNotContain(_ui.Messages, m => m.StartsWith("CHOOSE: "));

        _ui.PinAnswers.Enqueue("1234");
        _ui.ChoiceAnswers.Enqueue(1);
        main.EditPdfStorageCommand.Execute(null);
        Assert.Equal(PdfStorageMode.DatabaseOnly, services.PdfStorage.Mode);
    }

    [Fact]
    public void EditPdfStorage_DatabaseAndFileWithoutArchive_WarnsButSaves()
    {
        var services = new AppServices(_services.Settings with { ArchiveDirectory = null });
        services.PdfStorage.Set(PdfStorageMode.DatabaseOnly);
        var main = new MainViewModel(services, _ui);
        _ui.ChoiceAnswers.Enqueue(0);
        main.EditPdfStorageCommand.Execute(null);
        Assert.Equal(PdfStorageMode.DatabaseAndFile, services.PdfStorage.Mode);
        Assert.Contains(_ui.Messages, m => m.Contains("keine Ablage eingetragen"));
    }

    [Fact]
    public void OpenArchive_WithoutArchive_ExplainsDatabaseOnly()
    {
        var main = new MainViewModel(new AppServices(_services.Settings with { ArchiveDirectory = null }), _ui);
        main.OpenArchiveCommand.Execute(null);
        Assert.Contains("nur in der Datenbank", Assert.Single(_ui.Messages));
    }

    [Fact]
    public void StatusBarAndAbout_WithoutArchive_SayDatabaseOnly()
    {
        var settings = _services.Settings with { ArchiveDirectory = null };
        Assert.EndsWith("Ablage: keine (PDFs nur in der Datenbank)", new MainViewModel(new AppServices(settings), _ui).Location);
        Assert.Equal("keine (PDFs nur in der Datenbank)", new AboutViewModel(settings).ArchiveDirectory);
    }

    // ------------------------------------------------------------------ Finalisieren in der Maske

    [Fact]
    public void Editor_DatabaseGoneRightAfterFinalize_StillCloses()
    {
        var vm = new InvoiceEditorViewModel(_services, _ui);
        AppTestContext.FillValid(vm, "RE-2026-0010");
        bool? closed = null;
        vm.CloseRequested += (_, saved) => closed = saved;
        var tookOffline = false;
        _ui.ConfirmAnswers.Enqueue(true); // finalisieren?
        _ui.ConfirmAnswers.Enqueue(true); // PDF jetzt öffnen?
        _ui.WhileConfirming = message =>
        {
            if (!message.Contains("PDF jetzt öffnen?")) return;
            LocalDb.SetOffline(_sql.Name, offline: true);
            tookOffline = true;
        };
        try
        {
            vm.FinalizeInvoiceCommand.Execute(null);
        }
        finally
        {
            if (tookOffline) LocalDb.SetOffline(_sql.Name, offline: false);
        }

        Assert.True(closed);
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Die Rechnung ist finalisiert, das PDF konnte aber nicht geöffnet werden"));
        Assert.Empty(_ui.OpenedFiles);
    }

    [Fact]
    public void Editor_FinalizeDatabaseOnly_ReportsDatabase_AndOpensCopy()
    {
        _services.PdfStorage.Set(PdfStorageMode.DatabaseOnly);
        var vm = new InvoiceEditorViewModel(_services, _ui);
        vm.SelectedSender = vm.Senders.Single(s => s.Id == _senderId);
        AppTestContext.FillValid(vm, "RE-2026-0009");
        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Contains(_ui.Messages, m => m.Contains("das PDF ist in der Datenbank gespeichert"));
        var opened = Assert.Single(_ui.OpenedFiles);
        Assert.StartsWith(_copies, opened);
        Assert.Equal("RE-2026-0009.pdf", Path.GetFileName(opened));
    }
}
