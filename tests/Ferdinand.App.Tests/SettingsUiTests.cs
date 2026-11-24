using Ferdinand.Application;

namespace Ferdinand.App.Tests;

/// <summary>Dialog „Speicherorte“: speichert nur Änderungen für den Benutzer, fordert zum Neustart auf, warnt vor vorrangigen Vorgaben.</summary>
public sealed class SettingsUiTests : AppTestContext
{
    public SettingsUiTests() : base(withSender: false) { }

    [Fact]
    public void EditSettings_Cancel_SavesNothing()
    {
        var userDir = Path.Combine(Dir, "user");
        var main = Main(new SettingsStore(Path.Combine(Dir, "app"), userDir, Path.Combine(Dir, "common")));
        Ui.SettingsResult = null;
        main.EditSettingsCommand.Execute(null);
        Assert.Equal(Services.Settings, Assert.IsType<AppSettings>(Assert.Single(Ui.OpenedWindows)));
        Assert.False(Directory.Exists(userDir));
    }

    [Fact]
    public void EditSettings_Changed_SavesForUser_AndAsksForRestart()
    {
        var store = new SettingsStore(Path.Combine(Dir, "app"), Path.Combine(Dir, "user"), Path.Combine(Dir, "common"));
        var main = Main(store);
        Ui.SettingsResult = new AppSettings { DataDirectory = Path.Combine(Dir, "neu") };
        main.EditSettingsCommand.Execute(null);

        Assert.Equal(Path.Combine(Dir, "neu"), store.Load().DataDirectory);
        var info = Assert.Single(Ui.Messages);
        Assert.Contains("Neustart", info);
        Assert.DoesNotContain("Vorrang", info);
    }

    [Fact]
    public void EditSettings_WithMachineDefault_WarnsAboutPriority()
    {
        var common = Directory.CreateDirectory(Path.Combine(Dir, "common")).FullName;
        var machineDefault = Path.Combine(common, SettingsStore.OverrideFileName);
        File.WriteAllText(machineDefault, "{}");
        var main = Main(new SettingsStore(Path.Combine(Dir, "app"), Path.Combine(Dir, "user"), common));
        Ui.SettingsResult = new AppSettings { DataDirectory = Path.Combine(Dir, "neu") };
        main.EditSettingsCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.Contains("Vorrang") && m.Contains(machineDefault));
    }

    [Fact]
    public void EditSettings_Unchanged_SavesNothing()
    {
        var userDir = Path.Combine(Dir, "user");
        var main = Main(new SettingsStore(Path.Combine(Dir, "app"), userDir, Path.Combine(Dir, "common")));
        Ui.SettingsResult = Services.Settings with { };
        main.EditSettingsCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.Contains("nicht geändert"));
        Assert.False(Directory.Exists(userDir));
    }
}
