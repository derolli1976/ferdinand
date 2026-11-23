using Dapper;
using Row = (long Id, string? CustomerNumber, string Data);
using ERechnung.Core.Model;

namespace ERechnung.Data;

/// <summary>Absendefirmen der Gruppe inkl. Briefbogen-Vorlage und Layout.</summary>
public sealed class SenderRepository(Database db)
{
    public long Insert(SenderCompany sender)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>(
            "INSERT INTO senders (short_name, data, updated_at) VALUES (@ShortName, @Data, @Now) RETURNING id;",
            new { sender.ShortName, Data = DbText.ToJson(sender with { Id = 0 }), Now = DbText.Time(DateTimeOffset.Now) });
    }

    public void Update(SenderCompany sender)
    {
        using var c = db.Open();
        var n = c.Execute("UPDATE senders SET short_name = @ShortName, data = @Data, updated_at = @Now WHERE id = @Id;",
            new { sender.Id, sender.ShortName, Data = DbText.ToJson(sender with { Id = 0 }), Now = DbText.Time(DateTimeOffset.Now) });
        if (n == 0) throw new KeyNotFoundException($"Absendefirma {sender.Id} nicht gefunden.");
    }

    public SenderCompany? Get(long id)
    {
        using var c = db.Open();
        var row = c.QuerySingleOrDefault<(long Id, string Data)>("SELECT id, data FROM senders WHERE id = @id;", new { id });
        return row.Data is null ? null : DbText.FromJson<SenderCompany>(row.Data)! with { Id = row.Id };
    }

    public IReadOnlyList<SenderCompany> List()
    {
        using var c = db.Open();
        return c.Query<(long Id, string Data)>("SELECT id, data FROM senders ORDER BY short_name COLLATE NOCASE;")
            .Select(r => DbText.FromJson<SenderCompany>(r.Data)! with { Id = r.Id })
            .ToList();
    }

    /// <summary>
    /// <c>true</c>, wenn eine andere Absendefirma (≠ <paramref name="exceptId"/>) denselben Ablageordner hätte:
    /// verglichen wird <see cref="ArchiveNames.SafeName"/> des Kürzels mit <see cref="ArchiveNames.SenderFolder"/> der
    /// übrigen Firmen (Kürzel bzw. Firmenname), ohne Groß-/Kleinschreibung. Bei leerem Kürzel den Firmennamen übergeben.
    /// </summary>
    /// <param name="exceptId">Die gerade bearbeitete Firma (0 bei einer neuen).</param>
    public bool ShortNameInUse(string shortName, long exceptId)
    {
        var folder = ArchiveNames.SafeName(shortName);
        return List().Any(s => s.Id != exceptId && string.Equals(ArchiveNames.SenderFolder(s), folder, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Speichert die Briefbogen-Vorlage (PDF). Das Layout bleibt unverändert.</summary>
    public void SetTemplate(long senderId, string fileName, byte[] pdf)
    {
        using var c = db.Open();
        var n = c.Execute("""
            UPDATE senders SET template_pdf = @pdf, template_file_name = @fileName, updated_at = @now
            WHERE id = @senderId;
            """, new { senderId, fileName, pdf, now = DbText.Time(DateTimeOffset.Now) });
        if (n == 0) throw new KeyNotFoundException($"Absendefirma {senderId} nicht gefunden.");
    }

    /// <summary>Entfernt den Briefbogen (Rechnungen werden dann auf weißem Papier erzeugt). Das Layout bleibt.</summary>
    public void RemoveTemplate(long senderId)
    {
        using var c = db.Open();
        c.Execute("UPDATE senders SET template_pdf = NULL, template_file_name = NULL, updated_at = @now WHERE id = @senderId;",
            new { senderId, now = DbText.Time(DateTimeOffset.Now) });
    }

    public (string FileName, byte[] Pdf)? GetTemplate(long senderId)
    {
        using var c = db.Open();
        var row = c.QuerySingleOrDefault<(string? FileName, byte[]? Pdf)>(
            "SELECT template_file_name, template_pdf FROM senders WHERE id = @senderId;", new { senderId });
        return row.Pdf is null ? null : (row.FileName ?? "vorlage.pdf", row.Pdf);
    }

    /// <summary>Speichert die Layout-Konfiguration (JSON); <c>null</c> setzt auf das Standardlayout zurück.</summary>
    public void SetLayout(long senderId, string? layoutJson)
    {
        using var c = db.Open();
        var n = c.Execute("UPDATE senders SET layout_json = @layoutJson, updated_at = @now WHERE id = @senderId;",
            new { senderId, layoutJson, now = DbText.Time(DateTimeOffset.Now) });
        if (n == 0) throw new KeyNotFoundException($"Absendefirma {senderId} nicht gefunden.");
    }

    /// <summary>Gespeichertes Layout (JSON) – unabhängig davon, ob ein Briefbogen hinterlegt ist.</summary>
    public string? GetLayout(long senderId)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>("SELECT layout_json FROM senders WHERE id = @senderId;", new { senderId });
    }
}

/// <summary>
/// Wiederverwendbare Rechnungsempfänger. Die Kundennummer steht in der Spalte <c>customer_number</c> (maßgeblich,
/// eindeutiger Index ohne Groß-/Kleinschreibung), nicht im JSON.
/// </summary>
public sealed class RecipientRepository(Database db)
{
    private const string Columns = "id, customer_number, data";

    // Höchste rein numerische Nummer (bis 9 Stellen) + 1, mindestens 10001
    private static readonly string NextNumberSql = $"""
        SELECT COALESCE(MAX(CAST(customer_number AS INTEGER)), {CustomerNumbers.First - 1}) + 1 FROM recipients
        WHERE customer_number <> '' AND customer_number NOT GLOB '*[^0-9]*' AND length(customer_number) <= {CustomerNumbers.MaxAutoDigits};
        """;

    /// <summary>
    /// Legt den Empfänger an. Ohne <see cref="Recipient.CustomerNumber"/> wird die nächste freie Nummer vergeben
    /// (abrufbar über <see cref="Get"/>).
    /// </summary>
    /// <exception cref="CustomerNumberInUseException">Die Kundennummer ist schon vergeben.</exception>
    public long Insert(Recipient recipient)
    {
        var number = CustomerNumbers.Normalize(recipient.CustomerNumber);
        using var c = db.Open();
        using var tx = c.BeginTransaction(deferred: false);
        number ??= c.ExecuteScalar<long>(NextNumberSql, transaction: tx).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var id = Execute(number, () => c.ExecuteScalar<long>(
            "INSERT INTO recipients (name, customer_number, data, updated_at) VALUES (@Name, @number, @Data, @Now) RETURNING id;",
            new { recipient.Address.Name, number, Data = Json(recipient), Now = DbText.Time(DateTimeOffset.Now) }, tx));
        tx.Commit();
        return id;
    }

    /// <summary>Aktualisiert den Empfänger; eine leere Kundennummer behält die bisherige.</summary>
    /// <exception cref="CustomerNumberInUseException">Die Kundennummer gehört schon einem anderen Empfänger.</exception>
    public void Update(Recipient recipient)
    {
        var number = CustomerNumbers.Normalize(recipient.CustomerNumber);
        using var c = db.Open();
        var n = Execute(number, () => c.Execute("""
            UPDATE recipients SET name = @Name, customer_number = COALESCE(@number, customer_number), data = @Data, updated_at = @Now
            WHERE id = @Id;
            """, new { recipient.Id, recipient.Address.Name, number, Data = Json(recipient), Now = DbText.Time(DateTimeOffset.Now) }));
        if (n == 0) throw new KeyNotFoundException($"Empfänger {recipient.Id} nicht gefunden.");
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

    /// <summary>Nummer, die der nächste neue Empfänger ohne eigene Nummer erhält (zur Anzeige).</summary>
    public string NextCustomerNumber()
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>(NextNumberSql).ToString(System.Globalization.CultureInfo.InvariantCulture);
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
        var pattern = "%" + (term ?? "").Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        return c.Query<Row>($"""
                SELECT {Columns} FROM recipients
                WHERE name LIKE @pattern ESCAPE '\' OR customer_number LIKE @pattern ESCAPE '\'
                ORDER BY updated_at DESC LIMIT @limit;
                """, new { pattern, limit })
            .Select(r => ToModel(r)!)
            .ToList();
    }

    /// <summary>Löscht den Stammsatz; Rechnungen behalten ihre eigene Kopie der Empfängerdaten.</summary>
    public void Delete(long id)
    {
        using var c = db.Open();
        c.Execute("DELETE FROM recipients WHERE id = @id;", new { id });
    }

    private static string Json(Recipient r) => DbText.ToJson(r with { Id = 0, CustomerNumber = null })!;

    /// <summary>Verletzung des eindeutigen Index als fachliche Ausnahme melden.</summary>
    private static T Execute<T>(string? number, Func<T> action)
    {
        try { return action(); }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19 && ex.Message.Contains("customer_number", StringComparison.Ordinal))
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
