using ERechnung.App.Services;
using ERechnung.App.ViewModels;
using ERechnung.Application;
using ERechnung.Core.Model;
using ERechnung.Output.Tests;
using Microsoft.Data.Sqlite;

namespace ERechnung.App.Tests;

/// <summary>Protokollierende Dialog-Attrappe.</summary>
internal sealed class FakeUi : IUiService
{
    public List<string> Messages { get; } = [];
    public bool ConfirmAnswer { get; set; } = true;
    public List<InvoiceEditorViewModel> OpenedEditors { get; } = [];
    public List<string> OpenedFiles { get; } = [];

    public void Info(string message) => Messages.Add("INFO: " + message);
    public void Error(string message) => Messages.Add("ERROR: " + message);
    public bool Confirm(string message) { Messages.Add("CONFIRM: " + message); return ConfirmAnswer; }
    public bool? ShowEditor(InvoiceEditorViewModel editor) { OpenedEditors.Add(editor); return false; }
    public List<LayoutEditorViewModel> OpenedLayoutEditors { get; } = [];
    public string? PickFile { get; set; }

    public bool? ShowLayoutEditor(LayoutEditorViewModel editor) { OpenedLayoutEditors.Add(editor); return false; }
    public string? PickPdfFile() => PickFile;
    public void OpenFile(string path) => OpenedFiles.Add(path);
    public void OpenFolder(string path) { }
}

