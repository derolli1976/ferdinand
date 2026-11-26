using System.Data;
using System.Data.Common;
using Dapper;
using Ferdinand.Core.Model;
using Row = (long Id, string? CustomerNumber, string Data, string UpdatedAt);

namespace Ferdinand.Data;

/// <summary>
/// Wiederverwendbare Rechnungsempfänger. Die Kundennummer steht in der Spalte <c>customer_number</c> (maßgeblich,
/// eindeutiger Index ohne Groß-/Kleinschreibung), nicht im JSON.
/// </summary>
public sealed class RecipientRepository(Database db)
{
    private const string Columns = "id, customer_number, data, updated_at";

    private SqlDialect Sql => db.Sql;

    /// <summary>
    /// Höchste je vergebene rein numerische Kundennummer (Tabelle <c>settings</c>). Sie bleibt auch nach dem Löschen
    /// oder Umnummerieren eines Kunden erhalten, damit keine Nummer zweimal vergeben wird – sonst würde ein alter
    /// Entwurf des gelöschten Kunden beim Öffnen mit dem neuen Kunden verknüpft.
    /// </summary>
    internal const string HighestNumberKey = "recipients.highest_customer_number";

    // Höchste rein numerische Nummer (bis 9 Stellen) – vorhandene Empfänger und je vergebene; NULL, wenn keine
    private string HighestNumberSql => $"""
        SELECT MAX(n) FROM (
            SELECT {Sql.ToInteger("customer_number")} AS n FROM {Sql.Recipients}
            WHERE {Sql.IsShortDigits("customer_number", CustomerNumbers.MaxAutoDigits)}
            UNION ALL
            SELECT {Sql.ToInteger("value")} FROM {Sql.Settings} WHERE "key" = '{HighestNumberKey}') AS numbers;
        """;

    /// <summary>
    /// Legt den Empfänger an. Ohne <see cref="Recipient.CustomerNumber"/> wird die nächste freie Nummer vergeben
    /// (höchste je vergebene + 1, mindestens 10001; abrufbar über <see cref="Get"/>).
    /// </summary>
    /// <exception cref="CustomerNumberInUseException">Die Kundennummer ist schon vergeben.</exception>
    public long Insert(Recipient recipient)
    {
        var number = CustomerNumbers.Normalize(recipient.CustomerNumber);
        using var c = db.Open();
        using var tx = db.BeginWrite(c);
        number ??= ((c.ExecuteScalar<long?>(HighestNumberSql, transaction: tx) ?? CustomerNumbers.First - 1) + 1)
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
        var id = Execute(number, () => c.ExecuteScalar<long>(
            Sql.InsertReturningId($"INSERT INTO {Sql.Recipients} (name, customer_number, data, updated_at) VALUES (@Name, @number, @Data, @Now)"),
            new { recipient.Address.Name, number, Data = Json(recipient), Now = DbText.Time(DateTimeOffset.Now) }, tx));
        RememberHighestNumber(c, tx);
        var created = Get(c, tx, id)!;
        AuditLog.Write(db, c, tx, AuditEntity.Recipient, id, AuditLabel(created), AuditActions.Created, Changes(null, created));
        tx.Commit();
        return id;
    }

    /// <summary>Bezeichnung im Protokoll: Name und Kundennummer.</summary>
    private static string AuditLabel(Recipient r) => r.CustomerNumber is null ? r.Address.Name : $"{r.Address.Name} ({r.CustomerNumber})";

    private static IReadOnlyList<AuditChange> Changes(Recipient? before, Recipient? after) =>
        AuditDiff.Changes(before, after, "Id", "RowVersion");

    private Recipient? Get(DbConnection c, IDbTransaction tx, long id) =>
        ToModel(c.QuerySingleOrDefault<Row>($"SELECT {Columns} FROM {Sql.Recipients} WHERE id = @id;", new { id }, tx));

    /// <summary>
    /// Aktualisiert den Empfänger; eine leere Kundennummer behält die bisherige. Ist <see cref="Recipient.RowVersion"/>
    /// gesetzt, wird nur gespeichert, wenn der Stammsatz seit dem Laden unverändert ist (Mehrbenutzerbetrieb).
    /// </summary>
    /// <returns>Neuer <see cref="Recipient.RowVersion"/>.</returns>
    /// <exception cref="CustomerNumberInUseException">Die Kundennummer gehört schon einem anderen Empfänger.</exception>
    /// <exception cref="ConcurrencyConflictException">Der Empfänger wurde inzwischen geändert; nichts gespeichert.</exception>
    /// <exception cref="RecordDeletedException">Der Empfänger wurde gelöscht.</exception>
    public string Update(Recipient recipient)
    {
        var number = CustomerNumbers.Normalize(recipient.CustomerNumber);
        var now = DbText.Time(DateTimeOffset.Now)!;
        using var c = db.Open();
        using var tx = db.BeginWrite(c);
        var before = Get(c, tx, recipient.Id)
                     ?? throw new RecordDeletedException("Der Empfänger existiert nicht mehr (z. B. in einer anderen Sitzung gelöscht).");
        if (recipient.RowVersion is not null && before.RowVersion != recipient.RowVersion)
            throw new ConcurrencyConflictException($"Der Empfänger „{recipient.Address.Name}“ wurde inzwischen in einer anderen Sitzung geändert.");
        RememberHighestNumber(c, tx); // die bisherige Nummer bleibt vergeben, auch wenn sie sich ändert
        Execute(number, () => c.Execute($"""
            UPDATE {Sql.Recipients} SET name = @Name, customer_number = COALESCE(@number, customer_number), data = @Data, updated_at = @now
            WHERE id = @Id;
            """, new { recipient.Id, recipient.Address.Name, number, Data = Json(recipient), now }, tx));
        RememberHighestNumber(c, tx);
        var after = Get(c, tx, recipient.Id)!;
        if (Changes(before, after) is { Count: > 0 } changes)
            AuditLog.Write(db, c, tx, AuditEntity.Recipient, recipient.Id, AuditLabel(after), AuditActions.Updated, changes);
        tx.Commit();
        return now;
    }

