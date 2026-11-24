using Dapper;
using Row = (long Id, string Data, string UpdatedAt);
using Ferdinand.Core.Model;

namespace Ferdinand.Data;

/// <summary>
/// Absendefirmen der Gruppe inkl. Briefbogen-Vorlage und Layout. Jede Änderung setzt <c>updated_at</c> neu; mit einem
/// erwarteten Stand (<see cref="SenderCompany.RowVersion"/>) wird nur gespeichert, wenn die Firma seit dem Laden
/// unverändert ist (Mehrbenutzerbetrieb). Stammdaten, Briefbogen und Layout teilen sich diesen Stand.
/// </summary>
public sealed class SenderRepository(Database db)
{
    private SqlDialect Sql => db.Sql;

    public long Insert(SenderCompany sender)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>(
            Sql.InsertReturningId($"INSERT INTO {Sql.Senders} (short_name, data, updated_at) VALUES (@ShortName, @Data, @Now)"),
            new { sender.ShortName, Data = Json(sender), Now = DbText.Time(DateTimeOffset.Now) });
    }

    /// <summary>Speichert die Stammdaten der Firma; prüft dabei <see cref="SenderCompany.RowVersion"/>, falls gesetzt.</summary>
    /// <returns>Neuer <see cref="SenderCompany.RowVersion"/>.</returns>
    /// <exception cref="ConcurrencyConflictException">Die Firma wurde inzwischen geändert; nichts gespeichert.</exception>
    /// <exception cref="RecordDeletedException">Die Firma existiert nicht (mehr).</exception>
    public string Update(SenderCompany sender) =>
        Write(sender.Id, sender.RowVersion, "short_name = @shortName, data = @data", new { shortName = sender.ShortName, data = Json(sender) });

    public SenderCompany? Get(long id)
    {
        using var c = db.Open();
        var row = c.QuerySingleOrDefault<Row>($"SELECT id, data, updated_at FROM {Sql.Senders} WHERE id = @id;", new { id });
        return row.Data is null ? null : ToModel(row);
    }

    public IReadOnlyList<SenderCompany> List()
    {
        using var c = db.Open();
        return c.Query<Row>($"SELECT id, data, updated_at FROM {Sql.Senders} ORDER BY {Sql.NoCase("short_name")};")
            .Select(ToModel)
            .ToList();
    }

    /// <summary>Aktueller Bearbeitungsstand der Firma oder <c>null</c>, wenn es sie nicht gibt.</summary>
    public string? RowVersionOf(long id)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>($"SELECT updated_at FROM {Sql.Senders} WHERE id = @id;", new { id });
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
    /// <param name="expectedRowVersion">Erwarteter Bearbeitungsstand; <c>null</c> überspringt die Prüfung.</param>
    /// <returns>Neuer Bearbeitungsstand.</returns>
    public string SetTemplate(long senderId, string fileName, byte[] pdf, string? expectedRowVersion = null) =>
        Write(senderId, expectedRowVersion, "template_pdf = @pdf, template_file_name = @fileName", new { fileName, pdf });

    /// <summary>Entfernt den Briefbogen (Rechnungen werden dann auf weißem Papier erzeugt). Das Layout bleibt.</summary>
    /// <returns>Neuer Bearbeitungsstand.</returns>
    public string RemoveTemplate(long senderId, string? expectedRowVersion = null) =>
        Write(senderId, expectedRowVersion, "template_pdf = NULL, template_file_name = NULL", null);

    public (string FileName, byte[] Pdf)? GetTemplate(long senderId)
    {
        using var c = db.Open();
        var row = c.QuerySingleOrDefault<(string? FileName, byte[]? Pdf)>(
            $"SELECT template_file_name, template_pdf FROM {Sql.Senders} WHERE id = @senderId;", new { senderId });
        return row.Pdf is null ? null : (row.FileName ?? "vorlage.pdf", row.Pdf);
    }

    /// <summary>Speichert die Layout-Konfiguration (JSON); <c>null</c> setzt auf das Standardlayout zurück.</summary>
    /// <returns>Neuer Bearbeitungsstand.</returns>
    public string SetLayout(long senderId, string? layoutJson, string? expectedRowVersion = null) =>
        Write(senderId, expectedRowVersion, "layout_json = @layoutJson", new { layoutJson });

    /// <summary>Gespeichertes Layout (JSON) – unabhängig davon, ob ein Briefbogen hinterlegt ist.</summary>
    public string? GetLayout(long senderId)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>($"SELECT layout_json FROM {Sql.Senders} WHERE id = @senderId;", new { senderId });
    }

    // ------------------------------------------------------------------ Intern

    private static string Json(SenderCompany sender) => DbText.ToJson(sender with { Id = 0, RowVersion = null })!;

    private static SenderCompany ToModel(Row row) => DbText.FromJson<SenderCompany>(row.Data)! with { Id = row.Id, RowVersion = row.UpdatedAt };

    /// <summary>
    /// Ändert die Firma (<paramref name="set"/>) und setzt <c>updated_at</c> neu – mit Prüfung des erwarteten Stands in
    /// der Schreibsperre, damit zwischen Prüfen und Schreiben keine andere Sitzung schreibt.
    /// </summary>
    private string Write(long id, string? expectedRowVersion, string set, object? values)
    {
        var now = DbText.Time(DateTimeOffset.Now)!;
        var parameters = new DynamicParameters(values);
        parameters.Add("id", id);
        parameters.Add("now", now);
        using var c = db.Open();
        using var tx = db.BeginWrite(c);
        var current = c.ExecuteScalar<string?>($"SELECT updated_at FROM {Sql.Senders} WHERE id = @id;", new { id }, tx)
                      ?? throw new RecordDeletedException("Die Absendefirma existiert nicht mehr (z. B. in einer anderen Sitzung gelöscht).");
        if (expectedRowVersion is not null && current != expectedRowVersion)
            throw new ConcurrencyConflictException("Die Absendefirma wurde inzwischen in einer anderen Sitzung geändert.");
        c.Execute($"UPDATE {Sql.Senders} SET {set}, updated_at = @now WHERE id = @id;", parameters, tx);
        tx.Commit();
        return now;
    }
}
