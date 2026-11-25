using Dapper;
using Microsoft.Data.SqlClient;

namespace Ferdinand.Data.Tests;

/// <summary>
/// Verbindungsangaben als Felder (<see cref="SqlServerConnection"/>), Einordnung von Verbindungsfehlern und der
/// Verbindungstest des Einstellungsdialogs (<see cref="SqlServerErrors"/>).
/// </summary>
public sealed class SqlServerConnectionTests
{
    // ------------------------------------------------------------------ Zerlegen und Zusammensetzen

    [Theory]
    [InlineData(SqlServerEncryption.Verified)]
    [InlineData(SqlServerEncryption.Unverified)]
    [InlineData(SqlServerEncryption.None)]
    public void Fields_RoundTrip(SqlServerEncryption encryption)
    {
        var fields = new SqlServerConnection(@"sql01\SQLEXPRESS", "Buchhaltung", encryption);
        var cs = fields.ToConnectionString();
        Assert.Equal(fields, SqlServerConnection.Parse(cs, out var representable));
        Assert.True(representable);
        var b = new SqlConnectionStringBuilder(cs);
        Assert.True(b.IntegratedSecurity);
        Assert.Equal(encryption == SqlServerEncryption.None ? SqlConnectionEncryptOption.Optional : SqlConnectionEncryptOption.Mandatory, b.Encrypt);
        Assert.Equal(encryption == SqlServerEncryption.Unverified, b.TrustServerCertificate);
    }

    [Theory]
    [InlineData("Server=sql01;Database=Buchhaltung;Integrated Security=True", SqlServerEncryption.Verified)] // Standard: Mandatory
    [InlineData("Server=sql01;Database=Buchhaltung;Integrated Security=SSPI;Encrypt=True;TrustServerCertificate=True", SqlServerEncryption.Unverified)]
    [InlineData("Data Source=sql01;Initial Catalog=Buchhaltung;Integrated Security=True;Encrypt=False", SqlServerEncryption.None)]
    public void Parse_HandWritten_IsRepresentable(string cs, SqlServerEncryption expected)
    {
        var fields = SqlServerConnection.Parse(cs, out var representable);
        Assert.Equal(new SqlServerConnection("sql01", "Buchhaltung", expected), fields);
        Assert.True(representable);
    }

