using System.Resources;
using System.Windows.Media.Imaging;
using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.Output.Tests;
using Microsoft.Data.Sqlite;

namespace Ferdinand.App.Tests;

/// <summary>Name „Ferdinand“, Menü, Statusleiste, Stammdaten-Fenster, Hilfe und „Über“.</summary>
public sealed class FerdinandUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-app-tests", Guid.NewGuid().ToString("N"));
    private readonly AppServices _services;
    private readonly FakeUi _ui = new();

    public FerdinandUiTests() => _services = new AppServices(new AppSettings { DataDirectory = Path.Combine(_dir, "daten") });

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir))
            foreach (var f in Directory.GetFiles(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private long AddSender() => _services.Senders.Insert(Samples.Sender() with { Id = 0 });

    private long Draft(long senderId, string number) =>
        _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = senderId, Number = number });

    private long Finalized(long senderId, string number)
    {
        var id = Draft(senderId, number);
        Assert.True(_services.Workflow.Finalize(id).Success);
        return id;
    }

    private MainViewModel Main(SettingsStore? store = null) => new(_services, _ui, store);

    // ------------------------------------------------------------------ Name, Symbol

    [Fact]
    public void AppInfo_NameIsFerdinand()
    {
        Assert.Equal("Ferdinand", AppInfo.Name);
        Assert.Equal($"Ferdinand {AppInfo.Version}", AppInfo.Title);
        Assert.Equal("E-Rechnungen für kleine Firmengruppen", AppInfo.Subtitle);
        Assert.Equal("Ferdinand", typeof(AppInfo).Assembly.GetName().Name);   // Ferdinand.exe (Vertrag mit dem Installer)
        Assert.EndsWith(Path.Combine("Hilfe"), AppInfo.HelpDirectory);
    }

    [Fact]
    public void AppInfo_AcronymMatchesNameAndInitials()
    {
        Assert.Equal(AppInfo.Name, AppInfo.Acronym, ignoreCase: true);
        var words = AppInfo.AcronymMeaning[..AppInfo.AcronymMeaning.IndexOf(" EN 16931", StringComparison.Ordinal)].Split(' ');
        var initials = string.Concat(words.Select(w => w[0]));
        Assert.Equal(string.Concat(AppInfo.Acronym.Where(char.IsUpper)), initials);   // FERDIAND – das kleine n zählt nicht
        Assert.Equal("FERDInAND – Fakturierung Elektronischer Rechnungen Durch Integrierte Ausgabe Nach DIN EN 16931", AppInfo.AcronymLine);
        Assert.EndsWith("Nach DIN EN 16931", new AboutViewModel(new AppSettings()).AcronymLine);   // Norm bricht nicht um
    }

    [Fact]
    public void Icon_IsEmbeddedWithAllSizes()
    {
        var assembly = typeof(AppInfo).Assembly;
        using var stream = assembly.GetManifestResourceStream("Ferdinand.g.resources");
        Assert.NotNull(stream);
        using var reader = new ResourceReader(stream);
        reader.GetResourceData("assets/ferdinand.ico", out _, out var data);
        // Ressourcen-Stream: 4 Byte Länge, dann die Datei
        using var ico = new MemoryStream(data, 4, data.Length - 4);
        var decoder = BitmapDecoder.Create(ico, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var sizes = decoder.Frames.Select(f => f.PixelWidth).Order().ToArray();
        Assert.Equal([16, 24, 32, 48, 64, 128, 256], sizes);
    }

    // ------------------------------------------------------------------ Liste: Etiketten, Statusleiste, leere Liste

    [Fact]
    public void Row_StatusKindAndCorrectionText()
    {
        var summary = new InvoiceSummary(1, InvoiceStatus.Finalized, InvoiceKind.Invoice, 1, "RE-1", "Kunde", new DateOnly(2026, 1, 2), 119m, null,
            CorrectionState: CorrectionState.Partial);
        var row = new InvoiceRow(summary, "Firma");
        Assert.Equal(InvoiceStatus.Finalized, row.StatusKind);
        Assert.Equal("Finalisiert", row.StatusText);
        Assert.True(row.HasCorrection);
        Assert.Equal("teilweise korrigiert", row.CorrectionText);
        Assert.Equal("Finalisiert · teilweise korrigiert", row.Status);

        var draft = new InvoiceRow(summary with { Status = InvoiceStatus.Draft, CorrectionState = CorrectionState.None }, "Firma");
        Assert.Equal("Entwurf", draft.StatusText);
        Assert.False(draft.HasCorrection);
        Assert.Equal("", draft.CorrectionText);
    }

    [Fact]
    public void OpenSum_OnlyFinalizedNotSent_CorrectionsSubtracted()
    {
        InvoiceRow Row(InvoiceStatus status, InvoiceKind kind, decimal gross) =>
            new(new InvoiceSummary(1, status, kind, 1, "X", "K", new DateOnly(2026, 1, 1), gross, null), "F");

        var rows = new[]
        {
            Row(InvoiceStatus.Finalized, InvoiceKind.Invoice, 100m),
            Row(InvoiceStatus.Finalized, InvoiceKind.Invoice, 50.5m),
            Row(InvoiceStatus.Finalized, InvoiceKind.Correction, 20m),
            Row(InvoiceStatus.Draft, InvoiceKind.Invoice, 1000m),
            Row(InvoiceStatus.Sent, InvoiceKind.Invoice, 1000m),
        };
        Assert.Equal(130.5m, MainViewModel.OpenSum(rows));
    }

    [Fact]
    public void StatusBar_CountAndOpenSum()
    {
        var sender = AddSender();
        Finalized(sender, "RE-A");
        Draft(sender, "RE-B");
        var main = Main();

        Assert.Equal("2 Rechnungen", main.CountText);
        var gross = main.Invoices.Single(r => r.Number == "RE-A").Summary.GrossTotal;
        Assert.Equal("offen (nicht versendet): " + De.Euro(gross), main.OpenSumText);
        Assert.Contains(AppInfo.Version, main.VersionText);
        Assert.False(main.IsEmpty);

        main.Selected = main.Invoices.Single(r => r.Number == "RE-A");
        main.MarkSentCommand.Execute(null);
        Assert.Equal("offen (nicht versendet): " + De.Euro(0m), main.OpenSumText);

        main.Search = "RE-B";
        Assert.Equal("1 Rechnung", main.CountText);
    }

    [Fact]
    public void EmptyState_DistinguishesEmptyDatabaseAndFilter()
    {
        var main = Main();
        Assert.True(main.IsEmpty);
        Assert.Equal("Noch keine Rechnungen – mit „Neue Rechnung“ beginnen.", main.EmptyText);

        Draft(AddSender(), "RE-A");
        main.Search = "gibt es nicht";
        Assert.True(main.HasSearch);
        Assert.True(main.IsEmpty);
        Assert.Equal("Keine Rechnungen gefunden.", main.EmptyText);

        main.ClearSearchCommand.Execute(null);
        Assert.Equal("", main.Search);
        Assert.False(main.HasSearch);
        Assert.False(main.IsEmpty);
    }

    [Fact]
    public void New_WithoutSender_PointsToMasterDataMenu()
    {
        Main().NewCommand.Execute(null);
        Assert.Contains("INFO: " + MainViewModel.NoSenderHint, _ui.Messages);
        Assert.Contains("Stammdaten", MainViewModel.NoSenderHint);
        Assert.Empty(_ui.OpenedEditors);
    }

    // ------------------------------------------------------------------ Stammdaten-Fenster

    [Fact]
    public void ShowSenders_OpensWindow_AndRefreshesFilterAfterwards()
    {
        var main = Main();
        Assert.Single(main.SenderOptions); // „Alle Firmen“
        AddSender();                       // z. B. im Fenster angelegt
        main.ShowSendersCommand.Execute(null);

        Assert.IsType<SendersViewModel>(Assert.Single(_ui.OpenedWindows));
        Assert.Equal(2, main.SenderOptions.Count);
    }

    [Fact]
    public void ShowRecipients_OpensFreshViewModel()
    {
        var main = Main();
        main.ShowRecipientsCommand.Execute(null);
        main.ShowRecipientsCommand.Execute(null);
        Assert.Equal(2, _ui.OpenedWindows.OfType<RecipientsViewModel>().Distinct().Count());
    }

    [Fact]
    public void MasterData_ConfirmClose_AsksForUnsavedChanges()
    {
        var id = _services.Recipients.Insert(new Recipient { Address = new Address { Name = "Kunde A", Street = "Weg 1", Postcode = "11111", City = "Ort" } });
        var vm = new RecipientsViewModel(_services, _ui);
        Assert.True(vm.ConfirmClose()); // nichts geändert → ohne Rückfrage
        Assert.DoesNotContain(_ui.Messages, m => m.StartsWith("ASK:"));

        vm.Selected = vm.Items.Single(r => r.Id == id);
        vm.Street = "Neu 2";
        _ui.AskAnswer = null;                       // Abbrechen → Fenster bleibt offen
        Assert.False(vm.ConfirmClose());
        _ui.AskAnswer = true;                       // Ja → speichern und schließen
        Assert.True(vm.ConfirmClose());
        Assert.Equal("Neu 2", _services.Recipients.Get(id)!.Address.Street);

        var senders = new SendersViewModel(_services, _ui);
        senders.NewCommand.Execute(null);
        senders.ShortName = "NEU";
        _ui.AskAnswer = false;                      // Nein → verwerfen
        Assert.True(senders.ConfirmClose());
        Assert.Empty(_services.Senders.List());
    }

    // ------------------------------------------------------------------ Speicherorte

    [Fact]
    public void EditSettings_Cancel_SavesNothing()
    {
        var userDir = Path.Combine(_dir, "user");
        var main = Main(new SettingsStore(Path.Combine(_dir, "app"), userDir, Path.Combine(_dir, "common")));
        _ui.SettingsResult = null;
        main.EditSettingsCommand.Execute(null);
        Assert.Equal(_services.Settings, Assert.IsType<AppSettings>(Assert.Single(_ui.OpenedWindows)));
        Assert.False(Directory.Exists(userDir));
    }

    [Fact]
    public void EditSettings_Changed_SavesForUser_AndAsksForRestart()
    {
        var store = new SettingsStore(Path.Combine(_dir, "app"), Path.Combine(_dir, "user"), Path.Combine(_dir, "common"));
        var main = Main(store);
        main.FindSettingsOverride = () => null;
        _ui.SettingsResult = new AppSettings { DataDirectory = Path.Combine(_dir, "neu") };
        main.EditSettingsCommand.Execute(null);

        Assert.Equal(Path.Combine(_dir, "neu"), store.Load().DataDirectory);
        var info = Assert.Single(_ui.Messages);
        Assert.Contains("Neustart", info);
        Assert.DoesNotContain("Vorrang", info);
    }

    [Fact]
    public void EditSettings_WithMachineDefault_WarnsAboutPriority()
    {
        var main = Main(new SettingsStore(Path.Combine(_dir, "app"), Path.Combine(_dir, "user"), Path.Combine(_dir, "common")));
        main.FindSettingsOverride = () => @"C:\ProgramData\Ferdinand\ferdinand.settings.json";
        _ui.SettingsResult = new AppSettings { DataDirectory = Path.Combine(_dir, "neu") };
        main.EditSettingsCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.Contains("Vorrang") && m.Contains(@"C:\ProgramData\Ferdinand\ferdinand.settings.json"));
    }

    [Fact]
    public void EditSettings_Unchanged_SavesNothing()
    {
        var userDir = Path.Combine(_dir, "user");
        var main = Main(new SettingsStore(Path.Combine(_dir, "app"), userDir, Path.Combine(_dir, "common")));
        _ui.SettingsResult = _services.Settings with { };
        main.EditSettingsCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.Contains("nicht geändert"));
        Assert.False(Directory.Exists(userDir));
    }

    [Fact]
    public void SettingsLocations_ProgramFolderBeforeProgramData()
    {
        var app = Directory.CreateDirectory(Path.Combine(_dir, "app")).FullName;
        var common = Directory.CreateDirectory(Path.Combine(_dir, "common")).FullName;
        Assert.Null(SettingsLocations.FindOverride(app, common));

        File.WriteAllText(Path.Combine(common, "ferdinand.settings.json"), "{}");
        Assert.Equal(Path.Combine(common, "ferdinand.settings.json"), SettingsLocations.FindOverride(app, common));

        File.WriteAllText(Path.Combine(app, "ferdinand.settings.json"), "{}");
        Assert.Equal(Path.Combine(app, "ferdinand.settings.json"), SettingsLocations.FindOverride(app, common));
    }

    [Fact]
    public void SettingsLocations_AlsoFindsOldNames()
    {
        var app = Directory.CreateDirectory(Path.Combine(_dir, "app")).FullName;
        var common = Directory.CreateDirectory(Path.Combine(_dir, "common")).FullName;
        var oldCommon = Directory.CreateDirectory(Path.Combine(_dir, "old-common")).FullName;

        File.WriteAllText(Path.Combine(oldCommon, "erechnung.settings.json"), "{}");
        Assert.Equal(Path.Combine(oldCommon, "erechnung.settings.json"), SettingsLocations.FindOverride(app, common, oldCommon));

        File.WriteAllText(Path.Combine(app, "erechnung.settings.json"), "{}");
        Assert.Equal(Path.Combine(app, "erechnung.settings.json"), SettingsLocations.FindOverride(app, common, oldCommon));
        File.WriteAllText(Path.Combine(app, "ferdinand.settings.json"), "{}");
        Assert.Equal(Path.Combine(app, "ferdinand.settings.json"), SettingsLocations.FindOverride(app, common, oldCommon));
    }

    // ------------------------------------------------------------------ Hilfe, Über

    [Fact]
    public void Help_MissingPdf_NamesExpectedPath()
    {
        var main = Main();
        main.HelpDirectory = Path.Combine(_dir, "Hilfe");
        main.OpenManualCommand.Execute(null);

        Assert.Empty(_ui.OpenedFiles);
        var expected = Path.Combine(_dir, "Hilfe", "Ferdinand-Bedienung.pdf");
        Assert.Contains(_ui.Messages, m => m.StartsWith("INFO:") && m.Contains(expected));
    }

    [Fact]
    public void Help_OpensInstalledPdfs()
    {
        var help = Directory.CreateDirectory(Path.Combine(_dir, "Hilfe")).FullName;
        File.WriteAllText(Path.Combine(help, AppInfo.ManualFile), "%PDF");
        File.WriteAllText(Path.Combine(help, AppInfo.SetupGuideFile), "%PDF");
        var main = Main();
        main.HelpDirectory = help;

        main.OpenManualCommand.Execute(null);
        main.OpenSetupGuideCommand.Execute(null);
        Assert.Equal([Path.Combine(help, "Ferdinand-Bedienung.pdf"), Path.Combine(help, "Ferdinand-Einrichtung.pdf")], _ui.OpenedFiles);

        _ui.FailOpenFile = true;
        main.OpenManualCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Die Anleitung konnte nicht geöffnet werden"));
    }

    [Fact]
    public void About_ShowsNameVersionPathsAndLibraries()
    {
        Main().AboutCommand.Execute(null);
        var about = Assert.IsType<AboutViewModel>(Assert.Single(_ui.OpenedWindows));
        Assert.Equal("Ferdinand", about.Name);
        Assert.Contains(AppInfo.Version, about.Version);
        Assert.Equal(_services.Settings.DataDirectory, about.DataDirectory);
        Assert.Equal(_services.Settings.EffectiveArchiveDirectory, about.ArchiveDirectory);
        Assert.Contains("keine Garantie", about.Disclaimer);
        Assert.Contains(about.Libraries, l => l.Name == "ZUGFeRD-csharp" && l.License == "Apache-2.0");
        Assert.All(about.Libraries, l => Assert.False(string.IsNullOrWhiteSpace(l.License)));
    }
}