    private void RememberHighestNumber(DbConnection c, IDbTransaction tx)
    {
        if (c.ExecuteScalar<long?>(HighestNumberSql, transaction: tx) is not { } highest) return;
        c.Execute(Sql.UpsertSetting,
            new { key = HighestNumberKey, value = highest.ToString(System.Globalization.CultureInfo.InvariantCulture) }, tx);
    }

    public Recipient? Get(long id)
    {
        using var c = db.Open();
        return ToModel(c.QuerySingleOrDefault<Row>($"SELECT {Columns} FROM {Sql.Recipients} WHERE id = @id;", new { id }));
    }

    /// <summary>Empfänger mit dieser Kundennummer (ohne Groß-/Kleinschreibung) oder <c>null</c>.</summary>
    public Recipient? GetByCustomerNumber(string? customerNumber)
    {
        if (CustomerNumbers.Normalize(customerNumber) is not { } number) return null;
        using var c = db.Open();
        return ToModel(c.QuerySingleOrDefault<Row>($"SELECT {Columns} FROM {Sql.Recipients} WHERE customer_number = {Sql.NoCase("@number")};",
            new { number }));
    }

    /// <summary>
    /// <c>true</c>, wenn ein anderer Empfänger (≠ <paramref name="exceptId"/>) diese Kundennummer hat (ohne
    /// Groß-/Kleinschreibung).
    /// </summary>
    public bool CustomerNumberInUse(string? customerNumber, long exceptId) =>
        GetByCustomerNumber(customerNumber) is { } other && other.Id != exceptId;

    /// <summary>Suche nach Namensbestandteil oder Kundennummer, zuletzt bearbeitete zuerst.</summary>
    public IReadOnlyList<Recipient> Search(string? term, int limit = 50)
    {
        using var c = db.Open();
        var pattern = Sql.LikeContains(term);
        return c.Query<Row>($"""
                SELECT {Columns} FROM {Sql.Recipients}
                WHERE {Sql.SearchText("name")} LIKE @pattern ESCAPE '\' OR {Sql.SearchText("customer_number")} LIKE @pattern ESCAPE '\'
                ORDER BY {Sql.Chronological("updated_at")} DESC, id DESC {Sql.Limit("@limit")};
                """, new { pattern, limit = SqlDialect.LimitValue(limit) })
            .Select(r => ToModel(r)!)
            .ToList();
    }

    /// <summary>Löscht den Stammsatz; Rechnungen behalten ihre eigene Kopie der Empfängerdaten.</summary>
    public void Delete(long id)
    {
        using var c = db.Open();
        using var tx = db.BeginWrite(c);
        RememberHighestNumber(c, tx); // die Nummer des gelöschten Kunden wird nicht erneut vergeben
        var before = Get(c, tx, id);
        c.Execute($"DELETE FROM {Sql.Recipients} WHERE id = @id;", new { id }, tx);
        if (before is not null)
            AuditLog.Write(db, c, tx, AuditEntity.Recipient, id, AuditLabel(before), AuditActions.Deleted, Changes(before, null));
        tx.Commit();
    }

    private static string Json(Recipient r) => DbText.ToJson(r with { Id = 0, CustomerNumber = null, RowVersion = null })!;

    /// <summary>Verletzung des eindeutigen Index als fachliche Ausnahme melden.</summary>
    private T Execute<T>(string? number, Func<T> action)
    {
        try { return action(); }
        catch (DbException ex) when (Sql.IsDuplicateCustomerNumber(ex))
        {
            throw new CustomerNumberInUseException(number ?? "");
        }
    }

    private static Recipient? ToModel(Row row) =>
        row.Data is null ? null : DbText.FromJson<Recipient>(row.Data)! with { Id = row.Id, CustomerNumber = row.CustomerNumber, RowVersion = row.UpdatedAt };
}

/// <summary>Die Kundennummer ist schon an einen anderen Empfänger vergeben.</summary>
public sealed class CustomerNumberInUseException(string customerNumber)
    : InvalidOperationException($"Die Kundennummer „{customerNumber}“ ist schon an einen anderen Empfänger vergeben.")
{
    public string CustomerNumber { get; } = customerNumber;
}
