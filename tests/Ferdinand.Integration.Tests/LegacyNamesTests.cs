using System.Text.Json;
using Ferdinand.Application;
using Ferdinand.Data;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Integration.Tests;

/// <summary>Phase 8: Übergang von den Namen bis 0.2.0 („ERechnung“/„erechnung“) auf „Ferdinand“.</summary>
public sealed class LegacyNamesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-it", Guid.NewGuid().ToString("N"));

    public LegacyNamesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string P(string name) => Path.Combine(_dir, name);

    [Fact]
    public void OldDatabase_IsRenamed_WithJournalAndBackups_AndStillOpens()
    {
        var old = new Database(P("erechnung.db"));
        old.EnsureCreated();
        new SettingsRepository(old).Set("probe", "1");
        SqliteConnection.ClearAllPools();
        File.WriteAllText(P("erechnung.db.v3.bak"), "sicherung");
        File.WriteAllText(P("erechnung.lock.info"), "alt");

        Assert.True(LegacyNames.MigrateDataDirectory(_dir, "ferdinand.db"));

        Assert.False(File.Exists(P("erechnung.db")));
        Assert.True(File.Exists(P("ferdinand.db.v3.bak")));
        Assert.False(File.Exists(P("erechnung.lock.info")));
        var db = new Database(P("ferdinand.db"));
        db.EnsureCreated();
        Assert.Equal("1", new SettingsRepository(db).Get("probe"));
    }

    [Fact]
    public void HotJournal_MovesWithDatabase()
    {
        File.WriteAllText(P("erechnung.db"), "db");
        File.WriteAllText(P("erechnung.db-journal"), "journal");
        Assert.True(LegacyNames.MigrateDataDirectory(_dir, "ferdinand.db"));
        Assert.Equal("journal", File.ReadAllText(P("ferdinand.db-journal")));
        Assert.False(File.Exists(P("erechnung.db-journal")));
    }

    [Fact]
    public void ExistingNewDatabase_IsNeverOverwritten()
    {
        File.WriteAllText(P("erechnung.db"), "alt");
        File.WriteAllText(P("ferdinand.db"), "neu");
        Assert.False(LegacyNames.MigrateDataDirectory(_dir, "ferdinand.db"));
        Assert.Equal("neu", File.ReadAllText(P("ferdinand.db")));
        Assert.Equal("alt", File.ReadAllText(P("erechnung.db")));
    }

    [Fact]
    public void NothingToDo_WithoutOldDatabase() => Assert.False(LegacyNames.MigrateDataDirectory(_dir, "ferdinand.db"));

    [Fact]
    public void Settings_AreReadFromOldPlaces_AndUserSettingsAreCarriedOver()
    {
        string app = P("app"), user = P("user"), common = P("common"), oldUser = P("old-user"), oldCommon = P("old-common");
        foreach (var d in new[] { app, user, common, oldUser, oldCommon }) Directory.CreateDirectory(d);
        var store = new SettingsStore(app, user, common, oldUser, oldCommon);
        static string Json(string dir) => JsonSerializer.Serialize(new AppSettings { DataDirectory = dir });

        // alte Benutzereinstellungen → gelesen und an den neuen Ort übernommen
        File.WriteAllText(Path.Combine(oldUser, "settings.json"), Json(@"\\server\alt-benutzer"));
        Assert.Equal(@"\\server\alt-benutzer", store.Load().DataDirectory);
        Assert.True(File.Exists(store.UserFile));

        // alte ProgramData-Vorgabe hat Vorrang vor Benutzereinstellungen
        File.WriteAllText(Path.Combine(oldCommon, "erechnung.settings.json"), Json(@"\\server\alt-alle"));
        Assert.Equal(@"\\server\alt-alle", store.Load().DataDirectory);

        // neuer Name schlägt alten am selben Ort; Programmordner vor ProgramData
        File.WriteAllText(Path.Combine(common, "ferdinand.settings.json"), Json(@"\\server\neu-alle"));
        Assert.Equal(@"\\server\neu-alle", store.Load().DataDirectory);
        File.WriteAllText(Path.Combine(app, "erechnung.settings.json"), Json(@"\\server\alt-programm"));
        Assert.Equal(@"\\server\alt-programm", store.Load().DataDirectory);
    }
}
