using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Output.Layout;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Layout-Editor und Briefbogen je Absendefirma: Speichern, Ziehen, Zahleneingabe, Vorschau, Überlappung, Hochladen.</summary>
public sealed class LayoutEditorTests : AppTestContext
{
    private LayoutEditorViewModel Editor() => new(Services, Ui, Services.Senders.Get(SenderId)!);

    private string WriteTemp(string name, byte[] pdf)
    {
        Directory.CreateDirectory(Dir);
        var path = Path.Combine(Dir, name);
        File.WriteAllBytes(path, pdf);
        return path;
    }

    // ------------------------------------------------------------------ Layout bearbeiten und speichern

    [Fact]
    public void Opens_WithStoredLayout_NotDirty()
    {
        Services.Workflow.SaveLayout(SenderId, LayoutConfig.Default with { Info = new Block(120, 45, 70) });
        var vm = Editor();
        Assert.Equal(120, vm.InfoX);
        Assert.Equal(45, vm.InfoY);
        Assert.False(vm.IsDirty);
        Assert.False(vm.HasTemplate);
        Assert.Single(vm.PreviewDataOptions); // keine Rechnung vorhanden → nur Beispiel
    }

    [Fact]
    public void Opens_WithUnusableStoredLayout_ShowsDefaultAndHint_UntilSaved()
    {
        // z. B. von einer neueren Programmversion gespeichert; früher scheiterte schon das Öffnen – „Standard
        // wiederherstellen“ war nicht erreichbar
        Services.Senders.SetLayout(SenderId, """{ "Kind": "NeuerAufbau" }""");
        var vm = Editor();
        Assert.Equal(LayoutConfig.Default.Info.X, vm.InfoX);
        Assert.Contains(vm.Problems, p => p.StartsWith("Hinweis: Das gespeicherte Layout konnte nicht verwendet werden"));

        Assert.True(vm.TrySave());
        Assert.DoesNotContain(vm.Problems, p => p.Contains("gespeicherte Layout"));
        Services.Workflow.LoadTemplate(SenderId, out var problem);
        Assert.Null(problem);
    }

    [Fact]
    public void Save_PersistsLayout()
    {
        var vm = Editor();
        vm.AddressY = 60;
        vm.FontFamily = "Calibri";
        Assert.True(vm.IsDirty);
        vm.SaveCommand.Execute(null);

        var stored = Services.Workflow.LoadTemplate(SenderId).Layout;
        Assert.Equal(60, stored.Address.Y);
        Assert.Equal("Calibri", stored.FontFamily);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void Save_BrokenTemplate_SavesLayout_ButReportsFailedCheck()
    {
        Services.Senders.SetTemplate(SenderId, "kaputt.pdf", "kein PDF"u8.ToArray());
        var vm = Editor();
        vm.AddressY = 60;

        Assert.True(vm.TrySave());

        Assert.Equal(60, Services.Workflow.LoadTemplate(SenderId).Layout.Address.Y);
        Assert.Contains(Ui.Messages, m => m.StartsWith("INFO: Das Layout wurde gespeichert, konnte aber nicht mit der Beispielrechnung geprüft werden"));
    }

    [Fact]
    public void InvalidInput_IsShown_AndNotSaved()
    {
        var vm = Editor();
        vm.BodyWidth = 300;
        Assert.True(vm.HasProblems);
        Assert.False(vm.TrySave());
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Layout nicht gespeichert"));
        Assert.Equal(LayoutConfig.Default, Services.Workflow.LoadTemplate(SenderId).Layout);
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
        Services.Workflow.SaveLayout(SenderId, LayoutConfig.Default with { FontSize = 11 });
        var vm = Editor();
        vm["AddressX"] = "2.5"; // Fehleingabe in einem Feld, dessen Wert sich beim Zurücksetzen nicht ändert
        vm.ResetToDefaultCommand.Execute(null);
        Assert.Equal(LayoutConfig.Default, vm.ToLayout());
        Assert.True(vm.IsDirty);
        Assert.Equal(LayoutConfig.Default.Address.X.ToString("0.##", De.Culture), vm["AddressX"]);
        Assert.False(vm.HasProblems, string.Join("; ", vm.Problems));
        Assert.True(vm.TrySave());
    }

    // ------------------------------------------------------------------ Zahleneingabe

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
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Layout nicht gespeichert") && m.Contains("Anschriftfeld X"));

        vm["AddressX"] = "22,5";
        Assert.Equal(22.5, vm.AddressX);
        Assert.Equal("22,5", vm["AddressX"]);
        Assert.DoesNotContain(vm.Problems, p => p.StartsWith("Anschriftfeld X"));
        Assert.True(vm.TrySave());
        Assert.Equal(22.5, Services.Workflow.LoadTemplate(SenderId).Layout.Address.X);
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

    // ------------------------------------------------------------------ Vorschau: Überlappung ist ein Fehler, Überlauf ein Hinweis

    [Fact]
    public void Preview_WorstCaseAndLatestInvoice_ReportExtents()
    {
        Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = SenderId });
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
    public void LayoutEditor_Overlap_IsError_AndBlocksSave()
    {
        var vm = new LayoutEditorViewModel(Services, Ui, Services.Senders.Get(SenderId)!);
        vm.BodyY = 70; // Rechnungsinhalt beginnt im Anschriftfeld
        vm.ApplyPreview(vm.RenderPreview(vm.ToLayout(), LayoutPreviewData.WorstCase));
        var overlap = Assert.Single(vm.Problems, p => p.Contains("Anschriftfeld reicht bis"));
        Assert.False(overlap.StartsWith("Hinweis"));

        Assert.False(vm.TrySave());
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Layout nicht gespeichert") && m.Contains("Anschriftfeld reicht bis"));
        Assert.Equal(Ferdinand.Output.Layout.LayoutConfig.Default.Body.Y, Services.Workflow.LoadTemplate(SenderId).Layout.Body.Y);
    }

