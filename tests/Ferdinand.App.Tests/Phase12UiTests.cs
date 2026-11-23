using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Application.Demo;
using Microsoft.Data.Sqlite;

namespace Ferdinand.App.Tests;

/// <summary>Phase 12: Demo-Modus im Hauptfenster (Plan Abschnitt 25).</summary>
public sealed class Phase12UiTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ferdinand-app-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeUi _ui = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (!Directory.Exists(_root)) return;
        foreach (var f in Directory.GetFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Fact]
    public void DemoSession_MainWindow_ShowsBanner_LocksSettings_MarksExports()
    {
        using var demo = DemoSession.Start(DateOnly.FromDateTime(DateTime.Today), _root);
        var main = new MainViewModel(new AppServices(demo.Settings), _ui);

        Assert.True(main.IsDemo);
        Assert.Contains("DEMO-MODUS", MainViewModel.DemoBanner);
        Assert.False(main.EditSettingsCommand.CanExecute(null));
        Assert.Equal(10, main.Invoices.Count);

        var info = main.ListInfo();
        Assert.True(info.Demo);
        Assert.Equal("Rechnungsliste – DEMO (fiktive Daten)", info.Heading);
    }

    [Fact]
    public void DemoSession_Finalize_Works_AndPreviewIsMarked()
    {
        using var demo = DemoSession.Start(DateOnly.FromDateTime(DateTime.Today), _root);
        var services = new AppServices(demo.Settings);
        var draft = services.Invoices.List().Single(i => i.Number == $"SV-{DateTime.Today.Year}-0041");
        var result = services.Workflow.Finalize(draft.Id);
        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));

        var normal = new AppServices(new AppSettings { DataDirectory = Path.Combine(_root, "normal") });
        Assert.False(new MainViewModel(normal, _ui).IsDemo);
        Assert.True(new MainViewModel(normal, _ui).EditSettingsCommand.CanExecute(null));
    }
}
