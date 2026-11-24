using Dapper;
using Ferdinand.Core.Model;
using Row = (long Id, string? CustomerNumber, string Data);

namespace Ferdinand.Data;

/// <summary>
/// Wiederverwendbare Rechnungsempfänger. Die Kundennummer steht in der Spalte <c>customer_number</c> (maßgeblich,
/// eindeutiger Index ohne Groß-/Kleinschreibung), nicht im JSON.
/// </summary>
public sealed class RecipientRepository(Database db)
{
    private const string Columns = "id, customer_number, data";

    /// <summary>
    /// Höchste je vergebene rein numerische Kundennummer (Tabelle <c>settings</c>). Sie bleibt auch nach dem Löschen
    /// oder Umnummerieren eines Kunden erhalten, damit keine Nummer zweimal vergeben wird – sonst würde ein alter
    /// Entwurf des gelöschten Kunden beim Öffnen mit dem neuen Kunden verknüpft.
    /// </summary>
    internal const string HighestNumberKey = "recipients.highest_customer_number";

    // Höchste rein numerische Nummer (bis 9 Stellen) – vorhandene Empfänger und je vergebene; NULL, wenn keine
    private static readonly string HighestNumberSql = $"""
        SELECT MAX(n) FROM (
            SELECT CAST(customer_number AS INTEGER) AS n FROM recipients
            WHERE customer_number <> '' AND customer_number NOT GLOB '*[^0-9]*' AND length(customer_number) <= {CustomerNumbers.MaxAutoDigits}
            UNION ALL
            SELECT CAST(value AS INTEGER) FROM settings WHERE key = '{HighestNumberKey}');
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
        using var tx = c.BeginTransaction(deferred: false);
        number ??= ((c.ExecuteScalar<long?>(HighestNumberSql, transaction: tx) ?? CustomerNumbers.First - 1) + 1)
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
        var id = Execute(number, () => c.ExecuteScalar<long>(
            "INSERT INTO recipients (name, customer_number, data, updated_at) VALUES (@Name, @number, @Data, @Now) RETURNING id;",
            new { recipient.Address.Name, number, Data = Json(recipient), Now = DbText.Time(DateTimeOffset.Now) }, tx));
        RememberHighestNumber(c, tx);
        tx.Commit();
        return id;
    }

    /// <summary>Aktualisiert den Empfänger; eine leere Kundennummer behält die bisherige.</summary>
    /// <exception cref="CustomerNumberInUseException">Die Kundennummer gehört schon einem anderen Empfänger.</exception>
    public void Update(Recipient recipient)
    {
        var number = CustomerNumbers.Normalize(recipient.CustomerNumber);
        using var c = db.Open();
        using var tx = c.BeginTransaction(deferred: false);
        RememberHighestNumber(c, tx); // die bisherige Nummer bleibt vergeben, auch wenn sie sich ändert
        var n = Execute(number, () => c.Execute("""
            UPDATE recipients SET name = @Name, customer_number = COALESCE(@number, customer_number), data = @Data, updated_at = @Now
            WHERE id = @Id;
            """, new { recipient.Id, recipient.Address.Name, number, Data = Json(recipient), Now = DbText.Time(DateTimeOffset.Now) }, tx));
        if (n == 0) throw new KeyNotFoundException($"Empfänger {recipient.Id} nicht gefunden.");
        RememberHighestNumber(c, tx);
        tx.Commit();
    }

    private static void RememberHighestNumber(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx)
    {
        if (c.ExecuteScalar<long?>(HighestNumberSql, transaction: tx) is not { } highest) return;
        c.Execute("INSERT INTO settings (key, value) VALUES (@key, @value) ON CONFLICT(key) DO UPDATE SET value = excluded.value;",
            new { key = HighestNumberKey, value = highest.ToString(System.Globalization.CultureInfo.InvariantCulture) }, tx);
    }

    public Recipient? Get(long id)
    {
        using var c = db.Open();
        return ToModel(c.QuerySingleOrDefault<Row>($"SELECT {Columns} FROM recipients WHERE id = @id;", new { id }));
    }

    /// <summary>Empfänger mit dieser Kundennummer (ohne Groß-/Kleinschreibung) oder <c>null</c>.</summary>
    public Recipient? GetByCustomerNumber(string? customerNumber)
    {
        if (CustomerNumbers.Normalize(customerNumber) is not { } number) return null;
        using var c = db.Open();
        return ToModel(c.QuerySingleOrDefault<Row>($"SELECT {Columns} FROM recipients WHERE customer_number = @number COLLATE NOCASE;",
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
        var pattern = DbText.LikeContains(term);
        return c.Query<Row>($"""
                SELECT {Columns} FROM recipients
                WHERE name LIKE @pattern ESCAPE '\' OR customer_number LIKE @pattern ESCAPE '\'
                ORDER BY {DbText.Chronological("updated_at")} DESC, id DESC LIMIT @limit;
                """, new { pattern, limit })
            .Select(r => ToModel(r)!)
            .ToList();
    }

    /// <summary>Löscht den Stammsatz; Rechnungen behalten ihre eigene Kopie der Empfängerdaten.</summary>
    public void Delete(long id)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction(deferred: false);
        RememberHighestNumber(c, tx); // die Nummer des gelöschten Kunden wird nicht erneut vergeben
        c.Execute("DELETE FROM recipients WHERE id = @id;", new { id }, tx);
        tx.Commit();
    }

    private static string Json(Recipient r) => DbText.ToJson(r with { Id = 0, CustomerNumber = null })!;

    /// <summary>Verletzung des eindeutigen Index als fachliche Ausnahme melden.</summary>
    private static T Execute<T>(string? number, Func<T> action)
    {
        try { return action(); }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (SqliteErrors.IsDuplicateCustomerNumber(ex))
        {
            throw new CustomerNumberInUseException(number ?? "");
        }
    }

    private static Recipient? ToModel(Row row) =>
        row.Data is null ? null : DbText.FromJson<Recipient>(row.Data)! with { Id = row.Id, CustomerNumber = row.CustomerNumber };
}

/// <summary>Die Kundennummer ist schon an einen anderen Empfänger vergeben.</summary>
public sealed class CustomerNumberInUseException(string customerNumber)
    : InvalidOperationException($"Die Kundennummer „{customerNumber}“ ist schon an einen anderen Empfänger vergeben.")
{
    public string CustomerNumber { get; } = customerNumber;
}