public sealed class ViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "erechnung-app-tests", Guid.NewGuid().ToString("N"));
    private readonly AppServices _services;
    private readonly FakeUi _ui = new();
    private readonly long _senderId;

    public ViewModelTests()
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

    private InvoiceEditorViewModel NewEditor() => new(_services, _ui);

    private static void FillValid(InvoiceEditorViewModel vm, string number = "RE-1")
    {
        vm.Number = number;
        vm.RecipientName = "Kunde AG";
        vm.RecipientStreet = "Kundenweg 5";
        vm.RecipientPostcode = "54321";
        vm.RecipientCity = "Kundenstadt";
        vm.Lines[0].Name = "Etiketten";
        vm.Lines[0].Description = "Format 50x30 mm\nweiß";
        vm.Lines[0].Quantity = "25";
        vm.Lines[0].UnitKey = "TSD";
        vm.Lines[0].GrossPrice = "12,50";
    }

    // ------------------------------------------------------------------ Positionen

    [Theory]
    [InlineData("1.234,5", 1234.5)]
    [InlineData("12,50 €", 12.50)]
    [InlineData("0,0279", 0.0279)]
    [InlineData("25", 25)]
    public void Line_ParsesGermanNumbers(string input, double expected)
    {
        var line = new LineViewModel(1) { Name = "x", Quantity = "1", GrossPrice = input };
        var errors = new List<string>();
        var model = line.ToModel(errors);
        Assert.Empty(errors);
        Assert.Equal((decimal)expected, model!.GrossUnitPrice);
    }

    [Fact]
    public void Line_InvalidNumber_IsReported()
    {
        var errors = new List<string>();
        new LineViewModel(2) { Name = "x", Quantity = "abc", GrossPrice = "1" }.ToModel(errors);
        Assert.Contains(errors, e => e.StartsWith("Position 2: Menge"));
    }

    [Fact]
    public void Line_Empty_IsIgnored() => Assert.Null(new LineViewModel(1).ToModel([]));

    [Fact]
    public void Line_TaxCategoryChange_SetsRateAndDefaultReason_ButKeepsOwnText()
    {
        var line = new LineViewModel(1) { TaxRate = "7" };
        line.TaxCategory = TaxCategory.AE;
        Assert.Equal("0", line.TaxRate);
        Assert.Equal(TaxTexts.DefaultExemptionReason(TaxCategory.AE), line.ExemptionReason);
        Assert.False(line.IsTaxable);

        line.TaxCategory = TaxCategory.K; // Vorbelegung folgt
        Assert.Equal(TaxTexts.DefaultExemptionReason(TaxCategory.K), line.ExemptionReason);

        line.ExemptionReason = "Eigener Text";
        line.TaxCategory = TaxCategory.E; // eigener Text bleibt
        Assert.Equal("Eigener Text", line.ExemptionReason);

        line.TaxCategory = TaxCategory.S;
        Assert.Equal("19", line.TaxRate);
    }

    // ------------------------------------------------------------------ Maske: rechnen und prüfen

    [Fact]
    public void Editor_LiveTotals_AndLineTotal()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].GrossPrice = "12,00"; // 25 Tsd. × 12,00 = 300,00 (ohne Rundungsdifferenz)

        Assert.Equal("300,00 €", vm.Lines[0].LineTotal);
        Assert.Contains(vm.Totals, t => t.Label == "Gesamtbetrag" && t.Amount == "300,00 €" && t.Bold);
        Assert.Contains(vm.Totals, t => t.Label == "darin 19 % USt" && t.Amount == "47,90 €");
        Assert.DoesNotContain(vm.Totals, t => t.Label == "Rundungsdifferenz");
    }

    [Fact]
    public void Editor_RoundingCase_ShowsRoundingRow()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].Quantity = "1";
        vm.Lines[0].UnitKey = "STK";
        vm.Lines[0].GrossPrice = "1,22";

        Assert.Contains(vm.Totals, t => t.Label == "Rundungsdifferenz" && t.Amount == "-0,01 €");
        Assert.Contains(vm.Totals, t => t.Label == "Zahlbetrag" && t.Amount == "1,22 €");
    }

    [Fact]
    public void Editor_ShowsIssues_UntilComplete()
    {
        var vm = NewEditor();
        Assert.True(vm.HasIssues);
        Assert.Contains(vm.Issues, i => i.Contains("Rechnungsnummer"));

        FillValid(vm);
        Assert.False(vm.HasIssues, string.Join("; ", vm.Issues));
        Assert.Equal("Bereit zum Finalisieren", vm.StatusText);
    }

    [Fact]
    public void Editor_RaisesPreviewRequest_OnChange()
    {
        var vm = NewEditor();
        int count = 0;
        vm.PreviewRequested += (_, _) => count++;
        vm.Lines[1].Name = "Neu";
        vm.FreeText = "Danke";
        Assert.True(count >= 2);
        Assert.True(vm.IsDirty);
    }

    [Fact]
    public void Editor_PickRecentText_AppliesAndResets()
    {
        var vm = NewEditor();
        vm.PickPaymentTerms = "Sofort fällig";
        Assert.Equal("Sofort fällig", vm.PaymentTerms);
        Assert.Null(vm.PickPaymentTerms);
    }

    // ------------------------------------------------------------------ Speichern, Laden, Finalisieren

    [Fact]
    public void Editor_Save_CreatesDraft_AndRecipientOnce()
    {
        var vm = NewEditor();
        FillValid(vm);
        Assert.True(vm.TrySave());
        vm.RecipientVatId = "DE123456789";
        Assert.True(vm.TrySave());

        var recipients = _services.Recipients.Search(null);
        var r = Assert.Single(recipients);
        Assert.Equal("DE123456789", r.VatId);

        var stored = _services.Invoices.Get(vm.InvoiceId!.Value)!;
        Assert.Equal(InvoiceStatus.Draft, stored.Status);
        Assert.Equal(r.Id, stored.RecipientId);
        Assert.Equal(25m, Assert.Single(stored.Lines).Quantity);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void Editor_DuplicateWithOtherCustomer_DoesNotOverwriteOriginalRecipient()
    {
        var first = NewEditor();
        FillValid(first);
        first.RecipientVatId = "DE123456789";
        Assert.True(first.TrySave());
        var kundeId = first.RecipientId!.Value;

        // Duplizieren und anderen Kunden eintragen
        var copyId = _services.Invoices.Duplicate(first.InvoiceId!.Value, new DateOnly(2026, 12, 1));
        var copy = new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(copyId));
        copy.RecipientName = "Andere GmbH";
        copy.RecipientStreet = "Andere Straße 1";
        copy.RecipientVatId = "DE999000111";
        Assert.True(copy.TrySave());

        var kunde = _services.Recipients.Get(kundeId)!;
        Assert.Equal("Kunde AG", kunde.Address.Name);
        Assert.Equal("DE123456789", kunde.VatId);
        Assert.Equal(2, _services.Recipients.Search(null).Count);
        Assert.NotEqual(kundeId, copy.RecipientId);

        // Gleicher Kunde mit geänderter Anschrift -> Stammsatz wird aktualisiert, kein neuer
        var again = new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(first.InvoiceId!.Value));
        again.RecipientStreet = "Neuer Weg 9";
        Assert.True(again.TrySave());
        Assert.Equal("Neuer Weg 9", _services.Recipients.Get(kundeId)!.Address.Street);
        Assert.Equal(2, _services.Recipients.Search(null).Count);
    }

    [Fact]
    public void Editor_NumberTaken_IsReported()
    {
        var a = _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-9" });
        Assert.True(_services.Workflow.Finalize(a).Success);

        var vm = NewEditor();
        FillValid(vm, "RE-9");
        Assert.Contains(vm.Issues, i => i.Contains("bereits vergeben"));
        vm.Number = "RE-10";
        Assert.DoesNotContain(vm.Issues, i => i.Contains("bereits vergeben"));
    }

    [Fact]
    public void Editor_Save_WithInvalidNumber_IsRejected()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].GrossPrice = "zwölf";
        Assert.False(vm.TrySave());
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR") && m.Contains("Einzelpreis"));
        Assert.Null(vm.InvoiceId);
    }

    [Fact]
    public void Editor_LoadExisting_RoundTrips()
    {
        var original = Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with { SenderId = _senderId };
        var id = _services.Invoices.CreateDraft(original);

        var vm = new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(id));
        Assert.False(vm.IsDirty);
        var rebuilt = vm.BuildInvoice([]);

        Assert.Equal(original.Lines, rebuilt.Lines);
        Assert.Equal(original.Recipient.Address, rebuilt.Recipient.Address);
        Assert.Equal(original.Number, rebuilt.Number);
        Assert.Equal(original.DueDate, rebuilt.DueDate);
    }

    [Fact]
    public void Editor_Finalize_CreatesArchivedInvoice_AndCloses()
    {
        var vm = NewEditor();
        FillValid(vm);
        bool? closed = null;
        vm.CloseRequested += (_, saved) => closed = saved;

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.True(closed);
        var stored = _services.Invoices.Get(vm.InvoiceId!.Value)!;
        Assert.Equal(InvoiceStatus.Finalized, stored.Status);
        Assert.True(_services.Workflow.VerifyArchive(stored.Id));
        Assert.Single(_ui.OpenedFiles); // "PDF jetzt öffnen?" bejaht
    }

    [Fact]
    public void Editor_Finalize_Declined_KeepsDraft()
    {
        var vm = NewEditor();
        FillValid(vm);
        _ui.ConfirmAnswer = false;
        vm.FinalizeInvoiceCommand.Execute(null);
        Assert.Equal(InvoiceStatus.Draft, _services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void Editor_PreviewFile_IsWritten()
    {
        var vm = NewEditor();
        FillValid(vm);
        var path = vm.WritePreviewFile();
        Assert.True(File.Exists(path));
        File.Delete(path!);
    }

    // ------------------------------------------------------------------ Hauptliste

    [Fact]
    public void Main_ListFiltersAndActions()
    {
        var a = _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-A" });
        Assert.True(_services.Workflow.Finalize(a).Success);
        _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-B" });

        var main = new MainViewModel(_services, _ui);
        Assert.Equal(2, main.Invoices.Count);

        main.StatusFilter = main.StatusOptions.Single(o => o.Value == InvoiceStatus.Draft);
        Assert.Equal("RE-B", Assert.Single(main.Invoices).Number);

        main.StatusFilter = main.StatusOptions[0];
        main.Selected = main.Invoices.Single(r => r.Number == "RE-A");
        Assert.True(main.MarkSentCommand.CanExecute(null));
        Assert.False(main.DeleteDraftCommand.CanExecute(null));
        main.MarkSentCommand.Execute(null);
        Assert.Equal("Versendet", main.Invoices.Single(r => r.Number == "RE-A").Status);

        main.Selected = main.Invoices.Single(r => r.Number == "RE-A");
        main.CorrectionCommand.Execute(null);
        var editor = Assert.Single(_ui.OpenedEditors);
        Assert.True(editor.IsCorrection);
        Assert.Equal("RE-A", editor.CorrectedInvoiceNumber);
        Assert.Equal(3, main.Invoices.Count);

        main.Search = "RE-B";
        Assert.Single(main.Invoices);
    }

    [Fact]
    public void Main_New_WithoutSenders_ShowsHint()
    {
        var empty = new AppServices(new AppSettings { DataDirectory = Path.Combine(_dir, "leer") });
        new MainViewModel(empty, _ui).NewCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.Contains("Absendefirmen"));
        Assert.Empty(_ui.OpenedEditors);
    }

    [Fact]
    public void Senders_Save_ValidatesIban()
    {
        var page = new SendersViewModel(_services, _ui);
        page.NewCommand.Execute(null);
        page.ShortName = "Service";
        page.Name = "Muster Service GmbH";
        page.VatId = "DE888888888";
        page.Iban = "DE00 1234";
        page.SaveCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.Contains("IBAN"));
        Assert.Single(_services.Senders.List());

        page.Iban = "DE89 3704 0044 0532 0130 00";
        page.SaveCommand.Execute(null);
        Assert.Equal(2, _services.Senders.List().Count);
    }
}

