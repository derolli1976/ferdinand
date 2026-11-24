using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Tests;
using Microsoft.Data.Sqlite;

namespace Ferdinand.App.Tests;

public sealed class LayoutEditorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-app-tests", Guid.NewGuid().ToString("N"));
    private readonly AppServices _services;
    private readonly FakeUi _ui = new();
    private readonly long _senderId;

    public LayoutEditorTests()
    {
        _services = new AppServices(new AppSettings { DataDirectory = _dir });
        _senderId = _services.Senders.Insert(Samples.Sender() with { Id = 0 });
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private LayoutEditorViewModel Editor() => new(_services, _ui, _services.Senders.Get(_senderId)!);

    private string WriteTemp(string name, byte[] pdf)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, pdf);
        return path;
    }

    [Fact]
    public void Opens_WithStoredLayout_NotDirty()
    {
        _services.Workflow.SaveLayout(_senderId, LayoutConfig.Default with { Info = new Block(120, 45, 70) });
        var vm = Editor();
        Assert.Equal(120, vm.InfoX);
        Assert.Equal(45, vm.InfoY);
        Assert.False(vm.IsDirty);
        Assert.False(vm.HasTemplate);
        Assert.Single(vm.PreviewDataOptions); // keine Rechnung vorhanden → nur Beispiel
    }

    [Fact]
    public void Save_PersistsLayout()
    {
        var vm = Editor();
        vm.AddressY = 60;
        vm.FontFamily = "Calibri";
        Assert.True(vm.IsDirty);
        vm.SaveCommand.Execute(null);

        var stored = _services.Workflow.LoadTemplate(_senderId).Layout;
        Assert.Equal(60, stored.Address.Y);
        Assert.Equal("Calibri", stored.FontFamily);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void Save_BrokenTemplate_SavesLayout_ButReportsFailedCheck()
    {
        _services.Senders.SetTemplate(_senderId, "kaputt.pdf", "kein PDF"u8.ToArray());
        var vm = Editor();
        vm.AddressY = 60;

        Assert.True(vm.TrySave());

        Assert.Equal(60, _services.Workflow.LoadTemplate(_senderId).Layout.Address.Y);
        Assert.Contains(_ui.Messages, m => m.StartsWith("INFO: Das Layout wurde gespeichert, konnte aber nicht mit der Beispielrechnung geprüft werden"));
    }

    [Fact]
    public void InvalidInput_IsShown_AndNotSaved()
    {
        var vm = Editor();
        vm.BodyWidth = 300;
        Assert.True(vm.HasProblems);
        Assert.False(vm.TrySave());
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Layout nicht gespeichert"));
        Assert.Equal(LayoutConfig.Default, _services.Workflow.LoadTemplate(_senderId).Layout);
    }

    [Fact]
    public void Dragging_SnapsAndClamps()
    {
        var vm = Editor();
        vm.PlaceBlock(LayoutBlock.Address, 30.3, 61.8);
        Assert.Equal((30.5, 62.0), (vm.AddressX, vm.AddressY));

        vm.MoveBlock(LayoutBlock.Info, 500, -500);                  // außerhalb der Seite
        Assert.Equal(LayoutConfig.PageWidth - vm.InfoWidth, vm.InfoX);
        Assert.Equal(0, vm.InfoY);

        vm.ResizeBlock(LayoutBlock.Body, 999);
        Assert.Equal(LayoutConfig.PageWidth - vm.BodyX, vm.BodyWidth);

        vm.ResizeBlock(LayoutBlock.Address, 5);                     // Mindestbreite wie in Validate
        Assert.Equal(LayoutConfig.MinAddressWidth, vm.AddressWidth);
        vm.ResizeBlock(LayoutBlock.Body, 5);
        Assert.Equal(LayoutConfig.MinBodyWidth, vm.BodyWidth);

        vm.SetBodyBottom(vm.BodyY + 10);                             // mind. 60 mm Inhalt
        Assert.Equal(vm.BodyY + 60, vm.BodyBottom);
        Assert.Empty(vm.ToLayout().Validate());
    }

    [Fact]
    public void Reset_RestoresDefault()
    {
        _services.Workflow.SaveLayout(_senderId, LayoutConfig.Default with { FontSize = 11 });
        var vm = Editor();
        vm["AddressX"] = "2.5"; // Fehleingabe in einem Feld, dessen Wert sich beim Zurücksetzen nicht ändert
        vm.ResetToDefaultCommand.Execute(null);
        Assert.Equal(LayoutConfig.Default, vm.ToLayout());
        Assert.True(vm.IsDirty);
        Assert.Equal(LayoutConfig.Default.Address.X.ToString("0.##", De.Culture), vm["AddressX"]);
        Assert.False(vm.HasProblems, string.Join("; ", vm.Problems));
        Assert.True(vm.TrySave());
    }

    [Fact]
    public void Preview_WorstCaseAndLatestInvoice_ReportExtents()
    {
        _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId });
        var vm = Editor();
        Assert.Equal(2, vm.PreviewDataOptions.Count);

        var worst = vm.RenderPreview(vm.ToLayout(), LayoutPreviewData.WorstCase);
        var latest = vm.RenderPreview(vm.ToLayout(), LayoutPreviewData.LatestInvoice);
        Assert.True(worst.Extents.ContentBottom > latest.Extents.ContentBottom); // Beispiel ist der ungünstigere Fall

        vm.ApplyPreview(worst);
        Assert.Equal(worst.Extents, vm.Extents);
        Assert.True(vm.FrameHeight(LayoutBlock.Address) > 20);
    }

    [Fact]
    public void Preview_OverlapWarning_IsListed()
    {
        var vm = Editor();
        vm.BodyY = 70; // Rechnungsinhalt beginnt im Anschriftfeld
        vm.ApplyPreview(vm.RenderPreview(vm.ToLayout(), LayoutPreviewData.WorstCase));
        Assert.Contains(vm.Problems, p => p.Contains("Anschriftfeld reicht bis"));
    }

    [Fact]
    public void NumberText_DotAsDecimal_IsRejected_AndBlocksSave()
    {
        var vm = Editor();
        var before = vm.AddressX;
        Assert.Equal(before.ToString("0.##", De.Culture), vm["AddressX"]);

        vm["AddressX"] = "2.5"; // früher als 25 gelesen
        Assert.Equal(before, vm.AddressX);
        Assert.Equal("2.5", vm["AddressX"]);
        Assert.Contains(vm.Problems, p => p.StartsWith("Anschriftfeld X") && p.Contains(De.CommaHint));
        Assert.True(vm.IsDirty);
        Assert.False(vm.TrySave());
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Layout nicht gespeichert") && m.Contains("Anschriftfeld X"));

        vm["AddressX"] = "22,5";
        Assert.Equal(22.5, vm.AddressX);
        Assert.Equal("22,5", vm["AddressX"]);
        Assert.DoesNotContain(vm.Problems, p => p.StartsWith("Anschriftfeld X"));
        Assert.True(vm.TrySave());
        Assert.Equal(22.5, _services.Workflow.LoadTemplate(_senderId).Layout.Address.X);
    }

    [Fact]
    public void NumberText_FontSize_AndGarbage_AreRejected()
    {
        var vm = Editor();
        vm["FontSize"] = "9.5";
        vm["BodyBottom"] = "abc";
        Assert.Contains(vm.Problems, p => p.StartsWith("Schriftgröße") && p.Contains(De.CommaHint));
        Assert.Contains(vm.Problems, p => p == "Untere Grenze des Inhalts ist keine gültige Zahl.");
        Assert.Equal(LayoutConfig.Default.FontSize, vm.FontSize);
    }

    [Fact]
    public void NumberText_FollowsDragging_AndDropsStaleInput()
    {
        var vm = Editor();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm["AddressX"] = "2.5";

        vm.PlaceBlock(LayoutBlock.Address, 30.3, 61.8);
        Assert.Equal("30,5", vm["AddressX"]);
        Assert.Equal("62", vm["AddressY"]);
        Assert.Contains("Item[]", changed);
        Assert.DoesNotContain(vm.Problems, p => p.StartsWith("Anschriftfeld X"));
    }

    [Fact]
    public void NumberText_PartialInput_IsNotReformatted()
    {
        var vm = Editor();
        vm["InfoY"] = "50,";
        Assert.Equal(50, vm.InfoY);
        Assert.Equal("50,", vm["InfoY"]);
    }

    [Fact]
    public void ExistingTemplate_IsInspectedOnOpen()
    {
        // Briefbogen aus einer älteren Version (ohne Prüfung gespeichert)
        _services.Senders.SetTemplate(_senderId, "alt.pdf", TestTemplates.Create("cmyk_fuellung"));
        var vm = Editor();
        Assert.Contains(vm.TemplateNotes, n => n.StartsWith("Fehler:") && n.Contains("CMYK"));
    }

    [Fact]
    public void Upload_RejectedTemplate_ShowsReasons_NotStored()
    {
        var page = new SendersViewModel(_services, _ui);
        _ui.PickFile = WriteTemp("schrift.pdf", TestTemplates.Create("schrift_nicht_eingebettet"));
        page.UploadTemplateCommand.Execute(null);

        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR:") && m.Contains("nicht eingebettet"));
        Assert.Null(_services.Senders.GetTemplate(_senderId));
    }

    [Fact]
    public void Upload_GoodTemplate_IsStored_WithNotes()
    {
        var page = new SendersViewModel(_services, _ui);
        _ui.PickFile = Path.Combine(TestPaths.RepoRoot, "assets", "vorlagen", "briefbogen-muster-service.pdf");
        page.UploadTemplateCommand.Execute(null);

        Assert.Contains(_ui.Messages, m => m.StartsWith("INFO: Briefbogen gespeichert") && m.Contains("Interpolate"));
        Assert.Equal("briefbogen-muster-service.pdf", _services.Senders.GetTemplate(_senderId)!.Value.FileName);
        Assert.Contains("briefbogen-muster-service.pdf", page.TemplateInfo);
    }

    [Fact]
    public void RemoveTemplate_And_EditLayout()
    {
        _services.Senders.SetTemplate(_senderId, "x.pdf", TestTemplates.Create("rgb_sauber"));
        var page = new SendersViewModel(_services, _ui);
        page.RemoveTemplateCommand.Execute(null);
        Assert.Null(_services.Senders.GetTemplate(_senderId));
        Assert.StartsWith("Kein Briefbogen", page.TemplateInfo);

        page.EditLayoutCommand.Execute(null);
        Assert.Single(_ui.OpenedLayoutEditors);
    }
}
