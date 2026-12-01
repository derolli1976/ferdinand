using Ferdinand.Application;
using Ferdinand.Data;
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

    // ------------------------------------------------------------------ Vorgabe unter ProgramData (Befund 4)

    [Fact]
    public void UnprotectedProgramDataFile_IsSkippedWithMessage_UserSettingsApply()
    {
        var common = _temp.Create("common");
        var commonFile = Path.Combine(common, "ferdinand.settings.json");
        File.WriteAllText(commonFile, """{ "DataDirectory": "\\\\fremd\\daten" }""");
        var store = new SettingsStore(Dir("app"), Dir("user"), common, _ => "Besitzer ist „DOMAENE\\jemand“ statt der Administratoren");
        store.Save(new AppSettings { DataDirectory = @"\\server\user" });

        Assert.Equal(@"\\server\user", store.Load(out var error).DataDirectory);
        Assert.Contains(commonFile, error);
        Assert.Contains("wird nicht verwendet: Besitzer ist „DOMAENE\\jemand“", error);
        Assert.Null(store.FindOverride());

        var trusted = new SettingsStore(Dir("app"), Dir("user"), common, _ => null);
        Assert.Equal(@"\\fremd\daten", trusted.Load(out error).DataDirectory);
        Assert.Null(error);
        Assert.Equal(commonFile, trusted.FindOverride());
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void ProtectedFile_SystemFileIsProtected_FileWritableForEveryoneIsNot()
    {
        Assert.Null(ProtectedFile.Problem(Path.Combine(Environment.SystemDirectory, "kernel32.dll")));

        var file = Path.Combine(_temp.Create("acl"), "ferdinand.settings.json");
        File.WriteAllText(file, "{}");
        // vom Test angelegt: Besitzer ist der angemeldete Benutzer (bzw. bei erhöhten Rechten die Administratoren)
        var info = new FileInfo(file);
        var security = info.GetAccessControl();
        security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
            new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null),
            System.Security.AccessControl.FileSystemRights.Modify, System.Security.AccessControl.AccessControlType.Allow));
        info.SetAccessControl(security);
        Assert.NotNull(ProtectedFile.Problem(file));
        Assert.NotNull(ProtectedFile.Problem(Path.Combine(_temp.Path, "gibts-nicht.json")));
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

    // ------------------------------------------------------------------ Datenbankart (SQLite / SQL Server)

    [Fact]
    public void OldFile_WithoutDatabaseKind_IsSqlite_WithSessionLock()
    {
        var store = Store();
        Directory.CreateDirectory(Dir("user"));
        File.WriteAllText(store.UserFile, """{ "DataDirectory": "C:\\Daten", "ArchiveDirectory": null }""");

        var settings = store.Load();
        Assert.Equal(DatabaseKind.Sqlite, settings.DatabaseKind);
        Assert.True(settings.IsConfigured);
        Assert.True(settings.UsesSessionLock);
        Assert.Null(settings.SqlServerConnectionString);
        var db = Assert.IsType<SqliteDatabase>(settings.CreateDatabase());
        Assert.Equal(Path.Combine(@"C:\Daten", "ferdinand.db"), db.FilePath);
    }

    [Fact]
    public void SqlServerSettings_RoundTrip_WithoutSessionLock()
    {
        var store = Store();
        var settings = new AppSettings
        {
            DatabaseKind = DatabaseKind.SqlServer,
            SqlServerConnectionString = "Server=sql01;Database=Buchhaltung;Integrated Security=True",
            ArchiveDirectory = @"\\server\ablage",
        };
        store.Save(settings);

        var text = File.ReadAllText(store.UserFile);
        Assert.Contains("\"SqlServer\"", text); // lesbar für Vorgabedateien der IT
        foreach (var computed in new[] { "IsConfigured", "UsesSessionLock", "DatabasePath", "EffectiveArchiveDirectory" })
            Assert.DoesNotContain(computed, text);

        var loaded = store.Load();
        Assert.Equal(settings, loaded);
        Assert.True(loaded.IsConfigured);
        Assert.False(loaded.UsesSessionLock);
        var db = Assert.IsType<SqlServerDatabase>(loaded.CreateDatabase()); // ohne Verbindungsaufbau
        Assert.Equal("sql01 / Buchhaltung", db.Location);
    }

    [Fact]
    public void SqlServer_FromCommonOverrideFile()
    {
        var common = _temp.Create("common");
        File.WriteAllText(Path.Combine(common, "ferdinand.settings.json"), """
            { "DatabaseKind": "SqlServer", "SqlServerConnectionString": "Server=sql01;Database=Buchhaltung;Integrated Security=True",
              "ArchiveDirectory": "\\\\server\\ablage" }
            """);
        var settings = Store().Load();
        Assert.Equal(DatabaseKind.SqlServer, settings.DatabaseKind);
        Assert.Equal(@"\\server\ablage", settings.EffectiveArchiveDirectory);
        Assert.Equal("", settings.DataDirectory); // kein Datenordner nötig
        Assert.True(settings.IsConfigured);
    }

    [Fact]
    public void SqlServer_IsConfigured_NeedsOnlyConnection_ArchiveIsOptional()
    {
        var sql = new AppSettings { DatabaseKind = DatabaseKind.SqlServer };
        Assert.False(sql.IsConfigured);
        Assert.False((sql with { ArchiveDirectory = @"\\server\ablage" }).IsConfigured); // keine Verbindung
        Assert.True((sql with { SqlServerConnectionString = "Server=x;Database=y" }).IsConfigured); // Ablage optional („nur Datenbank“)
        Assert.Equal(@"\\server\ablage", (sql with { ArchiveDirectory = @"\\server\ablage" }).EffectiveArchiveDirectory);
        // ein (aus der SQLite-Zeit) gespeicherter Datenordner wirkt bei SQL Server nicht als Ablage
        Assert.Equal("", (sql with { DataDirectory = @"\\server\daten" }).EffectiveArchiveDirectory);
        Assert.Equal(@"\\server\daten\Ablage", new AppSettings { DataDirectory = @"\\server\daten" }.EffectiveArchiveDirectory);
    }

    [Fact]
    public void IncompleteSqlServerFile_KeepsDatabaseKind_ForTheDialog()
    {
        // Vorgabe der IT mit Datenbankart und Ablage, aber ohne Verbindung: der Dialog soll SQL Server zeigen, nicht SQLite
        var common = _temp.Create("common");
        File.WriteAllText(Path.Combine(common, SettingsStore.OverrideFileName),
            """{ "DatabaseKind": "SqlServer", "ArchiveDirectory": "\\\\server\\ablage" }""");
        var settings = Store().Load();
        Assert.False(settings.IsConfigured);
        Assert.Equal(DatabaseKind.SqlServer, settings.DatabaseKind);
        Assert.Equal(@"\\server\ablage", settings.ArchiveDirectory);

        // eine vollständige Benutzerdatei hat weiterhin Vorrang vor einer unvollständigen Vorgabe
        Store().Save(new AppSettings { DataDirectory = @"\\server\user" });
        Assert.Equal(@"\\server\user", Store().Load().DataDirectory);
    }

    [Fact]
    public void DatabaseDisplay_ShowsDataFolder_OrServerAndDatabase()
    {
        Assert.Equal(@"\\server\daten", new AppSettings { DataDirectory = @"\\server\daten" }.DatabaseDisplay);
        var sql = new AppSettings { DatabaseKind = DatabaseKind.SqlServer, SqlServerConnectionString = @"Server=sql01\SQLEXPRESS;Database=Buchhaltung" };
        Assert.Equal(@"SQL Server sql01\SQLEXPRESS / Buchhaltung", sql.DatabaseDisplay);
        Assert.Equal("SQL Server (Verbindung ungültig)", (sql with { SqlServerConnectionString = "Unsinn" }).DatabaseDisplay);
        Assert.Null(new AppSettings().SqlServer);
    }

    [Fact]
    public void OpenDatabase_RecordsDataLevel_AndRejectsNewerLevel()
    {
        var settings = new AppSettings { DataDirectory = _temp.Create("daten") };
        var db = settings.OpenDatabase();
        Assert.Throws<IncompatibleDatabaseException>(() => DataLevel.Ensure(db, DataLevel.Current - 1)); // Stand eingetragen

        DataLevel.Ensure(db, DataLevel.Current + 1);
        var ex = Assert.Throws<IncompatibleDatabaseException>(settings.OpenDatabase);
        Assert.Contains("Bitte FERDInAND aktualisieren", ex.Message);
    }
}
