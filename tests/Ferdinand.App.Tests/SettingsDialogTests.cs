using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Data;
using Microsoft.Data.SqlClient;

namespace Ferdinand.App.Tests;

/// <summary>
/// Dialog „Datenbank und Speicherorte“ (<see cref="SettingsViewModel"/>): SQLite oder SQL Server, Verbindungstest,
/// Rückfrage beim Wechsel der Datenbankart; dazu Statuszeile, Info-Fenster und Meldungen bei Datenbankausfall.
/// </summary>
public sealed class SettingsDialogTests : AppTestContext
{
    private const string Cs = "Data Source=sql01;Initial Catalog=Buchhaltung;Integrated Security=True;Encrypt=True;Trust Server Certificate=True";

    public SettingsDialogTests() : base(withSender: false) { }

    private readonly List<string> _checked = [];
    private ConnectionCheck _checkResult = ConnectionCheck.Ok("Verbindung funktioniert.");

    private SettingsViewModel Dialog(AppSettings current) => new(current, Ui, cs => { _checked.Add(cs); return _checkResult; })
    {
        FolderProblem = _ => null,
    };

    private AppSettings SqlServer(string cs = Cs) => new()
    {
        DatabaseKind = DatabaseKind.SqlServer, SqlServerConnectionString = cs, ArchiveDirectory = Path.Combine(Dir, "ablage"),
    };

    // ------------------------------------------------------------------ Unverändert

    [Fact]
    public async Task Unchanged_Sqlite_GivesEqualSettings_WithoutCheck()
    {
        var vm = Dialog(Services.Settings);
        Assert.True(vm.IsSqlite);
        Assert.True(await vm.AcceptAsync());
        Assert.Equal(Services.Settings, vm.Result);
        Assert.Empty(_checked);
        Assert.Empty(Ui.Messages);
    }

    [Theory]
    [InlineData(Cs)]
    [InlineData("Server=sql01;Database=Buchhaltung;Integrated Security=True;Connect Timeout=60")] // nicht abbildbar
    public async Task Unchanged_SqlServer_KeepsConnectionStringByteForByte(string cs)
    {
        var current = SqlServer(cs);
        var vm = Dialog(current);
        Assert.True(vm.IsSqlServer);
        Assert.True(await vm.AcceptAsync());
        Assert.Equal(current, vm.Result);
        Assert.Equal([cs], _checked); // geprüft wird trotzdem
    }

    [Fact]
    public void NotRepresentableConnection_ShowsHint()
    {
        Assert.Equal("", Dialog(SqlServer()).ConnectionHint);
        Assert.Contains("weitere Angaben", Dialog(SqlServer("Server=sql01;Database=B;User ID=sa;Password=x")).ConnectionHint);
        Assert.Contains("ungültig", Dialog(SqlServer("Unsinn")).ConnectionHint);
    }

    // ------------------------------------------------------------------ Felder

    [Fact]
    public void Fields_ShowParsedConnection_DefaultEncryptionUnverified()
    {
        var vm = Dialog(SqlServer("Server=sql01;Database=Buchhaltung;Integrated Security=True;Encrypt=False"));
        Assert.Equal(("sql01", "Buchhaltung", SqlServerEncryption.None), (vm.Server, vm.DatabaseName, vm.Encryption.Value));
        Assert.Equal(SqlServerEncryption.Unverified, Dialog(Services.Settings).Encryption.Value);
        Assert.Equal(3, vm.EncryptionOptions.Count);
    }

    [Fact]
    public async Task ChangedFields_BuildConnection_KeepingOtherSettings()
    {
        var vm = Dialog(SqlServer("Server=sql01;Database=Alt;Integrated Security=True;Connect Timeout=60"));
        vm.DatabaseName = " Neu ";
        vm.Encryption = vm.EncryptionOptions.Single(o => o.Value == SqlServerEncryption.Verified);
        Assert.True(await vm.AcceptAsync());
        var b = new SqlConnectionStringBuilder(vm.Result.SqlServerConnectionString);
        Assert.Equal(("sql01", "Neu", 60, false), (b.DataSource, b.InitialCatalog, b.ConnectTimeout, b.TrustServerCertificate));
    }

