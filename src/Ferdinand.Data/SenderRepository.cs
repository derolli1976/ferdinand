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
        using var tx = db.BeginWrite(c);
        var id = c.ExecuteScalar<long>(
            Sql.InsertReturningId($"INSERT INTO {Sql.Senders} (short_name, data, updated_at) VALUES (@ShortName, @Data, @Now)"),
            new { sender.ShortName, Data = Json(sender), Now = DbText.Time(DateTimeOffset.Now) }, tx);
        AuditLog.Write(db, c, tx, AuditEntity.Sender, id, sender.ShortName, AuditActions.Created, Changes(null, sender));
        tx.Commit();
        return id;
    }

    /// <summary>Speichert die Stammdaten der Firma; prüft dabei <see cref="SenderCompany.RowVersion"/>, falls gesetzt.</summary>
    /// <returns>Neuer <see cref="SenderCompany.RowVersion"/>.</returns>
    /// <exception cref="ConcurrencyConflictException">Die Firma wurde inzwischen geändert; nichts gespeichert.</exception>
    /// <exception cref="RecordDeletedException">Die Firma existiert nicht (mehr).</exception>
    public string Update(SenderCompany sender) =>
        Write(sender.Id, sender.RowVersion, "short_name = @shortName, data = @data", new { shortName = sender.ShortName, data = Json(sender) },
            before => Changes(before.Sender, sender) is { Count: > 0 } changes ? (AuditActions.Updated, changes) : null,
            (c, tx, before) =>
            {
                if (ChangesApprovalData(before.Sender, sender)) WithdrawApprovals(c, tx, sender.Id);
            });

    /// <summary>
    /// Bankverbindung oder Steuerdaten unterscheiden sich (IBAN, BIC, Bank, USt-IdNr., Steuernummer) – sie stehen auf
    /// der Rechnung und gehören zur Freigabe (Konzept 7.0); Layout und Briefbogen nicht.
    /// </summary>
    public static bool ChangesApprovalData(SenderCompany before, SenderCompany after)
    {
        static string N(string? s) => (s ?? "").Trim();
        // IBAN und BIC: Leerzeichen und Groß-/Kleinschreibung sind keine Änderung
        static string Compact(string? s) => string.Concat((s ?? "").Where(ch => !char.IsWhiteSpace(ch))).ToUpperInvariant();
        return Compact(before.Iban) != Compact(after.Iban) || Compact(before.Bic) != Compact(after.Bic) || N(before.BankName) != N(after.BankName)
               || N(before.VatId) != N(after.VatId) || N(before.TaxNumber) != N(after.TaxNumber);
    }

    /// <summary>Nummern (bzw. „ohne Nummer“) der freigegebenen Rechnungsentwürfe der Firma – für die Rückfrage vor dem Speichern.</summary>
    public IReadOnlyList<string> ApprovedInvoices(long senderId)
    {
        using var c = db.Open();
        return c.Query<string?>($"SELECT number FROM {Sql.Invoices} WHERE {ApprovedOf} ORDER BY id;", new { senderId })
            .Select(n => n ?? "ohne Nummer").ToList();
    }

    private const string ApprovedOf = "sender_id = @senderId AND status = 'Draft' AND document_type = 'Invoice' AND review_status = 'Approved'";

    /// <summary>
    /// Freigegebene Rechnungsentwürfe der Firma fallen auf „zur Prüfung“ zurück (in der Transaktion des Speicherns, je
    /// Rechnung ein Protokolleintrag).
    /// </summary>
    private void WithdrawApprovals(System.Data.Common.DbConnection c, System.Data.IDbTransaction tx, long senderId)
    {
        var approved = c.Query<(long Id, string? Number)>($"SELECT id, number FROM {Sql.Invoices} WHERE {ApprovedOf};", new { senderId }, tx).ToList();
        if (approved.Count == 0) return;
        c.Execute($"UPDATE {Sql.Invoices} SET review_status = 'InReview', approved_fingerprint = NULL WHERE {ApprovedOf};", new { senderId }, tx);
        foreach (var (id, number) in approved)
            AuditLog.Write(db, c, tx, AuditEntity.Invoice, id, number ?? "Entwurf ohne Nummer", AuditActions.ReviewWithdrawn,
                [new("ReviewStatus", nameof(ReviewStatus.Approved), nameof(ReviewStatus.InReview))]);
    }

    private static IReadOnlyList<AuditChange> Changes(SenderCompany? before, SenderCompany? after) =>
        AuditDiff.Changes(before, after, "Id", "RowVersion");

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
        Write(senderId, expectedRowVersion, "template_pdf = @pdf, template_file_name = @fileName", new { fileName, pdf },
            before => (AuditActions.TemplateSet,
            [
                // Datei, Größe und Prüfsumme – nicht der Inhalt
                new AuditChange("Template.FileName", before.TemplateFileName, fileName),
                new AuditChange("Template.Size", null, pdf.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new AuditChange("Template.Sha256", null, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(pdf))),
            ]));

    /// <summary>Entfernt den Briefbogen (Rechnungen werden dann auf weißem Papier erzeugt). Das Layout bleibt.</summary>
    /// <returns>Neuer Bearbeitungsstand.</returns>
    public string RemoveTemplate(long senderId, string? expectedRowVersion = null) =>
        Write(senderId, expectedRowVersion, "template_pdf = NULL, template_file_name = NULL", null,
            before => (AuditActions.TemplateRemoved, [new AuditChange("Template.FileName", before.TemplateFileName, null)]));

    public (string FileName, byte[] Pdf)? GetTemplate(long senderId)
    {
        using var c = db.Open();
        var row = c.QuerySingleOrDefault<(string? FileName, byte[]? Pdf)>(
            $"SELECT template_file_name, template_pdf FROM {Sql.Senders} WHERE id = @senderId;", new { senderId });
        return row.Pdf is null ? null : (row.FileName ?? "vorlage.pdf", row.Pdf);
    }

    /// <summary>Speichert die Layout-Konfiguration (JSON); <c>null</c> setzt auf das Standardlayout zurück.</summary>
    /// <param name="normalize">
    /// Bringt das bisher gespeicherte JSON vor dem Vergleich fürs Protokoll in die aktuelle Form (mit Vorgabewerten
    /// neuerer Eigenschaften) – sonst erschiene jede neu hinzugekommene Eigenschaft als Änderung.
    /// </param>
    /// <returns>Neuer Bearbeitungsstand.</returns>
    public string SetLayout(long senderId, string? layoutJson, string? expectedRowVersion = null, Func<string?, string?>? normalize = null) =>
        Write(senderId, expectedRowVersion, "layout_json = @layoutJson", new { layoutJson },
            before => AuditDiff.ChangesOfJson(normalize is null ? before.LayoutJson : normalize(before.LayoutJson), layoutJson) is { Count: > 0 } changes
                ? (AuditActions.LayoutChanged, changes.Select(c => c with { Field = "Layout." + c.Field }).ToList())
                : null);

    /// <summary>Gespeichertes Layout (JSON) – unabhängig davon, ob ein Briefbogen hinterlegt ist.</summary>
    public string? GetLayout(long senderId)
    {
        using var c = db.Open();
        return c.ExecuteScalar<string?>($"SELECT layout_json FROM {Sql.Senders} WHERE id = @senderId;", new { senderId });
    }

    // ------------------------------------------------------------------ Intern

    private static string Json(SenderCompany sender) => DbText.ToJson(sender with { Id = 0, RowVersion = null })!;

    private static SenderCompany ToModel(Row row) => DbText.FromJson<SenderCompany>(row.Data)! with { Id = row.Id, RowVersion = row.UpdatedAt };

    /// <summary>Stand der Firma vor einer Änderung (für das Protokoll).</summary>
    private sealed record Before(SenderCompany Sender, string? TemplateFileName, string? LayoutJson);

    /// <summary>
    /// Ändert die Firma (<paramref name="set"/>) und setzt <c>updated_at</c> neu – mit Prüfung des erwarteten Stands in
    /// der Schreibsperre, damit zwischen Prüfen und Schreiben keine andere Sitzung schreibt. <paramref name="audit"/>
    /// liefert aus dem vorherigen Stand Aktion und Änderungen für das Protokoll (<c>null</c> = kein Eintrag).
    /// </summary>
    private string Write(long id, string? expectedRowVersion, string set, object? values,
        Func<Before, (string Action, IReadOnlyList<AuditChange> Changes)?> audit,
        Action<System.Data.Common.DbConnection, System.Data.IDbTransaction, Before>? alsoInTransaction = null)
    {
        var now = DbText.Time(DateTimeOffset.Now)!;
        var parameters = new DynamicParameters(values);
        parameters.Add("id", id);
        parameters.Add("now", now);
        using var c = db.Open();
        using var tx = db.BeginWrite(c);
        var row = c.QuerySingleOrDefault<(string? Data, string? UpdatedAt, string? TemplateFileName, string? LayoutJson)>(
            $"SELECT data, updated_at, template_file_name, layout_json FROM {Sql.Senders} WHERE id = @id;", new { id }, tx);
        if (row.UpdatedAt is null)
            throw new RecordDeletedException("Die Absendefirma existiert nicht mehr (z. B. in einer anderen Sitzung gelöscht).");
        if (expectedRowVersion is not null && row.UpdatedAt != expectedRowVersion)
            throw new ConcurrencyConflictException("Die Absendefirma wurde inzwischen in einer anderen Sitzung geändert.");
        var before = new Before(ToModel((id, row.Data!, row.UpdatedAt)), row.TemplateFileName, row.LayoutJson);
        c.Execute($"UPDATE {Sql.Senders} SET {set}, updated_at = @now WHERE id = @id;", parameters, tx);
        if (audit(before) is { } entry)
        {
            var label = c.ExecuteScalar<string>($"SELECT short_name FROM {Sql.Senders} WHERE id = @id;", new { id }, tx);
            AuditLog.Write(db, c, tx, AuditEntity.Sender, id, label, entry.Action, entry.Changes);
        }
        alsoInTransaction?.Invoke(c, tx, before);
        tx.Commit();
        return now;
    }
}
