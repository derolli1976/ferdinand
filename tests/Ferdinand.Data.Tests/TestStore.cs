using System.Data.Common;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data.Tests;

/// <summary>
/// Leere Datenbank für einen Test: SQLite-Datei oder eigene LocalDB-Datenbank. Testklassen, die für beide Datenbanken
/// gelten, sind abstrakt und haben je eine verschachtelte Klasse <c>Sqlite</c> und <c>SqlServer</c>. In rohem SQL stehen
/// Tabellennamen als <c>{invoices}</c>, <c>{invoice_lines}</c>, <c>{invoice_documents}</c>, <c>{recipients}</c>,
/// <c>{senders}</c> und <c>{settings}</c> (SQL Server: im Schema <c>ferdinand</c>).
/// </summary>
public abstract class TestStore : IDisposable
{
    public abstract Database Db { get; }

    internal SqlDialect Sql => Db.Sql;

    public static TestStore Sqlite() => new SqliteStore();

    public static TestStore SqlServer() => new SqlServerStore();

    /// <summary>Setzt die Tabellennamen in rohes SQL ein.</summary>
    public string Raw(string sql) => sql
        .Replace("{invoices}", Sql.Invoices).Replace("{invoice_lines}", Sql.InvoiceLines)
        .Replace("{invoice_documents}", Sql.InvoiceDocuments).Replace("{recipients}", Sql.Recipients)
        .Replace("{senders}", Sql.Senders).Replace("{settings}", Sql.Settings).Replace("{invoice_totals}", Sql.InvoiceTotals);

    public void Execute(string sql, object? args = null)
    {
        using var c = Db.Open();
        c.Execute(Raw(sql), args);
    }

    public IReadOnlyList<T> Query<T>(string sql, object? args = null)
    {
        using var c = Db.Open();
        return c.Query<T>(Raw(sql), args).ToList();
    }

    public T? Scalar<T>(string sql, object? args = null)
    {
        using var c = Db.Open();
        return c.ExecuteScalar<T>(Raw(sql), args);
    }

    /// <summary>Rohes SQL, das die Datenbank ablehnen muss.</summary>
    public DbException Fails(string sql, object? args = null)
    {
        using var c = Db.Open();
        return Assert.ThrowsAny<DbException>(() => c.Execute(Raw(sql), args));
    }

    public abstract void Dispose();

    private sealed class SqliteStore : TestStore
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-tests", Guid.NewGuid().ToString("N"));
        private readonly SqliteDatabase _db;

        public SqliteStore()
        {
            _db = new SqliteDatabase(Path.Combine(_dir, "test.db"));
            _db.EnsureCreated();
        }

        public override Database Db => _db;

        public override void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }
    }

    private sealed class SqlServerStore : TestStore
    {
        private readonly LocalDb.TestDatabase _database = LocalDb.Rent();

        public SqlServerStore() => Db.EnsureCreated();

        public override Database Db => _database.Db;

        public override void Dispose() => _database.Dispose();
    }
}