    [Fact]
    public async Task SqlServer_NeedsServerAndDatabase_ArchiveIsOptional()
    {
        var vm = Dialog(new AppSettings { DatabaseKind = DatabaseKind.SqlServer });
        Assert.False(await vm.AcceptAsync());
        Assert.Contains("Server", vm.ErrorText);
        vm.Server = "sql01";
        Assert.False(await vm.AcceptAsync());
        Assert.Contains("Datenbank", vm.ErrorText);
        vm.DatabaseName = "Buchhaltung";
        Assert.True(await vm.AcceptAsync()); // ohne Ablage (PDF-Ablage „nur Datenbank“)
        Assert.True(vm.Result.IsConfigured);
        Assert.Null(vm.Result.ArchiveDirectory);
        Assert.Equal(SqlServerEncryption.Unverified, vm.Result.SqlServer!.Encryption);
        Assert.Empty(Ui.Messages); // noch nicht eingerichtet → kein Wechselhinweis

        vm.ArchiveDirectory = Path.Combine(Dir, "ablage");
        Assert.True(await vm.AcceptAsync());
        Assert.Equal(Path.Combine(Dir, "ablage"), vm.Result.ArchiveDirectory);
    }

    [Fact]
    public async Task UnwritableArchive_IsRejected()
    {
        var vm = new SettingsViewModel(SqlServer(), Ui, _ => _checkResult) { FolderProblem = _ => "Zugriff verweigert" };
        Assert.False(await vm.AcceptAsync());
        Assert.Contains("Zugriff verweigert", vm.ErrorText);
    }

    // ------------------------------------------------------------------ Verbindungstest

    [Fact]
    public async Task TestConnection_ReportsResult()
    {
        var vm = Dialog(SqlServer());
        await vm.TestConnectionCommand.ExecuteAsync(null);
        Assert.Equal("INFO: Verbindung funktioniert.", Assert.Single(Ui.Messages));

        _checkResult = ConnectionCheck.Fail("Server nicht erreichbar.");
        await vm.TestConnectionCommand.ExecuteAsync(null);
        Assert.Contains("ERROR: Der Verbindungstest ist fehlgeschlagen", Ui.Messages[1]);
        Assert.Contains("Server nicht erreichbar.", Ui.Messages[1]);
    }

