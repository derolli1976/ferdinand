using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Output.Tests;
using Microsoft.Data.Sqlite;

namespace Ferdinand.App.Tests;

/// <summary>Phase 9: Positionen ein-/ausblenden, Drucken, Versanddatum.</summary>
public sealed class Phase9UiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-app-tests", Guid.NewGuid().ToString("N"));
    private readonly AppServices _services;
    private readonly FakeUi _ui = new();
    private readonly long _senderId;

    public Phase9UiTests()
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

    private static void Fill(LineViewModel line, string name, string qty = "1", string price = "10")
    {
        line.Name = name;
        line.Quantity = qty;
        line.GrossPrice = price;
    }

    // ------------------------------------------------------------------ Positionen

    [Fact]
    public void NewInvoice_ShowsOneLine_MoreCanBeAdded_UpToThree()
    {
        var vm = new InvoiceEditorViewModel(_services, _ui);
        Assert.Equal([true, false, false], vm.Lines.Select(l => l.IsShown));
        Assert.True(vm.CanAddLine);

        vm.AddLineCommand.Execute(null);
        vm.AddLineCommand.Execute(null);
        Assert.All(vm.Lines, l => Assert.True(l.IsShown));
        Assert.False(vm.CanAddLine);
        vm.AddLineCommand.Execute(null); // nichts passiert
        Assert.False(vm.IsDirty);        // Einblenden allein ist keine Änderung
    }

    [Fact]
    public void RemoveMiddleLine_NextLineMovesUp_LastIsHiddenAndEmpty()
    {
        var vm = new InvoiceEditorViewModel(_services, _ui);
        vm.AddLineCommand.Execute(null);
        vm.AddLineCommand.Execute(null);
        Fill(vm.Lines[0], "Eins");
        Fill(vm.Lines[1], "Zwei");
        Fill(vm.Lines[2], "Drei", "2", "abc"); // auch ungültige Eingaben rücken unverändert nach
        vm.Lines[2].TaxCategory = TaxCategory.E;
        vm.Lines[2].ExemptionReason = "Eigener Grund";

        vm.RemoveLineCommand.Execute(vm.Lines[1]);

        Assert.Equal("Drei", vm.Lines[1].Name);
        Assert.Equal("abc", vm.Lines[1].GrossPrice);
        Assert.Equal(TaxCategory.E, vm.Lines[1].TaxCategory);
        Assert.Equal("Eigener Grund", vm.Lines[1].ExemptionReason);
        Assert.False(vm.Lines[2].IsShown);
        Assert.True(vm.Lines[2].IsEmpty);
        Assert.True(vm.CanAddLine);
        Assert.True(vm.IsDirty);
        Assert.Contains(vm.Issues, i => i.StartsWith("Position 2: Einzelpreis"));
    }

    [Fact]
    public void FirstLine_CannotBeRemoved()
    {
        var vm = new InvoiceEditorViewModel(_services, _ui);
        Fill(vm.Lines[0], "Eins");
        vm.RemoveLineCommand.Execute(vm.Lines[0]);
        Assert.True(vm.Lines[0].IsShown);
        Assert.Equal("Eins", vm.Lines[0].Name);
    }

    [Fact]
    public void OpenedDraft_ShowsAsManyLinesAsItHas()
    {
        var two = Samples.Invoice("RE-2", Samples.Line("a", 1, "STK", 1m), Samples.Line("b", 1, "STK", 2m)) with { SenderId = _senderId };
        var vm = new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(_services.Invoices.CreateDraft(two)));
        Assert.Equal([true, true, false], vm.Lines.Select(l => l.IsShown));
        Assert.True(vm.CanAddLine);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void Cancellation_CannotAddOrRemoveLines()
    {
        var id = _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-S" });
        Assert.True(_services.Workflow.Finalize(id).Success);
        var storno = _services.Invoices.CreateCorrection(id, DateOnly.FromDateTime(DateTime.Today), cancellation: true);
        var vm = new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(storno));

        var count = vm.Lines.Count(l => l.IsShown);
        Assert.False(vm.CanAddLine);
        vm.AddLineCommand.Execute(null);
        vm.RemoveLineCommand.Execute(vm.Lines[count - 1]);
        Assert.Equal(count, vm.Lines.Count(l => l.IsShown));
    }

    // ------------------------------------------------------------------ Drucken, Versanddatum

    private (MainViewModel Main, long Id) FinalizedSelected(string number = "RE-P")
    {
        var id = _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = number });
        Assert.True(_services.Workflow.Finalize(id).Success);
        var main = new MainViewModel(_services, _ui);
        main.Selected = main.Invoices.Single(r => r.Number == number);
        return (main, id);
    }

    [Fact]
    public void Print_FinalizedInvoice_OpensArchivedPdf()
    {
        var (main, id) = FinalizedSelected();
        Assert.True(main.PrintCommand.CanExecute(null));
        main.PrintCommand.Execute(null);
        var path = Assert.Single(_ui.PrintedFiles);
        Assert.Equal(_services.Workflow.ResolveArchivePath(_services.Invoices.Get(id)!), path);
    }

    [Fact]
    public void Print_ChangedArchiveFile_IsRefused()
    {
        var (main, id) = FinalizedSelected();
        var path = _services.Workflow.ResolveArchivePath(_services.Invoices.Get(id)!)!;
        File.SetAttributes(path, FileAttributes.Normal);
        File.AppendAllText(path, "manipuliert");

        main.PrintCommand.Execute(null);
        Assert.Empty(_ui.PrintedFiles);
        Assert.Contains(_ui.Messages, m => m.Contains("fehlt oder wurde verändert"));
    }

    [Fact]
    public void Print_NotForDrafts()
    {
        _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-E" });
        var main = new MainViewModel(_services, _ui);
        main.Selected = main.Invoices.Single(r => r.Number == "RE-E");
        Assert.False(main.PrintCommand.CanExecute(null));
    }

    [Fact]
    public void MarkSent_AsksForDate_RangeFromFinalizationToToday()
    {
        var (main, id) = FinalizedSelected();
        var today = DateOnly.FromDateTime(DateTime.Today);
        main.MarkSentCommand.Execute(null);

        Assert.Contains(_ui.Messages, m => m.StartsWith("DATE: Als versendet markieren") && m.EndsWith($"[{today:yyyy-MM-dd}..{today:yyyy-MM-dd}]"));
        Assert.Equal(today, DateOnly.FromDateTime(_services.Invoices.Get(id)!.SentAt!.Value.LocalDateTime));
    }

    [Fact]
    public void MarkSent_Cancel_OrDateOutOfRange_LeavesInvoiceUnsent()
    {
        var (main, id) = FinalizedSelected();
        _ui.DateAnswer = (_, _, _) => null;
        main.MarkSentCommand.Execute(null);
        Assert.Null(_services.Invoices.Get(id)!.SentAt);

        main.Selected = main.Invoices.Single(r => r.Number == "RE-P");
        _ui.DateAnswer = (_, _, max) => max.AddDays(1);
        main.MarkSentCommand.Execute(null);
        Assert.Null(_services.Invoices.Get(id)!.SentAt);
        Assert.Contains(_ui.Messages, m => m.Contains("Das Versanddatum muss zwischen"));
    }

    [Fact]
    public void SentAt_PastDayIsNoon_ButNeverBeforeFinalization_TodayIsNow()
    {
        var today = new DateOnly(2026, 11, 23);
        var finalized = new DateTimeOffset(2026, 11, 20, 15, 30, 0, TimeSpan.FromHours(1));

        Assert.Equal(new DateTime(2026, 11, 21, 12, 0, 0), MainViewModel.SentAt(new DateOnly(2026, 11, 21), today, finalized).DateTime);
        Assert.Equal(finalized, MainViewModel.SentAt(new DateOnly(2026, 11, 20), today, finalized));
        Assert.True((DateTimeOffset.Now - MainViewModel.SentAt(today, today, finalized)).Duration() < TimeSpan.FromMinutes(1));
    }
}
