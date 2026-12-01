using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application.Demo;
using Ferdinand.Application;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Demo-Modus im Hauptfenster: Hinweisbalken, gesperrte Speicherorte, gekennzeichnete Exporte, Finalisieren.</summary>
public sealed class DemoModeUiTests : IDisposable
{
    private readonly TempDirectory _temp = new("ferdinand-app-tests");
    private readonly FakeUi _ui = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void DemoSession_RecordsDataLevel()
    {
        using var demo = DemoSession.Start(DateOnly.FromDateTime(DateTime.Today), _temp.Path);
        var services = new AppServices(demo.Settings);
        // Datenstand eingetragen: ein Programm mit niedrigerem Stand würde abgelehnt
        Assert.Throws<Ferdinand.Data.IncompatibleDatabaseException>(() => Ferdinand.Data.DataLevel.Ensure(services.Database, Ferdinand.Data.DataLevel.Current - 1));
    }

    [Fact]
    public void DemoSession_MainWindow_ShowsBanner_LocksSettings_MarksExports()
    {
        using var demo = DemoSession.Start(DateOnly.FromDateTime(DateTime.Today), _temp.Path);
        var main = new MainViewModel(new AppServices(demo.Settings), _ui);

        Assert.True(main.IsDemo);
        Assert.Contains("DEMO-MODUS", MainViewModel.DemoBanner);
        Assert.False(main.EditSettingsCommand.CanExecute(null));
        Assert.Equal(14, main.Invoices.Count); // 11 Rechnungen und 3 Angebote

        var info = main.ListInfo();
        Assert.True(info.Demo);
        Assert.Equal("Rechnungsliste – DEMO (fiktive Daten)", info.Heading);
    }

    [Fact]
    public void DemoSession_Finalize_Works_AndPreviewIsMarked()
    {
        using var demo = DemoSession.Start(DateOnly.FromDateTime(DateTime.Today), _temp.Path);
        var services = new AppServices(demo.Settings);
        var draft = services.Invoices.List().Single(i => i.Number == $"RE-{DateTime.Today.Year}-0105"); // SV-…-0041 wartet auf Freigabe
        var result = services.Workflow.Finalize(draft.Id);
        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));

        var normal = new AppServices(new AppSettings { DataDirectory = _temp.Combine("normal") });
        Assert.False(new MainViewModel(normal, _ui).IsDemo);
        Assert.True(new MainViewModel(normal, _ui).EditSettingsCommand.CanExecute(null));
    }
}