    [Fact]
    public void LayoutEditor_Overflow_RemainsHint_SaveAllowed()
    {
        var vm = new LayoutEditorViewModel(Services, Ui, Services.Senders.Get(SenderId)!);
        vm.SetBodyBottom(0); // kleinste zulässige Höhe: Beispielrechnung läuft über, überlappt aber nicht
        var preview = vm.RenderPreview(vm.ToLayout(), LayoutPreviewData.WorstCase);
        vm.ApplyPreview(preview);
        Assert.Empty(preview.Overlaps);
        Assert.Contains(vm.Problems, p => p.StartsWith("Hinweis:") && p.Contains("unteren Rand"));
        Assert.True(vm.TrySave());
    }

    // ------------------------------------------------------------------ Briefbogen

    [Fact]
    public void ExistingTemplate_IsInspectedOnOpen()
    {
        // Briefbogen, der gespeichert wurde, bevor das Programm Briefbögen beim Hochladen prüfte
        Services.Senders.SetTemplate(SenderId, "alt.pdf", TestTemplates.Create("cmyk_fuellung"));
        var vm = Editor();
        Assert.Contains(vm.TemplateNotes, n => n.StartsWith("Fehler:") && n.Contains("CMYK"));
    }

    [Fact]
    public void Upload_RejectedTemplate_ShowsReasons_NotStored()
    {
        var page = new SendersViewModel(Services, Ui);
        Ui.PickFile = WriteTemp("schrift.pdf", TestTemplates.Create("schrift_nicht_eingebettet"));
        page.UploadTemplateCommand.Execute(null);

        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR:") && m.Contains("nicht eingebettet"));
        Assert.Null(Services.Senders.GetTemplate(SenderId));
    }

    [Fact]
    public void Upload_GoodTemplate_IsStored_WithNotes()
    {
        var page = new SendersViewModel(Services, Ui);
        Ui.PickFile = RepoPaths.Letterhead("service");
        page.UploadTemplateCommand.Execute(null);

        Assert.Contains(Ui.Messages, m => m.StartsWith("INFO: Briefbogen gespeichert") && m.Contains("Interpolate"));
        Assert.Equal("briefbogen-muster-service.pdf", Services.Senders.GetTemplate(SenderId)!.Value.FileName);
        Assert.Contains("briefbogen-muster-service.pdf", page.TemplateInfo);
    }

    [Fact]
    public void Senders_TemplateTooLarge_IsRejectedBeforeReading()
    {
        var vm = new SendersViewModel(Services, Ui);
        Directory.CreateDirectory(Dir);
        var file = Path.Combine(Dir, "riesig.pdf");
        using (var fs = File.Create(file)) fs.SetLength(SendersViewModel.MaxTemplateBytes + 1);
        Ui.PickFile = file;

        vm.UploadTemplateCommand.Execute(null);

        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Der Briefbogen „riesig.pdf“ ist zu groß") && m.Contains("5 MB"));
        Assert.Null(Services.Senders.GetTemplate(SenderId));
    }

    [Fact]
    public void RemoveTemplate_And_EditLayout()
    {
        Services.Senders.SetTemplate(SenderId, "x.pdf", TestTemplates.Create("rgb_sauber"));
        var page = new SendersViewModel(Services, Ui);
        page.RemoveTemplateCommand.Execute(null);
        Assert.Null(Services.Senders.GetTemplate(SenderId));
        Assert.StartsWith("Kein Briefbogen", page.TemplateInfo);

        page.EditLayoutCommand.Execute(null);
        Assert.Single(Ui.OpenedLayoutEditors);
    }

    // ------------------------------------------------------------------ Gestaltung ab 0.9

    private static LabelRow Label(LayoutEditorViewModel vm, string key) => vm.Labels.Single(l => l.Key == key);