    [Fact]
    public async Task TestConnection_WithoutServer_DoesNotConnect()
    {
        var vm = Dialog(new AppSettings { DatabaseKind = DatabaseKind.SqlServer });
        await vm.TestConnectionCommand.ExecuteAsync(null);
        Assert.Empty(_checked);
        Assert.Contains("Server", vm.ErrorText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedCheckOnAccept_AsksToSaveAnyway(bool saveAnyway)
    {
        _checkResult = ConnectionCheck.Fail("Schema fehlt.");
        Ui.ConfirmAnswer = saveAnyway;
        var vm = Dialog(SqlServer());
        Assert.Equal(saveAnyway, await vm.AcceptAsync());
        Assert.Contains("Trotzdem speichern?", Assert.Single(Ui.Messages));
    }

    // ------------------------------------------------------------------ Wechsel der Datenbankart

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SwitchFromSqlite_WarnsThatDataIsNotTransferred(bool confirm)
    {
        Ui.ConfirmAnswer = confirm;
        var vm = Dialog(Services.Settings);
        vm.IsSqlServer = true;
        vm.Server = "sql01";
        vm.DatabaseName = "Buchhaltung";
        vm.ArchiveDirectory = Path.Combine(Dir, "ablage");
        Assert.Equal(confirm, await vm.AcceptAsync());
        Assert.Contains("nicht übernommen", Ui.Messages[0]);
        Assert.Equal(confirm ? 1 : 0, _checked.Count); // erst nach der Bestätigung geprüft
        if (confirm)
        {
            Assert.Equal(DatabaseKind.SqlServer, vm.Result.DatabaseKind);
            Assert.Equal(Services.Settings.DataDirectory, vm.Result.DataDirectory); // bleibt für einen Wechsel zurück
        }
    }

    [Fact]
    public async Task SwitchFromSqlServer_WarnsToo_AndNeedsDataFolder()
    {
        var vm = Dialog(SqlServer());
        vm.IsSqlite = true;
        Assert.False(await vm.AcceptAsync());
        Assert.Contains("Datenordner", vm.ErrorText);
        vm.DataDirectory = Path.Combine(Dir, "daten");
        Assert.True(await vm.AcceptAsync());
        Assert.Contains("SQLite", Assert.Single(Ui.Messages));
        Assert.Equal((DatabaseKind.Sqlite, Path.Combine(Dir, "daten")), (vm.Result.DatabaseKind, vm.Result.DataDirectory));
        Assert.Empty(_checked);
    }

    // ------------------------------------------------------------------ Statuszeile, Info-Fenster

    [Fact]
    public void StatusBar_And_About_ShowDatabase()
    {
        Assert.StartsWith("Daten: " + Dir, Main().Location);
        var about = new AboutViewModel(Services.Settings);
        Assert.False(about.IsSqlServer);
        Assert.Equal("Einzelplatz (SQLite)", about.DatabaseKind);

        var sql = new AboutViewModel(SqlServer());
        Assert.True(sql.IsSqlServer);
        Assert.Equal(("Mehrbenutzer (SQL Server)", "sql01 / Buchhaltung", "Verschlüsselt, ohne Zertifikatsprüfung"),
                     (sql.DatabaseKind, sql.SqlServer, sql.Encryption));
    }

    // ------------------------------------------------------------------ Meldungen

    [Fact]
    public void StartFailure_Messages()
    {
        var settings = SqlServer();
        Assert.Contains("ungültig", DatabaseMessages.SqlServerStartFailure(settings, new ArgumentException("Schlüssel unbekannt")));
        var schema = new IncompatibleDatabaseException("sql01/Buchhaltung", "Das Datenbankschema „ferdinand“ fehlt.");
        Assert.Equal(schema.Message, DatabaseMessages.SqlServerStartFailure(settings, schema));
        Assert.Contains("SQL Server sql01 / Buchhaltung", DatabaseMessages.SqlServerStartFailure(settings, new TimeoutException("x")));
        Assert.True(DatabaseMessages.IsSqlServerStartFailure(schema));
        Assert.False(DatabaseMessages.IsSqlServerStartFailure(new OutOfMemoryException()));
        Assert.Equal(["Erneut versuchen", "Einstellungen ändern", "Beenden"], DatabaseMessages.StartChoices);
    }

    [Fact]
    public void Unavailable_OnlyForConnectionFailures()
    {
        Assert.Null(DatabaseMessages.Unavailable(SqlServer(), new InvalidOperationException("Programmfehler")));
        Assert.Null(DatabaseMessages.Unavailable(SqlServer(), new IOException("Datei")));

        var unreachable = Assert.ThrowsAny<SqlException>(() =>
        {
            using var c = new SqlConnection(@"Data Source=(localdb)\ferdinand_keine_instanz;Integrated Security=True;Connect Timeout=3");
            c.Open();
        });
        var message = DatabaseMessages.Unavailable(SqlServer(), new InvalidOperationException("außen", unreachable));
        Assert.NotNull(message);
        Assert.Contains("(SQL Server sql01 / Buchhaltung) ist gerade nicht erreichbar", message);
        Assert.Contains("nicht ausgeführt", message);
    }
}
