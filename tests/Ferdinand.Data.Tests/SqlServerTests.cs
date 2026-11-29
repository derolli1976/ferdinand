using System.Text;
using Dapper;
using Ferdinand.Core.Model;
using Microsoft.Data.SqlClient;

namespace Ferdinand.Data.Tests;

/// <summary>
/// Besonderheiten von SQL Server: Einrichtungsskript und Struktur, Versionsprüfung, byteweise Sperr-Trigger,
/// PDF-Tabelle, Rechte der Programmrolle und Schreibsperre. Momentaufnahmen neu schreiben: Umgebungsvariable
/// <c>FERDINAND_UPDATE_SNAPSHOTS=1</c> setzen und die Tests einmal laufen lassen.
/// </summary>
public sealed class SqlServerTests
{
    private static readonly bool UpdateSnapshots = Environment.GetEnvironmentVariable("FERDINAND_UPDATE_SNAPSHOTS") == "1";

    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ferdinand.slnx"))) dir = dir.Parent;
        return Path.Combine([dir?.FullName ?? throw new DirectoryNotFoundException("Repo-Ordner nicht gefunden."), .. parts]);
    }

    private static void MatchesSnapshot(string actual, string path)
    {
        actual = actual.Replace("\r\n", "\n");
        if (UpdateSnapshots)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // .sql mit BOM, sonst liest sqlcmd die Umlaute als ANSI
            File.WriteAllText(path, actual, new UTF8Encoding(encoderShouldEmitUTF8Identifier: path.EndsWith(".sql", StringComparison.Ordinal)));
        }
        Assert.True(File.Exists(path), $"Momentaufnahme fehlt: {path}");
        Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n"), actual);
    }

    private static SenderCompany Sender() => new()
    {
        ShortName = "Firma", Address = new Address { Name = "Firma GmbH", Street = "Weg 1", Postcode = "12345", City = "Ort" },
        VatId = "DE999999999", Iban = "DE02120300000000202051",
    };

    private static Invoice Draft(long senderId, string number) => new()
    {
        SenderId = senderId, Number = number, InvoiceDate = new DateOnly(2026, 11, 24), ServiceDate = new DateOnly(2026, 11, 24),
        OrderNumber = null, FreeText = "Danke",
        Recipient = new Recipient { Address = new Address { Name = "Kunde AG", Street = "Weg 5", Postcode = "54321", City = "Stadt" } },
        Lines = [new() { Name = "Etiketten", Quantity = 1m, UnitKey = "TSD", UnitPrice = 11.90m }],
    };

    // ------------------------------------------------------------------ Skript und Struktur

    [Fact]
    public void SetupScript_MatchesCheckedInFile() =>
        MatchesSnapshot(SqlServerSchema.SetupScript(), RepoFile("installer", "sqlserver", "ferdinand-einrichtung.sql"));

    [Fact]
    public void Structure_MatchesSnapshot()
    {
        using var db = LocalDb.CreateDatabase();
        MatchesSnapshot(Dump(db.ConnectionString), RepoFile("tests", "Ferdinand.Data.Tests", $"sqlserver-schema-v{SqlServerSchema.Version}.txt"));
    }

    /// <summary>
    /// Pool-Datenbanken (<see cref="LocalDb.Rent"/>) werden nach jedem Test zurückgesetzt statt neu angelegt: danach
    /// müssen sie einer frischen gleichen – Struktur, leere Tabellen, Trigger an, Fremdschlüssel geprüft, Zähler neu.
    /// </summary>
    [Fact]
    public void PooledDatabase_AfterReset_EqualsFreshOne()
    {
        using var db = LocalDb.CreateDatabase();
        var invoices = new InvoiceRepository(db.Db);
        var senderId = new SenderRepository(db.Db).Insert(Sender());
        var id = invoices.CreateDraft(Draft(senderId, "RE-1"));
        invoices.MarkFinalized(id, Sender(), "RE-1.pdf", "hash", DateTimeOffset.Now, pdf: [1, 2, 3]);
        invoices.CreateCorrection(id, new DateOnly(2026, 11, 25)); // Verweis auf die Ursprungsrechnung
        new SettingsRepository(db.Db).Set("admin_pin", "hash");
        db.RunScript("UPDATE ferdinand.schema_info SET version = 99;");

        LocalDb.Reset(db.ConnectionString);

        MatchesSnapshot(Dump(db.ConnectionString), RepoFile("tests", "Ferdinand.Data.Tests", $"sqlserver-schema-v{SqlServerSchema.Version}.txt"));
        using var c = new SqlConnection(db.ConnectionString);
        Assert.Equal(0, c.ExecuteScalar<int>("""
            SELECT SUM(p.rows) FROM sys.partitions p JOIN sys.tables t ON t.object_id = p.object_id
            WHERE SCHEMA_NAME(t.schema_id) = 'ferdinand' AND t.name <> 'schema_info' AND p.index_id IN (0, 1);
            """));
        Assert.Equal([SqlServerSchema.Version], c.Query<int>("SELECT version FROM ferdinand.schema_info;"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.triggers WHERE is_disabled = 1;"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.foreign_keys WHERE is_disabled = 1 OR is_not_trusted = 1;"));
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.check_constraints WHERE is_disabled = 1 OR is_not_trusted = 1;"));

        // Zähler wie neu: die erste Firma bekommt wieder Id 1, Sperr-Trigger greift wieder
        Assert.Equal(1, new SenderRepository(db.Db).Insert(Sender()));
        var again = invoices.CreateDraft(Draft(1, "RE-1"));
        invoices.MarkFinalized(again, Sender(), "RE-1.pdf", "hash", DateTimeOffset.Now, pdf: [1]);
        Assert.Throws<SqlException>(() => db.RunScript($"UPDATE ferdinand.invoices SET free_text = N'x' WHERE id = {again};"));
    }

    [Fact]
    public void SetupScript_RunTwice_FailsWithoutChanges()
    {
        using var db = LocalDb.CreateDatabase();
        var ex = Assert.Throws<SqlException>(() => db.RunScript(SqlServerSchema.SetupScript()));
        Assert.Contains("existiert bereits", ex.Message);
        using var c = new SqlConnection(db.ConnectionString);
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM ferdinand.schema_info;"));
    }

    [Fact]
    public void SetupScript_LeavesOtherSchemasAlone()
    {
        using var db = LocalDb.CreateDatabase();
        using var c = new SqlConnection(db.ConnectionString);
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.objects WHERE is_ms_shipped = 0 AND schema_id <> SCHEMA_ID('ferdinand');"));
    }

    // ------------------------------------------------------------------ Update 1 → 2 (Bearbeitungsprotokoll)

    [Fact]
    public void UpdateScriptV2_MatchesCheckedInFile() =>
        MatchesSnapshot(SqlServerSchema.UpdateScriptV2(), RepoFile("installer", "sqlserver", "ferdinand-update-v2.sql"));

    /// <summary>Datenbank wie von FERDInAND 0.6.x eingerichtet (eingefrorenes Einrichtungsskript der Schemaversion 1).</summary>
    private static LocalDb.TestDatabase Version1Database()
    {
        var db = LocalDb.CreateDatabase(runSetupScript: false);
        db.RunScript(File.ReadAllText(RepoFile("tests", "Ferdinand.Data.Tests", "ferdinand-einrichtung-v1.sql")));
        return db;
    }

    [Fact]
    public void UpdateScriptV2_TurnsVersion1_IntoExactlyANewVersion2Database_KeepingData()
    {
        using var db = Version1Database();
        Assert.Equal(File.ReadAllText(RepoFile("tests", "Ferdinand.Data.Tests", "sqlserver-schema-v1.txt")).Replace("\r\n", "\n"),
                     Dump(db.ConnectionString));
        // Bestand aus 0.6.x (direkt per SQL: das Programm kennt nur noch Schema 2)
        db.RunScript("""
            INSERT INTO ferdinand.senders (short_name, data, updated_at) VALUES (N'F', N'{}', N'2026-11-20T10:00:00.0000000+01:00');
            INSERT INTO ferdinand.settings ("key", value) VALUES (N'admin_pin', N'prüfwert');
            """);
        Assert.Contains("Update-Skript", Assert.Throws<IncompatibleDatabaseException>(db.Db.EnsureCreated).Message);

        db.RunScript(SqlServerSchema.UpdateScriptV2());

        // genau die Struktur, die das eingefrorene Einrichtungsskript der Version 2 (0.7.x) anlegt
        MatchesSnapshot(Dump(db.ConnectionString), RepoFile("tests", "Ferdinand.Data.Tests", "sqlserver-schema-v2.txt"));
        using (var c = new SqlConnection(db.ConnectionString))
        {
            Assert.Equal([2], c.Query<int>("SELECT version FROM ferdinand.schema_info;"));
            Assert.Equal("prüfwert", c.ExecuteScalar<string>("SELECT value FROM ferdinand.settings WHERE \"key\" = N'admin_pin';"));
            Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM ferdinand.senders;"));
        }

        // weiter auf 7 und 8: 0.6.x → aktuell mit allen Skripten nacheinander
        db.RunScript(SqlServerSchema.UpdateScriptV7());
        db.RunScript(SqlServerSchema.UpdateScriptV8());
        db.Db.EnsureCreated();
        MatchesSnapshot(Dump(db.ConnectionString), RepoFile("tests", "Ferdinand.Data.Tests", $"sqlserver-schema-v{SqlServerSchema.Version}.txt"));
    }

    [Fact]
    public void UpdateScriptV2_OnOtherVersion_ChangesNothing()
    {
        using var db = LocalDb.CreateDatabase(); // schon aktuelle Version
        var before = Dump(db.ConnectionString);
        var ex = Assert.Throws<SqlException>(() => db.RunScript(SqlServerSchema.UpdateScriptV2()));
        Assert.Contains("nicht auf Schemaversion 1", ex.Message);
        Assert.Equal(before, Dump(db.ConnectionString));
    }

    // ------------------------------------------------------------------ Auswertungssichten (ab Schema 7)

    [Fact]
    public void ReportViews_ShowInvoiceData_WithRealTypes_AndTotalsLikeThePdf()
    {
        using var db = LocalDb.Rent();
        var senderId = new SenderRepository(db.Db).Insert(Sender() with { PriceMode = PriceMode.Net });
        var recipients = new RecipientRepository(db.Db);
        var recipientId = recipients.Insert(new Recipient
        {
            CustomerNumber = "10001", VatId = "DE123456789", DefaultContact = "Frau B",
            Address = new Address { Name = "Kunde AG", Street = "Weg 5", Postcode = "54321", City = "Stadt" },
        });
        var invoices = new InvoiceRepository(db.Db);
        var draft = Draft(senderId, "RE-1") with
        {
            RecipientId = recipientId, Recipient = recipients.Get(recipientId)!, DueDate = new DateOnly(2026, 12, 8),
            OrderNumber = "BEST-1", DeliveryAddress = new Address { Name = "Lager Süd", Street = "Hof 1", Postcode = "11111", City = "Woanders" },
            Lines =
            [
                new() { Name = "Etiketten", Description = "50x30", Quantity = 25m, UnitKey = "TSD", UnitPrice = 12.50m },
                new() { Name = "Fachbuch", Quantity = 3m, UnitKey = "STK", UnitPrice = 24.99m, TaxRate = 7m },
            ],
        };
        var id = invoices.CreateDraft(draft);
        var finalizedAt = new DateTimeOffset(2026, 11, 26, 10, 30, 0, TimeSpan.FromHours(1));
        invoices.MarkFinalized(id, Sender(), "RE-1.pdf", "hash", finalizedAt);
        invoices.CreateDraft(Draft(senderId, "RE-2"));                 // Entwurf: ohne Summen

        var calc = Core.Calculation.InvoiceCalculator.Calculate(invoices.Get(id)!);
        using var c = new SqlConnection(db.ConnectionString);
        var r = c.QuerySingle("SELECT * FROM ferdinand.v_rechnungen WHERE id = @id;", new { id });
        Assert.Equal(("Finalisiert", "Rechnung", "RE-1", "Firma", "Firma GmbH"),
                     ((string)r.status, (string)r.art, (string)r.rechnungsnummer, (string)r.firma_kurzname, (string)r.firma_name));
        Assert.Equal(new DateTime(2026, 11, 24), (DateTime)r.rechnungsdatum);
        Assert.Equal(new DateTime(2026, 12, 8), (DateTime)r.faellig_am);
        Assert.Equal(("10001", "Kunde AG", "54321", "DE123456789"),
                     ((string)r.kundennummer, (string)r.empfaenger_name, (string)r.empfaenger_plz, (string)r.empfaenger_ust_idnr));
        Assert.Equal(("Lager Süd", "BEST-1", "Danke", "brutto"),
                     ((string)r.lieferadresse_name, (string)r.bestellnummer, (string)r.freitext, (string)r.preisart));
        Assert.Equal((calc.GrossTotal, calc.NetTotal, calc.TaxTotal), ((decimal)r.betrag_brutto, (decimal)r.betrag_netto, (decimal)r.betrag_ust));
        Assert.Equal(finalizedAt, (DateTimeOffset)r.finalisiert_am);
        Assert.IsType<DateTimeOffset>(r.erstellt_am);

        var draftRow = c.QuerySingle("SELECT status, betrag_netto FROM ferdinand.v_rechnungen WHERE rechnungsnummer = 'RE-2';");
        Assert.Equal("Entwurf", (string)draftRow.status);
        Assert.Null(draftRow.betrag_netto);

        var sums = c.Query("SELECT * FROM ferdinand.v_rechnungssummen WHERE rechnung_id = @id ORDER BY steuersatz;", new { id }).ToList();
        Assert.Equal(calc.TaxBreakdowns.OrderBy(t => t.Rate).Select(t => (t.Rate, t.Net, t.Tax, t.Gross)),
                     sums.Select(s => ((decimal)s.steuersatz, (decimal)s.netto, (decimal)s.ust, (decimal)s.brutto)));

        var lines = c.Query("SELECT * FROM ferdinand.v_positionen WHERE rechnung_id = @id ORDER BY position;", new { id }).ToList();
        Assert.Equal(("Etiketten", "50x30", 25m, "Tsd. Stk", "TSD", 12.50m, 19m),
                     ((string)lines[0].bezeichnung, (string)lines[0].beschreibung, (decimal)lines[0].menge, (string)lines[0].einheit,
                      (string)lines[0].einheit_code, (decimal)lines[0].einzelpreis, (decimal)lines[0].steuersatz));

        var e = c.QuerySingle("SELECT * FROM ferdinand.v_empfaenger WHERE id = @recipientId;", new { recipientId });
        Assert.Equal(("10001", "Kunde AG", "Weg 5", "Frau B"), ((string)e.kundennummer, (string)e.name, (string)e.strasse, (string)e.ansprechpartner));
        var s = c.QuerySingle("SELECT * FROM ferdinand.v_absendefirmen WHERE id = @senderId;", new { senderId });
        Assert.Equal(("Firma", "Firma GmbH", "DE02120300000000202051", "netto"), ((string)s.kurzname, (string)s.name, (string)s.iban, (string)s.preisart));
        Assert.IsType<DateTimeOffset>(s.geaendert_am);
    }

    [Fact]
    public void ReportRole_ReadsViews_ButNotTables()
    {
        using var db = LocalDb.CreateDatabase();
        db.RunScript($"CREATE USER ferdinand_test_report WITHOUT LOGIN;\nALTER ROLE {SqlServerSchema.ReportRole} ADD MEMBER ferdinand_test_report;");
        using var c = new SqlConnection(LocalDb.ConnectionString(db.Name, pooling: false));
        c.Open();
        c.Execute("EXECUTE AS USER = N'ferdinand_test_report';");
        foreach (var view in SqlServerSchema.Views)
            c.ExecuteScalar<int>($"SELECT COUNT(*) FROM ferdinand.{view};");
        Assert.Contains("denied", Assert.Throws<SqlException>(() => c.ExecuteScalar<int>("SELECT COUNT(*) FROM ferdinand.invoices;")).Message);
        Assert.Contains("denied", Assert.Throws<SqlException>(() => c.Execute("DELETE FROM ferdinand.user_settings;")).Message);
    }

    // ------------------------------------------------------------------ Update 2 → 7 (Einstellungen je Benutzer)

    [Fact]
    public void UpdateScriptV7_MatchesCheckedInFile() =>
        MatchesSnapshot(SqlServerSchema.UpdateScriptV7(), RepoFile("installer", "sqlserver", "ferdinand-update-v7.sql"));

    /// <summary>Datenbank wie von FERDInAND 0.7.x eingerichtet (eingefrorenes Einrichtungsskript der Schemaversion 2).</summary>
    private static LocalDb.TestDatabase Version2Database()
    {
        var db = LocalDb.CreateDatabase(runSetupScript: false);
        db.RunScript(File.ReadAllText(RepoFile("tests", "Ferdinand.Data.Tests", "ferdinand-einrichtung-v2.sql")));
        return db;
    }

    [Fact]
    public void UpdateScriptV7_TurnsVersion2_IntoExactlyAVersion7Database_KeepingData()
    {
        Assert.Equal(SqliteSchema.Version, SqlServerSchema.Version); // gemeinsame Zählung ab 7
        using var db = Version2Database();
        Assert.Equal(File.ReadAllText(RepoFile("tests", "Ferdinand.Data.Tests", "sqlserver-schema-v2.txt")).Replace("\r\n", "\n"),
                     Dump(db.ConnectionString));
        db.RunScript("""
            INSERT INTO ferdinand.senders (short_name, data, updated_at) VALUES (N'F', N'{}', N'2026-11-20T10:00:00.0000000+01:00');
            INSERT INTO ferdinand.audit_log (entity, entity_id, label, action) VALUES (N'sender', 1, N'F', N'created');
            """);
        Assert.Contains("Update-Skript", Assert.Throws<IncompatibleDatabaseException>(db.Db.EnsureCreated).Message);

        db.RunScript(SqlServerSchema.UpdateScriptV7());

        // genau die Struktur, die das eingefrorene Einrichtungsskript der Version 7 (0.8.x) anlegt
        Assert.Equal(File.ReadAllText(RepoFile("tests", "Ferdinand.Data.Tests", "sqlserver-schema-v7.txt")).Replace("\r\n", "\n"),
                     Dump(db.ConnectionString));
        using var c = new SqlConnection(db.ConnectionString);
        Assert.Equal([7], c.Query<int>("SELECT version FROM ferdinand.schema_info;"));
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM ferdinand.senders;"));
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM ferdinand.audit_log;"));
    }

    [Fact]
    public void UpdateScriptV7_OnOtherVersion_ChangesNothing()
    {
        using var db = LocalDb.CreateDatabase(); // schon aktuelle Version
        var before = Dump(db.ConnectionString);
        var ex = Assert.Throws<SqlException>(() => db.RunScript(SqlServerSchema.UpdateScriptV7()));
        Assert.Contains("nicht auf Schemaversion 2", ex.Message);
        Assert.Equal(before, Dump(db.ConnectionString));
    }

    // ------------------------------------------------------------------ Update 7 → 8 (Angebote, Prüfung, Auftragsnummer)

    [Fact]
    public void UpdateScriptV8_MatchesCheckedInFile() =>
        MatchesSnapshot(SqlServerSchema.UpdateScriptV8(), RepoFile("installer", "sqlserver", "ferdinand-update-v8.sql"));

    /// <summary>Datenbank wie von FERDInAND 0.8.x eingerichtet (eingefrorenes Einrichtungsskript der Schemaversion 7).</summary>
    private static LocalDb.TestDatabase Version7Database()
    {
        var db = LocalDb.CreateDatabase(runSetupScript: false);
        db.RunScript(File.ReadAllText(RepoFile("tests", "Ferdinand.Data.Tests", "ferdinand-einrichtung-v7.sql")));
        return db;
    }

    [Fact]
    public void UpdateScriptV8_TurnsVersion7_IntoExactlyANewVersion8Database_KeepingData()
    {
        Assert.Equal(8, SqlServerSchema.Version);
        Assert.Equal(SqliteSchema.Version, SqlServerSchema.Version);
        using var db = Version7Database();
        Assert.Equal(File.ReadAllText(RepoFile("tests", "Ferdinand.Data.Tests", "sqlserver-schema-v7.txt")).Replace("\r\n", "\n"),
                     Dump(db.ConnectionString));
        // Bestand aus 0.8.x: eine finalisierte Rechnung mit Summen
        db.RunScript("""
            INSERT INTO ferdinand.senders (short_name, data, updated_at) VALUES (N'F', N'{}', N'2026-11-20T10:00:00.0000000+01:00');
            INSERT INTO ferdinand.invoices (status, kind, sender_id, sender_snapshot, recipient, number, invoice_date, gross_total,
                                            created_at, finalized_at, pdf_sha256)
            VALUES ('Finalized', 'Invoice', 1, N'{}', N'{}', N'RE-1', N'2026-11-20', N'119', N'2026-11-20T10:00:00+01:00',
                    N'2026-11-20T10:00:00+01:00', N'abc');
            INSERT INTO ferdinand.invoice_totals VALUES (1, N'S', N'19', N'100', N'19', N'119');
            """);
        Assert.Contains("Update-Skript", Assert.Throws<IncompatibleDatabaseException>(db.Db.EnsureCreated).Message);

        db.RunScript(SqlServerSchema.UpdateScriptV8());

        db.Db.EnsureCreated();
        MatchesSnapshot(Dump(db.ConnectionString), RepoFile("tests", "Ferdinand.Data.Tests", $"sqlserver-schema-v{SqlServerSchema.Version}.txt"));
        using var c = new SqlConnection(db.ConnectionString);
        Assert.Equal([8], c.Query<int>("SELECT version FROM ferdinand.schema_info;"));
        Assert.Equal("Invoice", c.ExecuteScalar<string>("SELECT document_type FROM ferdinand.invoices WHERE id = 1;"));
        Assert.Equal("RE-1", c.ExecuteScalar<string>("SELECT rechnungsnummer FROM ferdinand.v_rechnungen;"));
        Assert.Equal(19m, c.ExecuteScalar<decimal>("SELECT betrag_ust FROM ferdinand.v_rechnungen;"));
        // weiterhin gesperrt
        Assert.Throws<SqlException>(() => db.RunScript("UPDATE ferdinand.invoices SET free_text = N'x' WHERE id = 1;"));
    }

    [Fact]
    public void UpdateScriptV8_RegrantsReportRole()
    {
        using var db = Version7Database();
        db.RunScript(SqlServerSchema.UpdateScriptV8());
        db.RunScript($"CREATE USER ferdinand_test_report WITHOUT LOGIN;\nALTER ROLE {SqlServerSchema.ReportRole} ADD MEMBER ferdinand_test_report;");
        using var c = new SqlConnection(LocalDb.ConnectionString(db.Name, pooling: false));
        c.Open();
        c.Execute("EXECUTE AS USER = N'ferdinand_test_report';");
        foreach (var view in SqlServerSchema.Views)
            c.ExecuteScalar<int>($"SELECT COUNT(*) FROM ferdinand.{view};");
    }

    [Fact]
    public void UpdateScriptV8_OnOtherVersion_ChangesNothing()
    {
        using var db = LocalDb.CreateDatabase(); // schon aktuelle Version
        var before = Dump(db.ConnectionString);
        var ex = Assert.Throws<SqlException>(() => db.RunScript(SqlServerSchema.UpdateScriptV8()));
        Assert.Contains("nicht auf Schemaversion 7", ex.Message);
        Assert.Equal(before, Dump(db.ConnectionString));
    }

    /// <summary>
    /// <c>sqlcmd</c> ohne <c>-b</c> und Management Studio machen nach einem Fehler mit dem nächsten Batch weiter. Ohne
    /// Wächter liefen die Batches nach der zurückgenommenen Transaktion einzeln – der Sperr-Trigger wäre entfernt.
    /// </summary>
    [Theory]
    [InlineData("CREATE TABLE ferdinand.ck_invoices_document_type (x int);")] // erster Schritt scheitert (Name einer neuen Regel belegt)
    [InlineData("CREATE TABLE ferdinand.ck_invoices_offer_kind (x int);")]    // zweiter Schritt scheitert: die neuen Spalten sind schon angelegt
    public void UpdateScriptV8_FailingStep_RunLikeSqlcmd_ChangesNothing(string obstacle)
    {
        using var db = Version7Database();
        db.RunScript("""
            INSERT INTO ferdinand.senders (short_name, data, updated_at) VALUES (N'F', N'{}', N'2026-11-20T10:00:00.0000000+01:00');
            INSERT INTO ferdinand.invoices (status, kind, sender_id, sender_snapshot, recipient, number, invoice_date, gross_total,
                                            created_at, finalized_at, pdf_sha256)
            VALUES ('Finalized', 'Invoice', 1, N'{}', N'{}', N'RE-1', N'2026-11-20', N'119', N'2026-11-20T10:00:00+01:00',
                    N'2026-11-20T10:00:00+01:00', N'abc');
            """);
        db.RunScript(obstacle);
        var before = Dump(db.ConnectionString);

        var errors = db.RunScriptContinuing(SqlServerSchema.UpdateScriptV8());

        Assert.Contains(errors, e => e.Contains("vollständig zurückgenommen", StringComparison.Ordinal));
        Assert.Equal(before, Dump(db.ConnectionString));
        // weiterhin gesperrt
        Assert.Throws<SqlException>(() => db.RunScript("UPDATE ferdinand.invoices SET free_text = N'x' WHERE id = 1;"));
    }

    [Fact]
    public void UpdateScriptV8_OnOtherVersion_RunLikeSqlcmd_ChangesNothing()
    {
        using var db = LocalDb.CreateDatabase(); // schon aktuelle Version
        var before = Dump(db.ConnectionString);
        var errors = db.RunScriptContinuing(SqlServerSchema.UpdateScriptV8());
        Assert.Contains("nicht auf Schemaversion 7", Assert.Single(errors));
        Assert.Equal(before, Dump(db.ConnectionString));
    }

    [Fact]
    public void UserSettings_ProgramUser_SeesOnlyOwnRows_UserSetByServer()
    {
        var (db, user) = WithProgramUser();
        using (db)
        {
            db.RunScript("INSERT INTO ferdinand.user_settings (user_name, \"key\", value) VALUES (N'DOMAENE\\andere', N'k', N'fremd');");
            user.Actor = new AuditActor(@"DOMAENE\andere", "X"); // wird bei SQL Server nicht verwendet
            var settings = new UserSettingsRepository(user);
            Assert.Null(settings.Get("k"));
            settings.Set("k", "eigen");
            settings.Set("k", "eigen2");
            Assert.Equal("eigen2", settings.Get("k"));

            using var c = new SqlConnection(db.ConnectionString);
            Assert.Equal(["DOMAENE\\andere:fremd", "ferdinand_test_user:eigen2"],
                c.Query<string>("SELECT CONCAT(user_name COLLATE DATABASE_DEFAULT, ':', value COLLATE DATABASE_DEFAULT) FROM ferdinand.user_settings;")
                 .Select(s => s.Replace(OriginalLogin(c), "ferdinand_test_user", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
            settings.Set("k", null);
            Assert.Null(settings.Get("k"));
            Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM ferdinand.user_settings;"));
        }
    }

    private static string OriginalLogin(SqlConnection c) => c.ExecuteScalar<string>("SELECT ORIGINAL_LOGIN();")!;

    // ------------------------------------------------------------------ Bearbeitungsprotokoll

    /// <summary>Datenbank mit einem Programmbenutzer ohne Login (Rolle ferdinand_benutzer), Zugriff per EXECUTE AS.</summary>
    private static (LocalDb.TestDatabase Db, SqlServerDatabase User) WithProgramUser()
    {
        var db = LocalDb.CreateDatabase();
        db.RunScript("CREATE USER ferdinand_test_user WITHOUT LOGIN;\nALTER ROLE ferdinand_benutzer ADD MEMBER ferdinand_test_user;");
        var user = new SqlServerDatabase(LocalDb.ConnectionString(db.Name, pooling: false))
        {
            SessionSetup = "EXECUTE AS USER = N'ferdinand_test_user';",
        };
        return (db, user);
    }

    [Fact]
    public void AuditLog_ServerSetsTimeUserAndMachine_RoleCanOnlyAppend()
    {
        var (db, user) = WithProgramUser();
        using var _ = db;
        using var c = user.Open();
        var login = c.ExecuteScalar<string>("SELECT ORIGINAL_LOGIN();");
        c.Execute("INSERT INTO ferdinand.audit_log (entity, entity_id, label, action) VALUES (N'invoice', 1, N'RE-1', N'created');");

        var row = c.QuerySingle("SELECT at, user_name, machine FROM ferdinand.audit_log;");
        Assert.Equal(login, (string)row.user_name);                       // der echte Login, nicht der EXECUTE-AS-Benutzer
        Assert.False(string.IsNullOrEmpty((string)row.machine));
        var at = DateTimeOffset.Parse((string)row.at, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(at, DateTimeOffset.Now.AddMinutes(-5), DateTimeOffset.Now.AddMinutes(5));

        // anderer Benutzer vorgetäuscht: abgelehnt
        Assert.Equal(SqlServerSchema.AuditLockedErrorNumber, Assert.Throws<SqlException>(() => c.Execute(
            "INSERT INTO ferdinand.audit_log (user_name, entity, action) VALUES (N'DOMAENE\\jemand', N'invoice', N'created');")).Number);
        // ändern und löschen: schon die Rolle darf es nicht (DENY), als Besitzer greift der Sperr-Trigger
        const int PermissionDenied = 229;
        Assert.Equal(PermissionDenied, Assert.Throws<SqlException>(() => c.Execute("UPDATE ferdinand.audit_log SET label = N'x';")).Number);
        Assert.Equal(PermissionDenied, Assert.Throws<SqlException>(() => c.Execute("DELETE FROM ferdinand.audit_log;")).Number);
        Assert.Equal(SqlServerSchema.AuditLockedErrorNumber, Assert.Throws<SqlException>(() => db.RunScript("UPDATE ferdinand.audit_log SET label = N'x';")).Number);
        Assert.Equal(SqlServerSchema.AuditLockedErrorNumber, Assert.Throws<SqlException>(() => db.RunScript("DELETE FROM ferdinand.audit_log;")).Number);
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM ferdinand.audit_log;"));
    }

    /// <summary>Struktur des Schemas als Text: Spalten mit Typ und Sortierfolge, Indizes, Schlüssel, Prüfungen, Trigger, Rechte.</summary>
    private static string Dump(string connectionString)
    {
        using var c = new SqlConnection(connectionString);
        var lines = new List<string> { $"version={c.ExecuteScalar<int>("SELECT version FROM ferdinand.schema_info;")}" };
        foreach (var table in c.Query<string>("SELECT name FROM sys.tables WHERE schema_id = SCHEMA_ID('ferdinand') ORDER BY name;").ToList())
        {
            lines.Add("TABLE " + table);
            var id = new { table = "ferdinand." + table };
            lines.AddRange(c.Query<string>("""
                SELECT CONCAT('  col ', c.name COLLATE DATABASE_DEFAULT, '|', t.name COLLATE DATABASE_DEFAULT, '(', c.max_length, ')|',
                              IIF(c.is_nullable = 1, 'null', 'not null'), '|', c.collation_name COLLATE DATABASE_DEFAULT, '|',
                              IIF(c.is_identity = 1, 'identity', ''), '|', d.definition COLLATE DATABASE_DEFAULT)
                FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id
                LEFT JOIN sys.default_constraints d ON d.object_id = c.default_object_id
                WHERE c.object_id = OBJECT_ID(@table) ORDER BY c.column_id;
                """, id));
            lines.AddRange(c.Query<string>("""
                SELECT CONCAT('  index ', i.name COLLATE DATABASE_DEFAULT, '|', IIF(i.is_unique = 1, 'unique', ''), '|',
                              STRING_AGG(col.name COLLATE DATABASE_DEFAULT, ',') WITHIN GROUP (ORDER BY ic.key_ordinal), '|',
                              i.filter_definition COLLATE DATABASE_DEFAULT)
                FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                JOIN sys.columns col ON col.object_id = ic.object_id AND col.column_id = ic.column_id
                WHERE i.object_id = OBJECT_ID(@table)
                GROUP BY i.name, i.is_unique, i.filter_definition ORDER BY i.name;
                """, id));
            lines.AddRange(c.Query<string>("""
                SELECT CONCAT('  fk ', f.name COLLATE DATABASE_DEFAULT, '|', OBJECT_NAME(f.referenced_object_id), '|',
                              f.delete_referential_action_desc COLLATE DATABASE_DEFAULT)
                FROM sys.foreign_keys f WHERE f.parent_object_id = OBJECT_ID(@table) ORDER BY f.name;
                """, id));
            lines.AddRange(c.Query<string>("""
                SELECT CONCAT('  check ', name COLLATE DATABASE_DEFAULT, '|', definition COLLATE DATABASE_DEFAULT) FROM sys.check_constraints
                WHERE parent_object_id = OBJECT_ID(@table) ORDER BY name;
                """, id));
            foreach (var trigger in c.Query<(string Name, string Definition)>("""
                SELECT name, OBJECT_DEFINITION(object_id) FROM sys.triggers WHERE parent_id = OBJECT_ID(@table) ORDER BY name;
                """, id))
            {
                lines.Add("  trigger " + trigger.Name);
                lines.AddRange(trigger.Definition.Replace("\r\n", "\n").Split('\n').Select(l => "    " + l.TrimEnd()));
            }
        }
        foreach (var view in c.Query<(string Name, string Definition)>("""
            SELECT name, OBJECT_DEFINITION(object_id) FROM sys.views WHERE schema_id = SCHEMA_ID('ferdinand') ORDER BY name;
            """))
        {
            lines.Add("VIEW " + view.Name);
            lines.AddRange(view.Definition.Replace("\r\n", "\n").Split('\n').Select(l => "    " + l.TrimEnd()));
        }
        lines.AddRange(c.Query<string>("""
            SELECT x.line FROM (
                SELECT CONCAT(LOWER(p.state_desc COLLATE DATABASE_DEFAULT), ' ', p.permission_name COLLATE DATABASE_DEFAULT, ' ON ',
                              IIF(p.class = 3, CONCAT('SCHEMA::', SCHEMA_NAME(p.major_id)),
                                  CONCAT('OBJECT::', OBJECT_SCHEMA_NAME(p.major_id), '.', OBJECT_NAME(p.major_id))),
                              ' TO ', r.name COLLATE DATABASE_DEFAULT) AS line
                FROM sys.database_permissions p JOIN sys.database_principals r ON r.principal_id = p.grantee_principal_id
                WHERE r.name IN ('ferdinand_benutzer', 'ferdinand_auswertung')) x
            ORDER BY x.line;
            """));
        return string.Join("\n", lines) + "\n";
    }

    // ------------------------------------------------------------------ Versionsprüfung

    [Fact]
    public void EnsureCreated_WithoutSchema_AsksForSetupScript()
    {
        using var db = LocalDb.CreateDatabase(runSetupScript: false);
        var ex = Assert.Throws<IncompatibleDatabaseException>(db.Db.EnsureCreated);
        Assert.Contains("Einrichtungsskript", ex.Message);
        Assert.Contains(db.Name, ex.Location);
    }

    [Theory]
    [InlineData(SqlServerSchema.Version + 1, "neueren Programmversion")]
    [InlineData(SqlServerSchema.Version - 1, "Update-Skript")]
    public void EnsureCreated_OtherVersion_IsRejected(int version, string expected)
    {
        using var db = LocalDb.Rent();
        db.RunScript($"UPDATE ferdinand.schema_info SET version = {version};");
        Assert.Contains(expected, Assert.Throws<IncompatibleDatabaseException>(db.Db.EnsureCreated).Message);
    }

    // ------------------------------------------------------------------ Sperr-Trigger byteweise

    [Theory]
    [InlineData("UPDATE ferdinand.invoices SET free_text = N'DANKE' WHERE id = @id")]            // nur Groß-/Kleinschreibung
    [InlineData("UPDATE ferdinand.invoices SET free_text = N'Danke ' WHERE id = @id")]           // Leerzeichen am Ende
    [InlineData("UPDATE ferdinand.invoices SET number = N'RE-1 ' WHERE id = @id")]
    [InlineData("UPDATE ferdinand.invoices SET order_number = N'X' WHERE id = @id")]              // NULL → Wert
    [InlineData("UPDATE ferdinand.invoices SET free_text = NULL WHERE id = @id")]                 // Wert → NULL
    [InlineData("UPDATE ferdinand.invoices SET status = 'Sent', sent_at = N'2026-11-25T10:00:00.0000000+01:00', free_text = N'danke' WHERE id = @id")]
    [InlineData("UPDATE ferdinand.invoice_lines SET name = N'ETIKETTEN' WHERE invoice_id = @id")]
    public void LockTrigger_RejectsEvenTinyChanges(string sql)
    {
        using var db = LocalDb.Rent();
        var invoices = new InvoiceRepository(db.Db);
        var id = invoices.CreateDraft(Draft(new SenderRepository(db.Db).Insert(Sender()), "RE-1"));
        invoices.MarkFinalized(id, Sender(), "RE-1.pdf", "hash", DateTimeOffset.Now);

        using var c = db.Db.Open();
        var ex = Assert.Throws<SqlException>(() => c.Execute(sql, new { id }));
        Assert.Contains("invoice_locked", ex.Message);
        Assert.Equal("Danke", invoices.Get(id)!.FreeText);
    }

    // ------------------------------------------------------------------ PDF in der Datenbank

    [Fact]
    public void Pdf_IsStoredWithFinalize_AndNeverChanged()
    {
        using var db = LocalDb.Rent();
        var invoices = new InvoiceRepository(db.Db);
        var id = invoices.CreateDraft(Draft(new SenderRepository(db.Db).Insert(Sender()), "RE-1"));
        byte[] pdf = [0x25, 0x50, 0x44, 0x46, 1, 2, 3];
        invoices.MarkFinalized(id, Sender(), null, "hash", DateTimeOffset.Now, pdf: pdf);

        Assert.Equal(pdf, invoices.GetPdf(id));
        using var c = db.Db.Open();
        Assert.Contains("invoice_locked", Assert.Throws<SqlException>(() =>
            c.Execute("UPDATE ferdinand.invoice_documents SET pdf = 0x00 WHERE invoice_id = @id;", new { id })).Message);
        Assert.Contains("invoice_locked", Assert.Throws<SqlException>(() =>
            c.Execute("DELETE FROM ferdinand.invoice_documents WHERE invoice_id = @id;", new { id })).Message);
        Assert.Equal(pdf, invoices.GetPdf(id));
    }

    [Fact]
    public void Pdf_FailedFinalize_LeavesNoDocument()
    {
        using var db = LocalDb.Rent();
        var invoices = new InvoiceRepository(db.Db);
        var id = invoices.CreateDraft(Draft(new SenderRepository(db.Db).Insert(Sender()), "RE-1"));

        Assert.Throws<FinalizeConflictException>(() =>
            invoices.MarkFinalized(id, Sender(), null, "hash", DateTimeOffset.Now, expectedFingerprint: "veraltet", pdf: [1, 2, 3]));
        Assert.Null(invoices.GetPdf(id));
        Assert.Equal(InvoiceStatus.Draft, invoices.Get(id)!.Status);
    }

    // ------------------------------------------------------------------ Rechte der Programmrolle

    [Fact]
    public void Role_CanDoEverythingTheProgramNeeds_ButNoDdl()
    {
        using var db = LocalDb.CreateDatabase();
        db.RunScript("CREATE USER ferdinand_test_user WITHOUT LOGIN;\nALTER ROLE ferdinand_benutzer ADD MEMBER ferdinand_test_user;");
        var user = new SqlServerDatabase(LocalDb.ConnectionString(db.Name, pooling: false))
        {
            SessionSetup = "EXECUTE AS USER = N'ferdinand_test_user';",
        };
        using (var who = user.Open()) Assert.Equal("ferdinand_test_user", who.ExecuteScalar<string>("SELECT USER_NAME();"));

        // alles, was das Programm tut
        user.EnsureCreated();
        var senders = new SenderRepository(user);
        var senderId = senders.Insert(Sender());
        senders.Update(Sender() with { Id = senderId, ShortName = "F2" });
        senders.SetTemplate(senderId, "bogen.pdf", [1, 2, 3]);
        senders.SetLayout(senderId, "{}");
        var recipients = new RecipientRepository(user);
        var recipientId = recipients.Insert(new Recipient { Address = new Address { Name = "Kunde" } });
        Assert.Single(recipients.Search("kunde"));
        recipients.Delete(recipientId);
        var settings = new SettingsRepository(user);
        settings.Set("admin_pin", "hash");
        Assert.Equal("hash", settings.Get("admin_pin"));
        settings.Set("admin_pin", null);
        var invoices = new InvoiceRepository(user);
        var draft = invoices.CreateDraft(Draft(senderId, "RE-0"));
        invoices.DeleteDraft(draft);
        var id = invoices.CreateDraft(Draft(senderId, "RE-1"));
        invoices.UpdateDraft(invoices.Get(id)! with { FreeText = "geändert" });
        invoices.MarkFinalized(id, Sender(), "RE-1.pdf", "hash", DateTimeOffset.Now, InvoiceRepository.Fingerprint(invoices.Get(id)!), pdf: [1]);
        invoices.MarkSent(id, DateTimeOffset.Now);
        Assert.Equal([1], invoices.GetPdf(id));
        Assert.Single(invoices.GetMany([id]));
        Assert.Single(invoices.List(search: "re-1"));
        Assert.NotEmpty(invoices.RecentLines());
        var withoutPdf = invoices.CreateDraft(Draft(senderId, "RE-2"));
        invoices.MarkFinalized(withoutPdf, Sender(), "RE-2.pdf", "hash", DateTimeOffset.Now);

        // keine Strukturänderungen, Trigger bleiben an
        using var c = user.Open();
        foreach (var ddl in new[]
                 {
                     "DISABLE TRIGGER ferdinand.trg_invoices_locked ON ferdinand.invoices;",
                     "ALTER TABLE ferdinand.invoices ADD x int;",
                     "DROP TABLE ferdinand.invoice_documents;",
                     "CREATE TABLE ferdinand.x (a int);",
                     "UPDATE ferdinand.schema_info SET version = 99;",
                 })
            Assert.Throws<SqlException>(() => c.Execute(ddl));
        // Löschen scheitert schon am Fremdschlüssel der Summen je Steuergruppe (vor dem Sperr-Trigger, s. u.)
        Assert.Equal(547, Assert.Throws<SqlException>(() =>
            c.Execute("DELETE FROM ferdinand.invoices WHERE id = @id;", new { id = withoutPdf })).Number);
    }

    [Fact]
    public void Pdf_InvoiceWithDocument_CannotBeDeleted()
    {
        // SQL Server prüft Fremdschlüssel vor den AFTER-Triggern: Der Fremdschlüssel ohne Kaskade lehnt das Löschen ab,
        // bevor trg_invoices_no_delete läuft. Rechnung und PDF bleiben so auch bei abgeschalteten Triggern erhalten.
        using var db = LocalDb.CreateDatabase();
        var invoices = new InvoiceRepository(db.Db);
        var id = invoices.CreateDraft(Draft(new SenderRepository(db.Db).Insert(Sender()), "RE-1"));
        invoices.MarkFinalized(id, Sender(), null, "hash", DateTimeOffset.Now, pdf: [1, 2, 3]);

        using var c = db.Db.Open();
        var ex = Assert.Throws<SqlException>(() => c.Execute("DELETE FROM ferdinand.invoices WHERE id = @id;", new { id }));
        Assert.Equal(547, ex.Number); // Verletzung des Fremdschlüssels
        Assert.Equal(InvoiceStatus.Finalized, invoices.Get(id)!.Status);
        Assert.Equal([1, 2, 3], invoices.GetPdf(id));
    }

    // ------------------------------------------------------------------ Schreibsperre

    [Fact]
    public void BeginWrite_SecondWriterWaits_ThenGivesUp()
    {
        using var db = LocalDb.Rent();
        var quick = new SqlServerDatabase(db.ConnectionString) { WriteLockTimeout = TimeSpan.FromMilliseconds(300) };

        using var a = quick.Open();
        using (var tx = quick.BeginWrite(a))
        {
            using var b = quick.Open();
            Assert.Throws<DatabaseBusyException>(() => quick.BeginWrite(b));
            tx.Commit();
        }

        using var d = quick.Open();
        using var free = quick.BeginWrite(d); // nach dem Ende der ersten Transaktion wieder frei
    }
}
