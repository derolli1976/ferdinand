using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.Output.Layout;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Vorschau in der Rechnungsmaske: Layoutprobleme (Überlappung, Überlauf), defekter Briefbogen, externes Öffnen.</summary>
public sealed class InvoiceEditorPreviewTests : AppTestContext
{
    // ------------------------------------------------------------------ Layoutprobleme aus der Vorschau

    [Fact]
    public void Editor_LayoutOverlap_IsShown_AndBlocksFinalize()
    {
        // Rechnungsinhalt beginnt im Informationsblock
        Services.Workflow.SaveLayout(SenderId, LayoutConfig.Default with { Body = LayoutConfig.Default.Body with { Y = 55 } });
        var vm = NewEditor();
        FillValid(vm);
        Assert.Equal("Bereit zum Finalisieren", vm.StatusText); // Vorschau noch nicht gerendert

        var preview = vm.RenderPreview(writeFile: false)!;
        Assert.Null(preview.Path);
        vm.ApplyLayoutProblems(preview.LayoutProblems);
        Assert.Contains(vm.Issues, i => i.Contains("Informationsblock"));
        Assert.NotEqual("Bereit zum Finalisieren", vm.StatusText);

        // Prüfung bleibt beim Tippen erhalten (Issues werden bei jeder Änderung neu aufgebaut)
        vm.OrderNumber = "B-1";
        Assert.Contains(vm.Issues, i => i.Contains("Informationsblock"));
    }

    [Fact]
    public void Editor_Finalize_ChecksLayout_EvenWithoutPreview()
    {
        Services.Workflow.SaveLayout(SenderId, LayoutConfig.Default with { Body = LayoutConfig.Default.Body with { Y = 55 } });
        var vm = NewEditor();
        FillValid(vm);

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Rechnung RE-1 kann noch nicht finalisiert werden") && m.Contains("Informationsblock"));
        Assert.Equal(InvoiceStatus.Draft, Services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void Editor_Overflow_IsShownFromPreview()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.FreeText = string.Join("\n", Enumerable.Repeat("Langer Freitext, der die Seite sprengt.", 80));
        vm.ApplyLayoutProblems(vm.RenderPreview(writeFile: false)!.LayoutProblems);
        Assert.Contains(vm.Issues, i => i.Contains("unteren Rand"));

        vm.FreeText = "";
        vm.ApplyLayoutProblems(vm.RenderPreview(writeFile: false)!.LayoutProblems);
        Assert.False(vm.HasIssues, string.Join("; ", vm.Issues));
    }

    [Fact]
    public void Editor_UnusableStoredLayout_IsShown_AndBlocksFinalize()
    {
        // z. B. von einer neueren Programmversion gespeichert: Mit dem Standardlayout darf keine Rechnung entstehen
        Services.Senders.SetLayout(SenderId, """{ "Kind": "NeuerAufbau" }""");
        var vm = NewEditor();
        FillValid(vm);
        Assert.Contains(vm.Issues, i => i.StartsWith("Das gespeicherte Layout der Absendefirma kann nicht verwendet werden"));
        Assert.NotNull(vm.RenderPreview(writeFile: false)); // Vorschau mit dem Standardlayout

        var result = Services.Workflow.Finalize(CreateDraft(SenderId, "RE-2"));
        Assert.False(result.Success);
        Assert.Equal("Layout", Assert.Single(result.Issues).Field);
    }

    // ------------------------------------------------------------------ Fehler der Vorschau sichtbar machen

    /// <summary>Editor mit defektem Briefbogen (an der Prüfung beim Hochladen vorbei gespeichert).</summary>
    private InvoiceEditorViewModel EditorWithBrokenTemplate()
    {
        Services.Senders.SetTemplate(SenderId, "kaputt.pdf", "kein PDF"u8.ToArray());
        var vm = NewEditor();
        FillValid(vm);
        return vm;
    }

    [Fact]
    public void Editor_Finalize_BrokenTemplate_ShowsPreviewIssue_SaveStillWorks()
    {
        var vm = EditorWithBrokenTemplate();

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Contains(vm.Issues, i => i.StartsWith(InvoiceEditorViewModel.PreviewFailedPrefix));
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Rechnung RE-1 kann noch nicht finalisiert werden")
                                           && m.Contains(InvoiceEditorViewModel.PreviewFailedPrefix));
        Assert.Equal(InvoiceStatus.Draft, Services.Invoices.Get(vm.InvoiceId!.Value)!.Status); // gespeichert, nicht finalisiert
        Assert.True(vm.TrySave());

        // Briefbogen entfernt → nächste Vorschau gelingt, die Meldung verschwindet
        Services.Senders.RemoveTemplate(SenderId);
        vm.SelectedSender = null;
        vm.SelectedSender = vm.Senders.Single(s => s.Id == SenderId);
        vm.ApplyLayoutProblems(vm.RenderPreview(writeFile: false)!.LayoutProblems);
        Assert.DoesNotContain(vm.Issues, i => i.StartsWith(InvoiceEditorViewModel.PreviewFailedPrefix));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Editor_Finalize_TruncatedTemplate_ShowsPreviewIssue(int fraction)
    {
        // abgeschnittene, echte PDF: Lesefehler (ggf. IOException) dürfen nicht als Temp-Datei-Problem verschluckt werden
        var pdf = TestTemplates.Create("rgb_sauber");
        Services.Senders.SetTemplate(SenderId, "halb.pdf", pdf[..(pdf.Length / fraction)]);
        var vm = NewEditor();
        FillValid(vm);

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Contains(vm.Issues, i => i.StartsWith(InvoiceEditorViewModel.PreviewFailedPrefix));
        Assert.Equal(InvoiceStatus.Draft, Services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void Editor_OpenPreviewExternal_BrokenTemplate_ShowsMessage()
    {
        var vm = EditorWithBrokenTemplate();

        vm.OpenPreviewExternalCommand.Execute(null);

        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: " + InvoiceEditorViewModel.PreviewFailedPrefix));
        Assert.Contains(vm.Issues, i => i.StartsWith(InvoiceEditorViewModel.PreviewFailedPrefix));
        Assert.Empty(Ui.OpenedFiles);
    }

    [Fact]
    public void Editor_OpenPreviewExternal_HugeAmount_ShowsAmountMessage()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].Quantity = "99999999999999999999";
        vm.Lines[0].Price = "99999999999999999999";

        vm.OpenPreviewExternalCommand.Execute(null);

        Assert.Contains(Ui.Messages, m => m == "ERROR: " + InvoiceEditorViewModel.PreviewFailedPrefix + InvoiceEditorViewModel.AmountTooLarge);
        Assert.Single(vm.Issues, InvoiceEditorViewModel.AmountTooLarge); // keine zweite Meldung über die Vorschau
    }

    [Fact]
    public void Editor_OpenPreviewExternal_OpenFails_ShowsMessage()
    {
        var vm = NewEditor();
        FillValid(vm);
        Ui.FailOpenFile = true;

        vm.OpenPreviewExternalCommand.Execute(null);

        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Die Vorschau konnte nicht geöffnet werden"));
    }
}
