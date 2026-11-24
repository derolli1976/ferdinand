using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using Ferdinand.Output.Tests;
using Microsoft.Data.Sqlite;

namespace Ferdinand.App.Tests;

/// <summary>Phase 5b – Soll: Hinweise, Finalisieren, Rechnungsdatum, Stammdaten-Rückfrage, Vorschaudateien, Layout.</summary>
public sealed class SollUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-app-tests", Guid.NewGuid().ToString("N"));
    private readonly AppServices _services;
    private readonly FakeUi _ui = new();
    private readonly long _senderId;

    public SollUiTests()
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

    private static void FillValid(InvoiceEditorViewModel vm, string number = "RE-1")
    {
        vm.Number = number;
        vm.RecipientName = "Kunde AG";
        vm.RecipientStreet = "Kundenweg 5";
        vm.RecipientPostcode = "54321";
        vm.RecipientCity = "Kundenstadt";
        vm.Lines[0].Name = "Etiketten";
        vm.Lines[0].Quantity = "25";
        vm.Lines[0].UnitKey = "TSD";
        vm.Lines[0].Price = "12,50";
    }

    private static readonly ValidationIssue Warning = new("TaxRate", "Steuersatz 35 % ist ungewöhnlich hoch.", IssueSeverity.Warning);

    // ------------------------------------------------------------------ Hinweise

    [Fact]
    public void Warnings_AreListedSeparately_AndDoNotBlock()
    {
        var vm = new InvoiceEditorViewModel(_services, _ui) { ExtraChecks = _ => [Warning] };
        FillValid(vm);

        Assert.Empty(vm.Issues);
        Assert.False(vm.HasIssues);
        Assert.True(vm.HasWarnings);
        Assert.Equal(Warning.Message, Assert.Single(vm.Warnings));
        Assert.Equal("Bereit zum Finalisieren – 1 Hinweis(e) prüfen", vm.StatusText);

        bool? closed = null;
        vm.CloseRequested += (_, saved) => closed = saved;
        vm.FinalizeInvoiceCommand.Execute(null);

        // Bestätigung nennt den Hinweis, finalisiert wird trotzdem
        Assert.Contains(_ui.Messages, m => m.StartsWith("CONFIRM: Rechnung RE-1 jetzt finalisieren?") && m.Contains(Warning.Message));
        Assert.True(closed);
        Assert.Equal(InvoiceStatus.Finalized, _services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void Errors_AndWarnings_StatusCountsOnlyErrors()
    {
        var vm = new InvoiceEditorViewModel(_services, _ui)
        {
            ExtraChecks = _ => [Warning, Warning with { Message = "Zweiter Hinweis" }, new("X", "Ein Fehler")],
        };
        FillValid(vm);
        Assert.Equal("Ein Fehler", Assert.Single(vm.Issues));
        Assert.Equal(2, vm.Warnings.Count);
        Assert.Equal("1 Fehler – noch nicht finalisierbar", vm.StatusText);

        vm.FinalizeInvoiceCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Rechnung RE-1 kann noch nicht finalisiert werden") && m.Contains("Ein Fehler"));
        Assert.Equal(InvoiceStatus.Draft, _services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void WithoutWarnings_StatusIsReady()
    {
        var vm = new InvoiceEditorViewModel(_services, _ui);
        FillValid(vm);
        Assert.Empty(vm.Warnings);
        Assert.Equal("Bereit zum Finalisieren", vm.StatusText);
    }

    // ------------------------------------------------------------------ C6 Rechnungsdatum

    [Fact]
    public void EmptyInvoiceDate_IsError_AndNotSaved()
    {
        var vm = new InvoiceEditorViewModel(_services, _ui);
        FillValid(vm);
        vm.InvoiceDate = null;
        Assert.Contains(InvoiceEditorViewModel.InvoiceDateMissing, vm.Issues);
        Assert.False(vm.TrySave());
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Speichern nicht möglich") && m.Contains("Rechnungsdatum fehlt"));
        Assert.Null(vm.InvoiceId);

        vm.InvoiceDate = DateTime.Today;
        Assert.DoesNotContain(InvoiceEditorViewModel.InvoiceDateMissing, vm.Issues);
    }

    // ------------------------------------------------------------------ C8 Rechnungsnummer entprellt

    [Fact]
    public void NumberTaken_IsCheckedOnDemand_AndBeforeFinalize()
    {
        var a = _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-9" });
        Assert.True(_services.Workflow.Finalize(a).Success);

        var vm = new InvoiceEditorViewModel(_services, _ui);
        FillValid(vm, "RE-9");
        Assert.DoesNotContain(vm.Issues, i => i.Contains("bereits vergeben")); // keine Abfrage je Tastendruck
        vm.CheckNumber();
        Assert.Contains(vm.Issues, i => i.Contains("bereits vergeben"));

        // Ohne entprellte Prüfung: spätestens das Finalisieren fragt die Datenbank
        var other = new InvoiceEditorViewModel(_services, _ui);
        FillValid(other, "RE-9");
        other.FinalizeInvoiceCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR:") && m.Contains("bereits vergeben"));
    }

    [Fact]
    public void NumberWithSameArchiveFileName_IsReportedLive()
    {
        var sample = Samples.All().First().Invoice;
        var a = _services.Invoices.CreateDraft(sample with { SenderId = _senderId, Number = "A/1" });
        Assert.True(_services.Workflow.Finalize(a).Success);

        var vm = new InvoiceEditorViewModel(_services, _ui);
        FillValid(vm, "A_1");
        vm.InvoiceDate = sample.InvoiceDate.ToDateTime(TimeOnly.MinValue);
        vm.CheckNumber();
        Assert.Contains(vm.Issues, i => i.Contains("denselben Dateinamen") && i.Contains("„A/1“"));

        vm.Number = "A_2";
        vm.CheckNumber();
        Assert.DoesNotContain(vm.Issues, i => i.Contains("denselben Dateinamen"));
    }

    [Fact]
    public void ExistingDraft_WithTakenNumber_IsReportedOnOpen()
    {
        var a = _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-7" });
        Assert.True(_services.Workflow.Finalize(a).Success);
        var b = _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-7" });

        var vm = new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(b));
        Assert.Contains(vm.Issues, i => i.Contains("bereits vergeben"));
    }

    // ------------------------------------------------------------------ B10 Finalisieren

    [Fact]
    public void Finalize_OpenFileFails_ShowsError_AndStillCloses()
    {
        var vm = new InvoiceEditorViewModel(_services, _ui);
        FillValid(vm);
        _ui.FailOpenFile = true;
        bool? closed = null;
        vm.CloseRequested += (_, saved) => closed = saved;

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.True(closed);
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Die PDF-Datei konnte nicht geöffnet werden"));
        Assert.Equal(InvoiceStatus.Finalized, _services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void Finalize_UnexpectedException_IsReportedWithNumber()
    {
        // Ablage zeigt auf eine Datei → Ordner kann nicht angelegt werden (IOException aus dem Workflow)
        Directory.CreateDirectory(_dir);
        var blocker = Path.Combine(_dir, "ablage-datei");
        File.WriteAllText(blocker, "x");
        var services = new AppServices(new AppSettings { DataDirectory = _dir, ArchiveDirectory = blocker });
        var vm = new InvoiceEditorViewModel(services, _ui);
        FillValid(vm, "RE-55");
        bool? closed = null;
        vm.CloseRequested += (_, saved) => closed = saved;

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Null(closed);
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Rechnung RE-55 konnte nicht finalisiert werden: "));
        Assert.Equal(InvoiceStatus.Draft, services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    // ------------------------------------------------------------------ C7 Stammdaten: Rückfrage

    private (long A, long B) TwoRecipients()
    {
        var a = _services.Recipients.Insert(new Recipient { Address = new Address { Name = "Kunde A", Street = "Weg 1", Postcode = "11111", City = "Ort" } });
        var b = _services.Recipients.Insert(new Recipient { Address = new Address { Name = "Kunde B", Street = "Weg 2", Postcode = "22222", City = "Ort" } });
        return (a, b);
    }

    [Fact]
    public void Recipients_DirtySwitch_Cancel_StaysOnRecord()
    {
        var (a, b) = TwoRecipients();
        var vm = new RecipientsViewModel(_services, _ui);
        vm.Selected = vm.Items.Single(r => r.Id == a);
        Assert.False(vm.IsDirty); // Füllen zählt nicht als Änderung

        vm.Street = "Neue Straße 5";
        Assert.True(vm.IsDirty);
        _ui.AskAnswer = null; // Abbrechen
        vm.Selected = vm.Items.Single(r => r.Id == b);

        Assert.Equal(a, vm.Selected!.Id);
        Assert.Equal("Neue Straße 5", vm.Street);
        Assert.Contains(_ui.Messages, m => m.StartsWith("ASK: Die Änderungen an „Kunde A“ sind noch nicht gespeichert"));
        Assert.Equal("Weg 1", _services.Recipients.Get(a)!.Address.Street);
    }

    [Fact]
    public void Recipients_DirtySwitch_No_Discards_Yes_Saves()
    {
        var (a, b) = TwoRecipients();
        var vm = new RecipientsViewModel(_services, _ui);
        vm.Selected = vm.Items.Single(r => r.Id == a);
        vm.Street = "Verworfen 1";
        _ui.AskAnswer = false; // Nein = verwerfen
        vm.Selected = vm.Items.Single(r => r.Id == b);
        Assert.Equal(b, vm.Selected!.Id);
        Assert.Equal("Weg 2", vm.Street);
        Assert.False(vm.IsDirty);
        Assert.Equal("Weg 1", _services.Recipients.Get(a)!.Address.Street);

        vm.Street = "Gespeichert 2";
        _ui.AskAnswer = true; // Ja = speichern
        vm.Selected = vm.Items.Single(r => r.Id == a);
        Assert.Equal(a, vm.Selected!.Id);
        Assert.Equal("Weg 1", vm.Street);
        Assert.Equal("Gespeichert 2", _services.Recipients.Get(b)!.Address.Street);
    }

    [Fact]
    public void Recipients_DirtySearch_Cancel_KeepsSearchAndRecord()
    {
        var (a, _) = TwoRecipients();
        var vm = new RecipientsViewModel(_services, _ui);
        vm.Selected = vm.Items.Single(r => r.Id == a);
        vm.Street = "Neu 1";
        _ui.AskAnswer = null;
        vm.Search = "Kunde B";
        Assert.Equal("", vm.Search);
        Assert.Equal(a, vm.Selected!.Id);
        Assert.Equal("Neu 1", vm.Street);
        Assert.Equal(2, vm.Items.Count);
    }

    [Fact]
    public void Recipients_DirtySave_Fails_StaysOnRecord()
    {
        var (a, b) = TwoRecipients();
        var vm = new RecipientsViewModel(_services, _ui);
        vm.Selected = vm.Items.Single(r => r.Id == a);
        vm.Name = ""; // ungültig
        _ui.AskAnswer = true;
        vm.Selected = vm.Items.Single(r => r.Id == b);
        Assert.Equal(a, vm.Selected!.Id);
        Assert.Contains(_ui.Messages, m => m == "ERROR: Name fehlt.");
    }

    [Fact]
    public void Senders_DirtySwitch_Yes_Saves_AndSwitches()
    {
        var second = _services.Senders.Insert(Samples.ServiceSender() with { Id = 0 });
        var vm = new SendersViewModel(_services, _ui);
        Assert.False(vm.IsDirty);
        vm.Selected = vm.Items.Single(s => s.Id == _senderId);
        vm.ContactPhone = "0123 456";
        Assert.True(vm.IsDirty);

        _ui.AskAnswer = true;
        vm.Selected = vm.Items.Single(s => s.Id == second);
        Assert.Equal(second, vm.Selected!.Id);
        Assert.False(vm.IsDirty);
        Assert.Equal("0123 456", _services.Senders.Get(_senderId)!.ContactPhone);

        // Neu: ebenfalls Rückfrage
        vm.ContactPhone = "999";
        _ui.AskAnswer = null;
        vm.NewCommand.Execute(null);
        Assert.Equal(second, vm.Selected!.Id);
        Assert.Equal("999", vm.ContactPhone);
    }

    [Fact]
    public void Senders_TemplateTooLarge_IsRejectedBeforeReading()
    {
        var vm = new SendersViewModel(_services, _ui);
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "riesig.pdf");
        using (var fs = File.Create(file)) fs.SetLength(SendersViewModel.MaxTemplateBytes + 1);
        _ui.PickFile = file;

        vm.UploadTemplateCommand.Execute(null);

        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Der Briefbogen „riesig.pdf“ ist zu groß") && m.Contains("5 MB"));
        Assert.Null(_services.Senders.GetTemplate(_senderId));
    }

    // ------------------------------------------------------------------ B8 Vorschaudateien

    [Fact]
    public void PreviewFiles_DeleteOld_RemovesOnlyOldPreviews()
    {
        var folder = Path.Combine(_dir, "temp");
        Directory.CreateDirectory(folder);
        var now = new DateTime(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);
        string Make(string name, TimeSpan age)
        {
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, "x");
            File.SetLastWriteTimeUtc(path, now - age);
            return path;
        }
        var old = Make("vorschau-alt.pdf", TimeSpan.FromHours(13));
        var fresh = Make("vorschau-neu.pdf", TimeSpan.FromHours(1));
        var foreign = Make("andere.pdf", TimeSpan.FromDays(3));

        Assert.Equal(1, PreviewFiles.DeleteOld(PreviewFiles.MaxAge, now, folder));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(foreign));
        Assert.Equal(0, PreviewFiles.DeleteOld(PreviewFiles.MaxAge, now, Path.Combine(_dir, "fehlt")));
    }

    [Fact]
    public void PreviewFiles_IsPreviewUri_AllowsOnlyOwnPreviewFiles()
    {
        var path = PreviewFiles.NewPath();
        Assert.StartsWith(PreviewFiles.Folder, path);
        Assert.True(PreviewFiles.IsPreviewUri(new Uri(new Uri(path).AbsoluteUri + "#toolbar=0&view=FitH")));
        Assert.False(PreviewFiles.IsPreviewUri(new Uri("https://example.com/vorschau-1.pdf")));
        Assert.False(PreviewFiles.IsPreviewUri(new Uri(Path.Combine(PreviewFiles.Folder, "andere.pdf"))));
        Assert.False(PreviewFiles.IsPreviewUri(new Uri(Path.Combine(Path.GetTempPath(), "vorschau-1.pdf"))));
        Assert.False(PreviewFiles.IsPreviewUri(new Uri(Path.Combine(PreviewFiles.Folder, "vorschau-1.exe"))));
    }

    [Fact]
    public void Editor_PreviewFile_IsInPreviewFolder()
    {
        var vm = new InvoiceEditorViewModel(_services, _ui);
        FillValid(vm);
        var path = vm.WritePreviewFile()!;
        try
        {
            Assert.True(PreviewFiles.IsPreviewUri(new Uri(path)));
        }
        finally { File.Delete(path); }
    }

    // ------------------------------------------------------------------ Layout-Editor: Überlappung ist ein Fehler

    [Fact]
    public void LayoutEditor_Overlap_IsError_AndBlocksSave()
    {
        var vm = new LayoutEditorViewModel(_services, _ui, _services.Senders.Get(_senderId)!);
        vm.BodyY = 70; // Rechnungsinhalt beginnt im Anschriftfeld
        vm.ApplyPreview(vm.RenderPreview(vm.ToLayout(), LayoutPreviewData.WorstCase));
        var overlap = Assert.Single(vm.Problems, p => p.Contains("Anschriftfeld reicht bis"));
        Assert.False(overlap.StartsWith("Hinweis"));

        Assert.False(vm.TrySave());
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Layout nicht gespeichert") && m.Contains("Anschriftfeld reicht bis"));
        Assert.Equal(Ferdinand.Output.Layout.LayoutConfig.Default.Body.Y, _services.Workflow.LoadTemplate(_senderId).Layout.Body.Y);
    }

    [Fact]
    public void LayoutEditor_Overflow_RemainsHint_SaveAllowed()
    {
        var vm = new LayoutEditorViewModel(_services, _ui, _services.Senders.Get(_senderId)!);
        vm.SetBodyBottom(0); // kleinste zulässige Höhe: Beispielrechnung läuft über, überlappt aber nicht
        var preview = vm.RenderPreview(vm.ToLayout(), LayoutPreviewData.WorstCase);
        vm.ApplyPreview(preview);
        Assert.Empty(preview.Overlaps);
        Assert.Contains(vm.Problems, p => p.StartsWith("Hinweis:") && p.Contains("unteren Rand"));
        Assert.True(vm.TrySave());
    }
}

public class AppInfoTests
{
    [Theory]
    [InlineData("0.1.0+017231d3e22229e1e5135b208b4ce6a0453713c7", "0.1.0")]
    [InlineData("0.2.0-rc1+abc", "0.2.0-rc1")]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData(null, "0.0.0")]
    public void Clean_RemovesBuildMetadata(string? informational, string expected) =>
        Assert.Equal(expected, Ferdinand.App.Services.AppInfo.Clean(informational));

    [Fact]
    public void Version_ComesFromAssembly() => Assert.Matches(@"^\d+\.\d+\.\d+", Ferdinand.App.Services.AppInfo.Version);
}