public sealed class StartupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "erechnung-start-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void SessionLock_SecondSessionIsBlocked_UntilFirstEnds()
    {
        Assert.True(SessionLock.TryAcquire(_dir, out var first, out _));
        Assert.False(SessionLock.TryAcquire(_dir, out var second, out var holder));
        Assert.Null(second);
        Assert.Equal(Environment.UserName, holder!.User);

        first!.Dispose();
        Assert.True(SessionLock.TryAcquire(_dir, out var third, out _));
        third!.Dispose();
    }

    [Fact]
    public void Settings_MachineFileWins_SaveGoesToUserFile()
    {
        var app = Path.Combine(_dir, "app");
        var user = Path.Combine(_dir, "user");
        Directory.CreateDirectory(app);
        var store = new SettingsStore(app, user);
        Assert.False(store.Load().IsConfigured);

        store.Save(new AppSettings { DataDirectory = @"\\server\user" });
        Assert.Equal(@"\\server\user", store.Load().DataDirectory);

        File.WriteAllText(Path.Combine(app, "erechnung.settings.json"), """{ "DataDirectory": "\\\\server\\zentral" }""");
        Assert.Equal(@"\\server\zentral", store.Load().DataDirectory);
        Assert.Equal(Path.Combine(@"\\server\zentral", "Ablage"), store.Load().EffectiveArchiveDirectory);
    }
}
