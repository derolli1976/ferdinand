using Dapper;
using Ferdinand.Core.Model;

namespace Ferdinand.Data;

/// <summary>Absendefirmen der Gruppe inkl. Briefbogen-Vorlage und Layout.</summary>
public sealed class SenderRepository(Database db)
{
    private SqlDialect Sql => db.Sql;

    public long Insert(SenderCompany sender)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>(
            Sql.InsertReturningId($"INSERT INTO {Sql.Senders} (short_name, data, updated_at) VALUES (@ShortName, @Data, @Now)"),
            new { sender.ShortName, Data = DbText.ToJson(sender with { Id = 0 }), Now = DbText.Time(DateTimeOffset.Now) });
    }

    public void Update(SenderCompany sender)
    {
        using var c = db.Open();
        var n = c.Execute($"UPDATE {Sql.Senders} SET short_name = @ShortName, data = @Data, updated_at = @Now WHERE id = @Id;",
            new { sender.Id, sender.ShortName, Data = DbText.ToJson(sender with { Id = 0 }), Now = DbText.Time(DateTimeOffset.Now) });
        if (n == 0) throw new KeyNotFoundException($"Absendefirma {sender.Id} nicht gefunden.");
    }

    public SenderCompany? Get(long id)
    {
        using var c = db.Open();
        var row = c.QuerySingleOrDefault<(long Id, string Data)>($"SELECT id, data FROM {Sql.Senders} WHERE id = @id;", new { id });
        return row.Data is null ? null : DbText.FromJson<SenderCompany>(row.Data)! with { Id = row.Id };
    }

    public IReadOnlyList<SenderCompany> List()
    {
        using var c = db.Open();
        return c.Query<(long Id, string Data)>($"SELECT id, data FROM {Sql.Senders} ORDER BY {Sql.NoCase("short_name")};")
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
        var n = c.Execute($"""
            UPDATE {Sql.Senders} SET template_pdf = @pdf, template_file_name = @fileName, updated_at = @now
            WHERE id = @senderId;
            """, new { senderId, fileName, pdf, now = DbText.Time(DateTimeOffset.Now) });
        if (n == 0) throw new KeyNotFoundException($"Absendefirma {senderId} nicht gefunden.");
    }

    /// <summary>Entfernt den Briefbogen (Rechnungen werden dann auf weißem Papier erzeugt). Das Layout bleibt.</summary>
    public void RemoveTemplate(long senderId)
    {
        using var c = db.Open();
        c.Execute($"UPDATE {Sql.Senders} SET template_pdf = NULL, template_file_name = NULL, updated_at = @now WHERE id = @senderId;",
            new { senderId, now = DbText.Time(DateTimeOffset.Now) });
    }

    public (string FileName, byte[] Pdf)? GetTemplate(long senderId)
    {
        using var c = db.Open();
        var row = c.QuerySingleOrDefault<(string? FileName, byte[]? Pdf)>(
            $"SELECT template_file_name, template_pdf FROM {Sql.Senders} WHERE id = @senderId;", new { senderId });
        return row.Pdf is null ? null : (row.FileName ?? "vorlage.pdf", row.Pdf);
    }

    /// <summary>Speichert die Layout-Konfiguration (JSON); <c>null</c> setzt auf das Standardlayout zurück.</summary>
    public void SetLayout(long senderId, string? layoutJson)
    {
        using var c = db.Open();
        var n = c.Execute($"UPDATE {Sql.Senders} SET layout_json = @layoutJson, updated_at = @now WHERE id = @senderId;",
            new { senderId, layoutJson, now = DbText.Time(DateTimeOffset.Now) });
        if (n == 0) throw new KeyNotFoundException($"Absendefirma {senderId} nicht gefunden.");
    }

    /// <summary>Gespeichertes Layout (JSON) – unabhängig davon, ob ein Briefbogen hinterlegt ist.</summary>
    public string? GetLayout(long senderId)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>($"SELECT layout_json FROM {Sql.Senders} WHERE id = @senderId;", new { senderId });
    }
}