    [Fact]
    public void ReferenceLineTemplate_IsApplied_FieldLabelsKept_AndSaved()
    {
        var vm = Editor();
        Label(vm, nameof(LayoutLabels.OrderNumber)).Text = "Ihr Job";
        vm.ApplyReferenceLineTemplateCommand.Execute(null);

        Assert.True(vm.IsReferenceLine);
        Assert.Equal("Datum", vm.InfoBlockName);
        var expected = LayoutConfig.ReferenceLineTemplate with
        {
            BodyBottom = LayoutConfig.Default.BodyBottom,           // gehört zum Briefbogen, bleibt
            Labels = LayoutConfig.ReferenceLineTemplate.Labels with { OrderNumber = "Ihr Job" },
        };
        Assert.Equal(expected, vm.ToLayout());
        Assert.False(vm.HasProblems, string.Join("; ", vm.Problems));
        Assert.True(vm.TrySave());
        Assert.Equal(expected, Services.Workflow.LoadTemplate(SenderId).Layout);

        // „Standard“ setzt die Gestaltung zurück, die Feldbeschriftung bleibt
        vm.ResetToDefaultCommand.Execute(null);
        Assert.Equal(LayoutConfig.Default with { Labels = new LayoutLabels { OrderNumber = "Ihr Job" } }, vm.ToLayout());
    }

    [Fact]
    public void Labels_EqualToDefault_AreNotStored_EmptyHeaderIs()
    {
        var vm = Editor();
        Label(vm, nameof(LayoutLabels.NameHeader)).Text = "";
        Label(vm, nameof(LayoutLabels.QuantityHeader)).Text = "Auflage";
        Label(vm, nameof(LayoutLabels.TotalHeader)).Text = LayoutLabels.DefaultTotalHeader;
        Assert.True(vm.IsDirty);
        var labels = vm.ToLayout().Labels;
        Assert.Equal(new LayoutLabels { NameHeader = "", QuantityHeader = "Auflage" }, labels);

        Label(vm, nameof(LayoutLabels.BuyerReference)).Text = "";
        Assert.Contains(vm.Problems, p => p.StartsWith("Beschriftung Referenz: darf nicht leer"));
        Assert.False(vm.TrySave());
    }

    [Fact]
    public void OptionalFontSizes_EmptyMeansAutomatic()
    {
        var vm = Editor();
        Assert.Equal("", vm["SmallFontSize"]);
        vm["SmallFontSize"] = "8";
        vm["TitleFontSize"] = "11";
        Assert.Equal((8.0, 11.0), (vm.ToLayout().SmallFontSize, vm.ToLayout().TitleFontSize));
        vm["SmallFontSize"] = "";
        Assert.Null(vm.ToLayout().SmallFontSize);
        vm["LineSpacing"] = "";                          // Pflichtfeld: leer ist eine Fehleingabe
        Assert.Contains(vm.Problems, p => p.Contains("Zeilenabstand"));
        vm["LineSpacing"] = "1,2";
        vm.TitleColor = "dunkelrot";
        Assert.Contains(vm.Problems, p => p.StartsWith("Farbe des Titels"));
        vm.TitleColor = "#C00000";
        Assert.False(vm.HasProblems, string.Join("; ", vm.Problems));
        Assert.Equal((1.2, "#C00000"), (vm.ToLayout().LineSpacing, vm.ToLayout().TitleColor));
    }

    [Fact]
    public void Audit_OldLayoutJson_LogsOnlyRealChanges()
    {
        // Stand wie von 0.8 gespeichert: ohne die neuen Eigenschaften
        Services.Senders.SetLayout(SenderId, """{ "FontSize": 9, "FontFamily": "Arial" }""");
        Services.Workflow.SaveLayout(SenderId, LayoutConfig.Default with { FontSize = 10 });
        var entry = Services.Audit.ForEntity(Ferdinand.Data.AuditEntity.Sender, SenderId)[^1];
        Assert.Equal(Ferdinand.Data.AuditActions.LayoutChanged, entry.Action);
        Assert.Equal(["Layout.FontSize"], entry.Changes.Select(c => c.Field));
    }

    [Fact]
    public void InvoiceMask_ShowsLabelsOfSender()
    {
        Services.Workflow.SaveLayout(SenderId, LayoutConfig.Default with
        {
            Labels = new LayoutLabels { OrderNumber = "Ihr Job", ServiceDate = "Übergabe an Versender" },
        });
        var editor = NewEditor();
        editor.SelectedSender = Services.Senders.Get(SenderId);
        Assert.Equal("Ihr Job", editor.OrderNumberLabel);
        Assert.Equal(LayoutLabels.DefaultBuyerReference, editor.BuyerReferenceLabel);
        Assert.Equal("Übergabe an Versender", editor.ServiceDateLabel);
        Assert.False(editor.IsDirty);
    }
}
