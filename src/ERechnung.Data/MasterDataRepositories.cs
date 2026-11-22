using Dapper;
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

/// <summary>Wiederverwendbare Rechnungsempfänger.</summary>
public sealed class RecipientRepository(Database db)
{
    public long Insert(Recipient recipient)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>(
            "INSERT INTO recipients (name, data, updated_at) VALUES (@Name, @Data, @Now) RETURNING id;",
            new { recipient.Address.Name, Data = DbText.ToJson(recipient with { Id = 0 }), Now = DbText.Time(DateTimeOffset.Now) });
    }

    public void Update(Recipient recipient)
    {
        using var c = db.Open();
        var n = c.Execute("UPDATE recipients SET name = @Name, data = @Data, updated_at = @Now WHERE id = @Id;",
            new { recipient.Id, recipient.Address.Name, Data = DbText.ToJson(recipient with { Id = 0 }), Now = DbText.Time(DateTimeOffset.Now) });
        if (n == 0) throw new KeyNotFoundException($"Empfänger {recipient.Id} nicht gefunden.");
    }

    public Recipient? Get(long id)
    {
        using var c = db.Open();
        var row = c.QuerySingleOrDefault<(long Id, string Data)>("SELECT id, data FROM recipients WHERE id = @id;", new { id });
        return row.Data is null ? null : DbText.FromJson<Recipient>(row.Data)! with { Id = row.Id };
    }

    /// <summary>Suche nach Namensbestandteil, zuletzt bearbeitete zuerst.</summary>
    public IReadOnlyList<Recipient> Search(string? term, int limit = 50)
    {
        using var c = db.Open();
        var pattern = "%" + (term ?? "").Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        return c.Query<(long Id, string Data)>("""
                SELECT id, data FROM recipients
                WHERE name LIKE @pattern ESCAPE '\'
                ORDER BY updated_at DESC LIMIT @limit;
                """, new { pattern, limit })
            .Select(r => DbText.FromJson<Recipient>(r.Data)! with { Id = r.Id })
            .ToList();
    }

    /// <summary>Löscht den Stammsatz; Rechnungen behalten ihre eigene Kopie der Empfängerdaten.</summary>
    public void Delete(long id)
    {
        using var c = db.Open();
        c.Execute("DELETE FROM recipients WHERE id = @id;", new { id });
    }
}
