using System.ComponentModel;
using System.Windows.Data;
using DocumentFormat.OpenXml.Packaging;
using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Output.Tests;
using Microsoft.Data.Sqlite;

namespace Ferdinand.App.Tests;

/// <summary>Phase 10: Rechnungsliste als Excel/PDF exportieren und drucken.</summary>
public sealed class Phase10UiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-app-tests", Guid.NewGuid().ToString("N"));
    private readonly AppServices _services;
    private readonly FakeUi _ui = new();
    private readonly long _senderId;

    public Phase10UiTests()
    {
        _services = new AppServices(new AppSettings { DataDirectory = _dir });
        _senderId = _services.Senders.Insert(Samples.Sender() with { Id = 0 });
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir))
            foreach (var f in Directory.GetFiles(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private long Finalized(string number, Invoice? invoice = null)
    {
        var id = _services.Invoices.CreateDraft((invoice ?? Samples.All().First().Invoice) with { SenderId = _senderId, Number = number });
        Assert.True(_services.Workflow.Finalize(id).Success);
        return id;
    }

    [Fact]
    public void Entries_CorrectionsNegative_NetAndTaxFromLines_CustomerNumber()
    {
        var a = Finalized("RE-1", Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice);
        var ko = _services.Invoices.CreateCorrection(a, DateOnly.FromDateTime(DateTime.Today));
        var koInvoice = _services.Invoices.Get(ko)!;
        _services.Invoices.UpdateDraft(koInvoice with { Number = "KO-1", Lines = [koInvoice.Lines[0]] });
        Assert.True(_services.Workflow.Finalize(ko).Success);

        var main = new MainViewModel(_services, _ui);
        var entries = main.ListEntries();
        var re = entries.Single(e => e.Number == "RE-1");
        var correction = entries.Single(e => e.Number == "KO-1");

        Assert.Equal(610.60m, re.Gross);
        Assert.Equal(re.Gross, re.Net + re.Tax);                 // Beispiel ohne Rundungsdifferenz
        Assert.True(correction.Gross < 0 && correction.Net < 0 && correction.Tax < 0);
        Assert.Equal("10001", re.CustomerNumber);
        Assert.StartsWith("Korrektur", correction.Kind);
        Assert.Equal("teilweise korrigiert", re.Correction);
    }

    [Fact]
    public void Entries_FollowFilter_AndSortingOfTheView()
    {
        Finalized("RE-B");
        Finalized("RE-A");
        _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-C" });
        var main = new MainViewModel(_services, _ui);

        main.StatusFilter = main.StatusOptions.Single(o => o.Value == InvoiceStatus.Finalized);
        Assert.Equal(["RE-A", "RE-B"], main.ListEntries().Select(e => e.Number).Order());
        Assert.Equal("Status: " + main.StatusFilter.Label, main.ListInfo().Filter);

        main.StatusFilter = main.StatusOptions[0];
        var view = CollectionViewSource.GetDefaultView(main.Invoices);
        view.SortDescriptions.Add(new SortDescription("Number", ListSortDirection.Ascending));
        Assert.Equal(["RE-A", "RE-B", "RE-C"], main.ListEntries().Select(e => e.Number));
        view.SortDescriptions.Clear();
        view.SortDescriptions.Add(new SortDescription("Number", ListSortDirection.Descending));
        Assert.Equal(["RE-C", "RE-B", "RE-A"], main.ListEntries().Select(e => e.Number));
        Assert.Equal("Alle Rechnungen", main.ListInfo().Filter);
    }

    [Fact]
    public void Entries_SortByValue_NotByFormattedText_LikeTheView()
    {
        // Betrag 9 / 10 / 100 und Datum über den Jahreswechsel: als Text sortiert wäre die Reihenfolge eine andere
        void Draft(string number, decimal price, DateOnly date) =>
            _services.Invoices.CreateDraft(Samples.Invoice(number, Samples.Line("x", 1, "STK", price)) with { SenderId = _senderId, InvoiceDate = date });
        Draft("RE-9", 9m, new DateOnly(2026, 1, 5));
        Draft("RE-100", 100m, new DateOnly(2025, 12, 10));
        Draft("RE-10", 10m, new DateOnly(2025, 3, 20));
        var main = new MainViewModel(_services, _ui);
        var view = CollectionViewSource.GetDefaultView(main.Invoices);

        // Spalten „Betrag“ und „Datum“ sortieren nach dem Wert (SortMemberPath in MainWindow.xaml)
        view.SortDescriptions.Add(new SortDescription("Summary.GrossTotal", ListSortDirection.Ascending));
        Assert.Equal(["RE-9", "RE-10", "RE-100"], main.ListEntries().Select(e => e.Number));
        Assert.Equal(["RE-9", "RE-10", "RE-100"], view.Cast<InvoiceRow>().Select(r => r.Number));

        view.SortDescriptions.Clear();
        view.SortDescriptions.Add(new SortDescription("Summary.InvoiceDate", ListSortDirection.Ascending));
        Assert.Equal(["RE-10", "RE-100", "RE-9"], main.ListEntries().Select(e => e.Number));
        Assert.Equal(["RE-10", "RE-100", "RE-9"], view.Cast<InvoiceRow>().Select(r => r.Number));
    }

    [Fact]
    public void Search_UsesLoadedSenderNames_RefreshReloadsThem()
    {
        Finalized("RE-1");
        var main = new MainViewModel(_services, _ui);
        var oldName = main.Invoices.Single().SenderName;

        // Umbenennen an der Liste vorbei: die Suche fragt die Firmen nicht bei jedem Tastendruck neu ab
        _services.Senders.Update(_services.Senders.Get(_senderId)! with { ShortName = "Neuname" });
        main.Search = "RE";
        Assert.Equal(oldName, main.Invoices.Single().SenderName);

        main.Refresh(); // z. B. nach „Stammdaten → Absendefirmen…“
        Assert.Equal("Neuname", main.Invoices.Single().SenderName);
    }

    [Fact]
    public void ExportExcel_WritesWorkbook_AsksToOpen()
    {
        Finalized("RE-1");
        var main = new MainViewModel(_services, _ui);
        _ui.SaveFile = Path.Combine(_dir, "liste.xlsx");
        _ui.ConfirmAnswer = true;

        main.ExportListExcelCommand.Execute(null);

        Assert.Contains(_ui.Messages, m => m.StartsWith("SAVE: Rechnungsliste als Excel exportieren: Rechnungsliste_") && m.EndsWith(".xlsx"));
        using (var doc = SpreadsheetDocument.Open(_ui.SaveFile, false)) Assert.NotNull(doc.WorkbookPart);
        Assert.Equal(_ui.SaveFile, Assert.Single(_ui.OpenedFiles));
    }

    [Fact]
    public void ExportPdf_Cancelled_WritesNothing()
    {
        var main = new MainViewModel(_services, _ui);
        _ui.SaveFile = null;
        main.ExportListPdfCommand.Execute(null);
        Assert.Empty(Directory.GetFiles(_dir, "*.pdf"));
        Assert.DoesNotContain(_ui.Messages, m => m.StartsWith("CONFIRM"));
    }

    [Fact]
    public void ExportPdf_FileLocked_ShowsError()
    {
        var main = new MainViewModel(_services, _ui);
        _ui.SaveFile = Path.Combine(_dir, "offen.pdf");
        using var locked = new FileStream(_ui.SaveFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        main.ExportListPdfCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Die Datei konnte nicht gespeichert werden"));
    }

    [Fact]
    public void PrintList_ShowsPdf_AndDeletesTemporaryFile()
    {
        Finalized("RE-1");
        var main = new MainViewModel(_services, _ui);
        main.PrintListCommand.Execute(null);

        var path = Assert.Single(_ui.PrintedFiles);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(_ui.PrintedContents.Single(), 0, 4));
        Assert.False(File.Exists(path));
    }
}
