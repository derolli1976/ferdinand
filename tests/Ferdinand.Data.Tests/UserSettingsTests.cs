namespace Ferdinand.Data.Tests;

/// <summary>
/// Einstellungen je Benutzer: Lesen, Überschreiben, Entfernen; jeder Benutzer sieht nur seine eigenen Werte (bei
/// SQLite nach <see cref="Database.Actor"/>, ohne Groß-/Kleinschreibung; bei SQL Server nach dem Login, siehe
/// <c>SqlServerTests.UserSettings_ProgramUser_SeesOnlyOwnRows_UserSetByServer</c>). Nicht im Protokoll.
/// </summary>
public abstract class UserSettingsTests : IDisposable
{
    public sealed class Sqlite() : UserSettingsTests(TestStore.Sqlite());

    public sealed class SqlServer() : UserSettingsTests(TestStore.SqlServer());

    private readonly TestStore _store;
    private readonly UserSettingsRepository _settings;

    private UserSettingsTests(TestStore store)
    {
        _store = store;
        _store.Db.Actor = new AuditActor(@"DOMAENE\mmuster", "TS01");
        _settings = new UserSettingsRepository(_store.Db);
    }

    public void Dispose()
    {
        _store.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Set_Get_Overwrite_Remove()
    {
        Assert.Null(_settings.Get("invoice_list.columns"));
        _settings.Set("invoice_list.columns", "a");
        _settings.Set("invoice_list.columns", "b");
        _settings.Set("anderes", "x");
        Assert.Equal("b", _settings.Get("invoice_list.columns"));
        _settings.Set("invoice_list.columns", null);
        Assert.Null(_settings.Get("invoice_list.columns"));
        Assert.Equal("x", _settings.Get("anderes"));
        Assert.Empty(new AuditRepository(_store.Db).Search(new AuditFilter()));
    }

    [Fact]
    public void Sqlite_EachUserSeesOwnValues_IgnoringCase()
    {
        if (_store.Db is not SqliteDatabase sqlite) return;
        _settings.Set("k", "muster");
        var other = new UserSettingsRepository(new SqliteDatabase(sqlite.FilePath) { Actor = new AuditActor(@"DOMAENE\kkollegin", "TS02") });
        Assert.Null(other.Get("k"));
        other.Set("k", "kollegin");
        Assert.Equal("muster", _settings.Get("k"));

        var sameUser = new UserSettingsRepository(new SqliteDatabase(sqlite.FilePath) { Actor = new AuditActor(@"domaene\MMUSTER", "TS03") });
        Assert.Equal("muster", sameUser.Get("k"));
    }
}
