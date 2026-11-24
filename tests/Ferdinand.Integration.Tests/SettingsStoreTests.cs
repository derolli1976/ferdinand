using Ferdinand.Application;
using Ferdinand.TestSupport;

namespace Ferdinand.Integration.Tests;

/// <summary>
/// Speicherorte (<see cref="SettingsStore"/>): Vorgabe im Programmordner vor ProgramData vor der Benutzerdatei,
/// fehlerhafte Dateien, atomares Speichern, Demo-Kennzeichen.
/// </summary>
public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new("ferdinand-it");

    public void Dispose() => _temp.Dispose();

    private string Dir(string name) => _temp.Combine(name);

    private SettingsStore Store() => new(Dir("app"), Dir("user"), Dir("common"));

    // ------------------------------------------------------------------ Reihenfolge der Dateien

    [Fact]
    public void MachineFileWins_SaveGoesToUserFile()
    {
        var app = _temp.Create("app");
        var store = Store();
        Assert.False(store.Load().IsConfigured);

        store.Save(new AppSettings { DataDirectory = @"\\server\user" });
        Assert.Equal(@"\\server\user", store.Load().DataDirectory);

        File.WriteAllText(Path.Combine(app, "ferdinand.settings.json"), """{ "DataDirectory": "\\\\server\\zentral" }""");
        Assert.Equal(@"\\server\zentral", store.Load().DataDirectory);
        Assert.Equal(Path.Combine(@"\\server\zentral", "Ablage"), store.Load().EffectiveArchiveDirectory);
    }

    [Fact]
    public void CommonFile_AppliesToAllUsers_ButAppFileWins()
    {
        var app = _temp.Create("app");
        var common = _temp.Create("common");
        var store = Store();
        store.Save(new AppSettings { DataDirectory = @"\\server\user" });

        File.WriteAllText(Path.Combine(common, "ferdinand.settings.json"), """{ "DataDirectory": "\\\\server\\alle" }""");
        Assert.Equal(@"\\server\alle", store.Load().DataDirectory);

        File.WriteAllText(Path.Combine(app, "ferdinand.settings.json"), """{ "DataDirectory": "\\\\server\\programm" }""");
        Assert.Equal(@"\\server\programm", store.Load().DataDirectory);
    }

    [Fact]
    public void FindOverride_ProgramFolderBeforeProgramData()
    {
        var app = _temp.Create("app");
        var common = _temp.Create("common");
        var store = Store();
        Assert.Null(store.FindOverride());

        File.WriteAllText(Path.Combine(common, "ferdinand.settings.json"), "{}");
        Assert.Equal(Path.Combine(common, "ferdinand.settings.json"), store.FindOverride());

        File.WriteAllText(Path.Combine(app, "ferdinand.settings.json"), "{}");
        Assert.Equal(Path.Combine(app, "ferdinand.settings.json"), store.FindOverride());
    }

    // ------------------------------------------------------------------ fehlerhafte Dateien

    [Fact]
    public void BrokenMachineFile_IsSkippedWithMessage_UserFileWins()
    {
        var app = _temp.Create("app");
        var machineFile = Path.Combine(app, "ferdinand.settings.json");
        File.WriteAllText(machineFile, "{ \"DataDirectory\": ");
        var store = Store();

        var defaults = store.Load(out var error);
        Assert.False(defaults.IsConfigured);
        Assert.NotNull(error);
        Assert.Contains(machineFile, error);
        Assert.Contains("fehlerhaft", error);

        store.Save(new AppSettings { DataDirectory = @"\\server\user" });
        Assert.Equal(@"\\server\user", store.Load(out error).DataDirectory);
        Assert.Contains(machineFile, error);
        Assert.Equal(@"\\server\user", store.Load().DataDirectory); // ohne Meldung, wirft nicht
    }

    [Fact]
    public void ValidFiles_HaveNoError()
    {
        var store = Store();
        store.Load(out var error);
        Assert.Null(error);
        store.Save(new AppSettings { DataDirectory = @"\\server\user" });
        Assert.Equal(@"\\server\user", store.Load(out error).DataDirectory);
        Assert.Null(error);
    }

    // ------------------------------------------------------------------ Speichern

    [Fact]
    public void Save_ReplacesFileAtomically_WithoutLeftoverTempFile()
    {
        var store = Store();
        store.Save(new AppSettings { DataDirectory = @"\\server\alt" });
        store.Save(new AppSettings { DataDirectory = @"\\server\neu" });

        Assert.Equal(@"\\server\neu", store.Load().DataDirectory);
        Assert.Equal([store.UserFile], Directory.GetFiles(Dir("user")));
    }

    [Fact]
    public void Save_Failure_KeepsOldFile_AndRemovesTempFile()
    {
        var store = Store();
        store.Save(new AppSettings { DataDirectory = @"\\server\alt" });

        // Datei gesperrt (z. B. von einer anderen Sitzung geöffnet) → Ersetzen scheitert
        Exception? error;
        using (new FileStream(store.UserFile, FileMode.Open, FileAccess.Read, FileShare.None))
            error = Record.Exception(() => store.Save(new AppSettings { DataDirectory = @"\\server\neu" }));

        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.Equal(@"\\server\alt", store.Load().DataDirectory);
        Assert.Equal([store.UserFile], Directory.GetFiles(Dir("user")));
    }

    [Fact]
    public void DemoFlag_IsNeverSaved()
    {
        var store = Store();
        store.Save(new AppSettings { DataDirectory = @"C:\Daten", IsDemo = true });
        Assert.DoesNotContain("IsDemo", File.ReadAllText(store.UserFile));
        Assert.False(store.Load().IsDemo);
    }
}