    [Theory]
    [InlineData("Server=sql01;Database=B;User ID=sa;Password=geheim")]               // SQL-Anmeldung
    [InlineData("Server=sql01;Database=B;Integrated Security=True;Connect Timeout=60")] // weitere Angabe
    [InlineData("Server=sql01;Database=B;Integrated Security=True;Encrypt=Strict")]     // TDS 8 (erst SQL Server 2022)
    public void Parse_WithMoreThanTheFields_IsNotRepresentable(string cs)
    {
        Assert.NotNull(SqlServerConnection.Parse(cs, out var representable));
        Assert.False(representable);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Unsinn")]
    [InlineData("Server=sql01;Gibtsnicht=1")]
    public void Parse_Invalid_ReturnsNull(string? cs) => Assert.Null(SqlServerConnection.Parse(cs, out _));

    [Fact]
    public void ToConnectionString_KeepsOtherSettings_ButForcesWindowsLogin()
    {
        var cs = new SqlServerConnection("neu", "Db2", SqlServerEncryption.Verified)
            .ToConnectionString("Server=alt;Database=Db1;User ID=sa;Password=x;Connect Timeout=60;TrustServerCertificate=True");
        var b = new SqlConnectionStringBuilder(cs);
        Assert.Equal(("neu", "Db2", 60, true), (b.DataSource, b.InitialCatalog, b.ConnectTimeout, b.IntegratedSecurity));
        Assert.Equal("", b.UserID);
        Assert.Equal("", b.Password);
        Assert.False(b.TrustServerCertificate);
    }

    // ------------------------------------------------------------------ Verbindungstest gegen LocalDB

    [Fact]
    public void Check_SetUpDatabase_Succeeds_AndWritesNothing()
    {
        using var db = LocalDb.CreateDatabase();
        var result = SqlServerErrors.Check(db.ConnectionString);
        Assert.True(result.Success, result.Message);
        Assert.Contains("funktioniert", result.Message);
        using var c = new SqlConnection(db.ConnectionString);
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM ferdinand.settings;")); // kein Datenstand eingetragen
    }

    [Fact]
    public void Check_WithoutSchema_AsksForSetupScript()
    {
        using var db = LocalDb.CreateDatabase(runSetupScript: false);
        var result = SqlServerErrors.Check(db.ConnectionString);
        Assert.False(result.Success);
        Assert.Contains("Einrichtungsskript", result.Message);
    }

    [Fact]
    public void Check_UnknownDatabase_NamesIt()
    {
        var result = SqlServerErrors.Check(LocalDb.ConnectionString("ferdinand_gibt_es_nicht"), TimeSpan.FromSeconds(30));
        Assert.False(result.Success);
        Assert.Contains("„ferdinand_gibt_es_nicht“", result.Message);
    }

    [Fact]
    public void Check_UnreachableServer_SaysSo()
    {
        var cs = new SqlServerConnection(@"(localdb)\ferdinand_keine_instanz", "B", SqlServerEncryption.None).ToConnectionString();
        var result = SqlServerErrors.Check(cs, TimeSpan.FromSeconds(3));
        Assert.False(result.Success);
        Assert.Contains("nicht erreichbar", result.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Server=;Database=B;Integrated Security=True")]
    [InlineData("Unsinn")]
    public void Check_IncompleteOrInvalid_FailsWithoutConnecting(string cs) => Assert.False(SqlServerErrors.Check(cs).Success);

    [Fact]
    public void Check_UserWithoutRole_NamesMissingRights()
    {
        using var db = LocalDb.CreateDatabase();
        db.RunScript("CREATE USER ferdinand_ohne_rolle WITHOUT LOGIN;\nGRANT SELECT ON SCHEMA::ferdinand TO ferdinand_ohne_rolle;");
        var user = new SqlServerDatabase(LocalDb.ConnectionString(db.Name, pooling: false))
        {
            SessionSetup = "EXECUTE AS USER = N'ferdinand_ohne_rolle';",
        };
        var result = SqlServerErrors.Check(user, db.Name);
        Assert.False(result.Success);
        Assert.Contains("INSERT, UPDATE, DELETE", result.Message);
        Assert.Contains("ferdinand_benutzer", result.Message);
    }

    [Fact]
    public void Check_DatabaseUsedByNewerProgram_AsksForUpdate()
    {
        using var db = LocalDb.CreateDatabase();
        DataLevel.Ensure(db.Db, DataLevel.Current + 1);
        var result = SqlServerErrors.Check(db.ConnectionString);
        Assert.False(result.Success);
        Assert.Contains("aktualisieren", result.Message);
    }

    // ------------------------------------------------------------------ Ausfall erkennen

    [Fact]
    public void IsUnavailable_RecognizesConnectionFailures_NotOtherErrors()
    {
        var unreachable = Assert.ThrowsAny<SqlException>(() =>
        {
            using var c = new SqlConnection(new SqlServerConnection(@"(localdb)\ferdinand_keine_instanz", "B", SqlServerEncryption.None)
                .ToConnectionString() + ";Connect Timeout=3");
            c.Open();
        });
        Assert.True(SqlServerErrors.IsUnavailable(unreachable));
        Assert.True(SqlServerErrors.IsUnavailable(new InvalidOperationException("außen", unreachable)));

        using var db = LocalDb.CreateDatabase();
        using var open = new SqlConnection(db.ConnectionString);
        open.Open();
        var syntax = Assert.Throws<SqlException>(() => open.Execute("SELEKT 1;"));
        Assert.False(SqlServerErrors.IsUnavailable(syntax));
        Assert.False(SqlServerErrors.IsUnavailable(new IOException("Datei")));
        Assert.False(SqlServerErrors.IsUnavailable(null));
    }
}
