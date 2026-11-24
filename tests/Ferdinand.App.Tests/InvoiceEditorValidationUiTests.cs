using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Prüfung in der Rechnungsmaske: Fehler und Hinweise, Rechnungsdatum, Rechnungsnummer, Finalisieren.</summary>
public sealed class InvoiceEditorValidationUiTests : AppTestContext
{
    private static readonly ValidationIssue Warning = new("TaxRate", "Steuersatz 35 % ist ungewöhnlich hoch.", IssueSeverity.Warning);

    // ------------------------------------------------------------------ Fehler und Hinweise

    [Fact]
    public void Warnings_AreListedSeparately_AndDoNotBlock()
    {
        var vm = new InvoiceEditorViewModel(Services, Ui) { ExtraChecks = _ => [Warning] };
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
        Assert.Contains(Ui.Messages, m => m.StartsWith("CONFIRM: Rechnung RE-1 jetzt finalisieren?") && m.Contains(Warning.Message));
        Assert.True(closed);
        Assert.Equal(InvoiceStatus.Finalized, Services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void Errors_AndWarnings_StatusCountsOnlyErrors()
    {
        var vm = new InvoiceEditorViewModel(Services, Ui)
        {
            ExtraChecks = _ => [Warning, Warning with { Message = "Zweiter Hinweis" }, new("X", "Ein Fehler")],
        };
        FillValid(vm);
        Assert.Equal("Ein Fehler", Assert.Single(vm.Issues));
        Assert.Equal(2, vm.Warnings.Count);
        Assert.Equal("1 Fehler – noch nicht finalisierbar", vm.StatusText);

        vm.FinalizeInvoiceCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Rechnung RE-1 kann noch nicht finalisiert werden") && m.Contains("Ein Fehler"));
        Assert.Equal(InvoiceStatus.Draft, Services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void WithoutWarnings_StatusIsReady()
    {
        var vm = new InvoiceEditorViewModel(Services, Ui);
        FillValid(vm);
        Assert.Empty(vm.Warnings);
        Assert.Equal("Bereit zum Finalisieren", vm.StatusText);
    }

    // ------------------------------------------------------------------ Rechnungsdatum

    [Fact]
    public void EmptyInvoiceDate_IsError_AndNotSaved()
    {
        var vm = new InvoiceEditorViewModel(Services, Ui);
        FillValid(vm);
        vm.InvoiceDate = null;
        Assert.Contains(InvoiceEditorViewModel.InvoiceDateMissing, vm.Issues);
        Assert.False(vm.TrySave());
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Speichern nicht möglich") && m.Contains("Rechnungsdatum fehlt"));
        Assert.Null(vm.InvoiceId);

        vm.InvoiceDate = DateTime.Today;
        Assert.DoesNotContain(InvoiceEditorViewModel.InvoiceDateMissing, vm.Issues);
    }

    // ------------------------------------------------------------------ Rechnungsnummer (Prüfung entprellt)

    [Fact]
    public void NumberTaken_IsCheckedOnDemand_AndBeforeFinalize()
    {
        var a = Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = SenderId, Number = "RE-9" });
        Assert.True(Services.Workflow.Finalize(a).Success);

        var vm = new InvoiceEditorViewModel(Services, Ui);
        FillValid(vm, "RE-9");
        Assert.DoesNotContain(vm.Issues, i => i.Contains("bereits vergeben")); // keine Abfrage je Tastendruck
        vm.CheckNumber();
        Assert.Contains(vm.Issues, i => i.Contains("bereits vergeben"));
        vm.Number = "RE-10";
        vm.CheckNumber();
        Assert.DoesNotContain(vm.Issues, i => i.Contains("bereits vergeben"));

        // Ohne entprellte Prüfung: spätestens das Finalisieren fragt die Datenbank – und bietet eine neue Nummer an
        var other = new InvoiceEditorViewModel(Services, Ui);
        FillValid(other, "RE-9");
        Ui.TextAnswers.Enqueue(null);
        other.FinalizeInvoiceCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.StartsWith("TEXT:") && m.Contains("„RE-9“") && m.Contains("bereits vergeben"));
        Assert.Equal("RE-10", Ui.LastTextInitial);
    }

    [Fact]
    public void NumberWithSameArchiveFileName_IsReportedLive()
    {
        var sample = Samples.All().First().Invoice;
        var a = Services.Invoices.CreateDraft(sample with { SenderId = SenderId, Number = "A/1" });
        Assert.True(Services.Workflow.Finalize(a).Success);

        var vm = new InvoiceEditorViewModel(Services, Ui);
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
        var a = Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = SenderId, Number = "RE-7" });
        Assert.True(Services.Workflow.Finalize(a).Success);
        var b = Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = SenderId, Number = "RE-7" });

        var vm = new InvoiceEditorViewModel(Services, Ui, Services.Invoices.Get(b));
        Assert.Contains(vm.Issues, i => i.Contains("bereits vergeben"));
    }

    // ------------------------------------------------------------------ Finalisieren

    [Fact]
    public void Finalize_OpenFileFails_ShowsError_AndStillCloses()
    {
        var vm = new InvoiceEditorViewModel(Services, Ui);
        FillValid(vm);
        Ui.FailOpenFile = true;
        bool? closed = null;
        vm.CloseRequested += (_, saved) => closed = saved;

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.True(closed);
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Die PDF-Datei konnte nicht geöffnet werden"));
        Assert.Equal(InvoiceStatus.Finalized, Services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void Finalize_UnexpectedException_IsReportedWithNumber()
    {
        // Ablage zeigt auf eine Datei → Ordner kann nicht angelegt werden (IOException aus dem Workflow)
        Directory.CreateDirectory(Dir);
        var blocker = Path.Combine(Dir, "ablage-datei");
        File.WriteAllText(blocker, "x");
        var services = new AppServices(new AppSettings { DataDirectory = Dir, ArchiveDirectory = blocker });
        var vm = new InvoiceEditorViewModel(services, Ui);
        FillValid(vm, "RE-55");
        bool? closed = null;
        vm.CloseRequested += (_, saved) => closed = saved;

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Null(closed);
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Rechnung RE-55 konnte nicht finalisiert werden: "));
        Assert.Equal(InvoiceStatus.Draft, services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }
}
