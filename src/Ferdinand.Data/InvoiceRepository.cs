using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using static Ferdinand.Data.InvoiceMapping;

namespace Ferdinand.Data;

/// <summary>
/// Rechnungen und Korrekturen: Entwürfe anlegen und ändern, finalisieren (Sperre), lesen und auflisten. Die Abbildung auf
/// die Tabellen steht in <see cref="InvoiceMapping"/>, die Vorschlagslisten in <c>InvoiceRepository.Suggestions.cs</c>.
/// </summary>
public sealed partial class InvoiceRepository(Database db)
{
    private SqlDialect Sql => db.Sql;

    // ------------------------------------------------------------------ Entwürfe

    public long CreateDraft(Invoice invoice) => CreateDraft(invoice, out _);

    /// <summary>Legt einen Entwurf an.</summary>
    /// <param name="fingerprint">
    /// <see cref="Fingerprint"/> des angelegten Stands, aus derselben Transaktion (für die Konfliktprüfung beim nächsten
    /// <see cref="UpdateDraft"/>; ein späteres Lesen könnte schon den Stand einer anderen Sitzung liefern).
    /// </param>
    public long CreateDraft(Invoice invoice, out string fingerprint) => CreateDraft(invoice, AuditActions.Created, out fingerprint);

    /// <summary>Legt den Entwurf an und protokolliert <paramref name="action"/> mit allen gesetzten Feldern.</summary>
    /// <param name="source">Bei Kopien und Rechnungen aus einem Angebot: Nummer der Vorlage (im Protokoll).</param>
    /// <param name="sourceField">Feld des Protokolls für <paramref name="source"/>.</param>
    private long CreateDraft(Invoice invoice, string action, out string fingerprint, string? source = null, string sourceField = "Source")
    {
        using var c = db.Open();
        using var tx = db.BeginWrite(c);
        var row = ToRow(invoice with { Status = InvoiceStatus.Draft, CreatedAt = DateTimeOffset.Now });
        var id = c.ExecuteScalar<long>(Sql.InsertReturningId($"""
            INSERT INTO {Sql.Invoices} ({string.Join(", ", HeaderColumns)}, status, created_at)
            VALUES ({string.Join(", ", HeaderColumns.Select(Param))}, 'Draft', @CreatedAt)
            """), row, tx);
        InsertLines(c, tx, id, invoice.Lines);
        var created = Get(c, tx, id)!;
        fingerprint = Fingerprint(created);
        IReadOnlyList<AuditChange> changes = source is null
            ? Changes(null, created)
            : [new AuditChange(sourceField, null, source), .. Changes(null, created)];
        AuditLog.Write(db, c, tx, AuditEntity.Invoice, id, AuditLabel(created), action, changes);
        tx.Commit();
        return id;
    }

    /// <summary>Bezeichnung einer Rechnung im Protokoll.</summary>
    internal static string AuditLabel(Invoice invoice) => invoice.Number ?? "Entwurf ohne Nummer";

    /// <summary>Felder, die das Protokoll bei Rechnungen nicht als Änderung führt (Status, Zeitstempel, Finalisierungsdaten).</summary>
    private static readonly string[] AuditIgnored =
        ["Id", "Status", "CreatedAt", "FinalizedAt", "SentAt", "SenderSnapshot", "PdfPath", "PdfSha256", "RecipientId", "Recipient.Id",
         "Recipient.DefaultContact", // Spiegel von ContactPerson (die Maske überträgt den Ansprechpartner), sonst doppelt
         "Recipient.RowVersion", "ApprovedFingerprint", // RecipientId: interne Verknüpfung, Kundennummer und Name stehen im Protokoll
         "OfferId"]; // interne Verknüpfung; beim Anlegen aus einem Angebot steht dessen Nummer im Protokoll (OfferNumber)

    private static IReadOnlyList<AuditChange> Changes(Invoice? before, Invoice? after) => AuditDiff.Changes(before, after, AuditIgnored);

    /// <summary>
    /// Überschreibt Kopf und Positionen eines Entwurfs. Art, Bezug und Storno-Kennzeichen (<see cref="Invoice.Kind"/>,
    /// <see cref="Invoice.CorrectedInvoiceId"/>, <see cref="Invoice.IsCancellation"/>) werden nur beim Anlegen gesetzt
    /// und hier nicht geändert.
    /// <para>
    /// Mehrbenutzerbetrieb: Mit <paramref name="expectedFingerprint"/> (<see cref="Fingerprint"/> des zuletzt geladenen
    /// bzw. gespeicherten Stands) wird innerhalb der Schreibsperre geprüft, ob der Entwurf inzwischen in einer anderen
    /// Sitzung geändert wurde.
    /// </para>
    /// </summary>
    /// <param name="expectedFingerprint">Erwarteter Stand; <c>null</c> überspringt den Vergleich.</param>
    /// <returns><see cref="Fingerprint"/> des gespeicherten Stands (für das nächste Speichern).</returns>
    /// <exception cref="ConcurrencyConflictException">Der Entwurf wurde inzwischen geändert; nichts gespeichert.</exception>
    /// <exception cref="RecordDeletedException">Der Entwurf wurde gelöscht.</exception>
    /// <exception cref="InvoiceLockedException">Der Entwurf wurde inzwischen finalisiert.</exception>
    public string UpdateDraft(Invoice invoice, string? expectedFingerprint = null)
    {
        var fingerprint = "";
        Execute(() =>
        {
            using var c = db.Open();
            using var tx = db.BeginWrite(c);
            EnsureDraft(c, tx, invoice.Id);
            var before = Get(c, tx, invoice.Id)!;
            if (expectedFingerprint is not null && Fingerprint(before) != expectedFingerprint)
                throw new ConcurrencyConflictException("Der Entwurf wurde inzwischen in einer anderen Sitzung geändert.");
            var row = ToRow(invoice);
            c.Execute($"UPDATE {Sql.Invoices} SET {string.Join(", ", UpdateColumns.Select(col => $"{col} = {Param(col)}"))} WHERE id = @Id;", row, tx);
            c.Execute($"DELETE FROM {Sql.InvoiceLines} WHERE invoice_id = @Id;", new { invoice.Id }, tx);
            InsertLines(c, tx, invoice.Id, invoice.Lines);
            var after = WithdrawStaleApproval(c, tx, Get(c, tx, invoice.Id)!);
            fingerprint = Fingerprint(after);
            // ohne Unterschied kein Eintrag (Speichern eines unveränderten Entwurfs)
            if (Changes(before, after) is { Count: > 0 } changes)
                AuditLog.Write(db, c, tx, AuditEntity.Invoice, invoice.Id, AuditLabel(after), AuditActions.Updated, changes);
            tx.Commit();
        }, invoice.Number);
        return fingerprint;
    }

    public void DeleteDraft(long id)
    {
        Execute(() =>
        {
            using var c = db.Open();
            using var tx = db.BeginWrite(c);
            EnsureDraft(c, tx, id);
            var before = Get(c, tx, id)!;
            c.Execute($"DELETE FROM {Sql.Invoices} WHERE id = @id;", new { id }, tx);
            // Inhalt des gelöschten Entwurfs bleibt im Protokoll nachvollziehbar
            AuditLog.Write(db, c, tx, AuditEntity.Invoice, id, AuditLabel(before), AuditActions.Deleted, Changes(before, null));
            tx.Commit();
        });
    }

    /// <summary>
    /// Neuer Entwurf als Kopie (ohne Nummer, mit neuem Datum). Korrekturen werden nicht dupliziert. Ein Angebot bleibt
    /// ein Angebot; seine Gültigkeit verschiebt sich mit dem Datum.
    /// </summary>
    public long Duplicate(long id, DateOnly invoiceDate)
    {
        var src = Get(id) ?? throw new KeyNotFoundException($"Rechnung {id} nicht gefunden.");
        if (src.Kind == InvoiceKind.Correction)
            throw new InvalidOperationException("Korrekturen und Stornos können nicht dupliziert werden.");
        return CreateDraft(src with
        {
            Id = 0, Number = null, InvoiceDate = invoiceDate, SenderSnapshot = null,
            FinalizedAt = null, SentAt = null, PdfPath = null, PdfSha256 = null,
            ValidUntil = src.ValidUntil is { } validUntil ? invoiceDate.AddDays(validUntil.DayNumber - src.InvoiceDate.DayNumber) : null,
            OfferId = null, Offer = null, OfferDecision = OfferDecision.None, // die Kopie stammt nicht aus dem Angebot
            ReviewStatus = ReviewStatus.None, ApprovedFingerprint = null, ReviewNote = null,
        }, AuditActions.Duplicated, out _, AuditLabel(src));
    }

    /// <summary>
    /// Neuer Entwurf einer Teilkorrektur bzw. eines Stornos (<paramref name="cancellation"/>) mit festem Bezug auf eine
    /// finalisierte Rechnung. Positionen werden übernommen; Zahlungsbedingungen werden durch den Erstattungshinweis ersetzt.
    /// </summary>
    public long CreateCorrection(long originalId, DateOnly invoiceDate, bool cancellation = false)
    {
        var src = Get(originalId) ?? throw new KeyNotFoundException($"Rechnung {originalId} nicht gefunden.");
        if (src.DocumentType != DocumentType.Invoice)
            throw new InvalidOperationException("Ein Angebot kann nicht korrigiert oder storniert werden.");
        if (src.Status == InvoiceStatus.Draft)
            throw new InvalidOperationException("Ein Entwurf kann nicht korrigiert werden – bitte direkt bearbeiten.");
        if (src.Kind == InvoiceKind.Correction)
            throw new InvalidOperationException("Eine Korrektur bzw. ein Storno kann nicht erneut korrigiert werden.");
        var state = CorrectionStateOf(originalId);
        if (state is CorrectionState.Cancelled or CorrectionState.FullyCorrected)
            throw new InvalidOperationException($"Rechnung {src.Number} ist bereits vollständig storniert bzw. korrigiert.");
        if (cancellation && state != CorrectionState.None)
            throw new InvalidOperationException($"Rechnung {src.Number} wurde bereits teilweise korrigiert – ein Storno ist nicht mehr möglich. " +
                                                "Bitte den Restbetrag per Rechnungskorrektur ausgleichen.");
        return CreateDraft(src with
        {
            Id = 0, Kind = InvoiceKind.Correction, Number = null, InvoiceDate = invoiceDate,
            CorrectedInvoiceId = originalId, IsCancellation = cancellation,
            CorrectedInvoiceNumber = src.Number, CorrectedInvoiceDate = src.InvoiceDate, OfferId = null, Offer = null,
            ReviewStatus = ReviewStatus.None, ApprovedFingerprint = null, ReviewNote = null,
            PaymentTerms = CorrectionTexts.RefundNote, DueDate = null, // Zahlungsziel gilt nicht für die Korrektur
            FreeText = null, // z. B. „Vielen Dank für Ihren Auftrag“ passt nicht zu einer Korrektur
            SenderSnapshot = null, FinalizedAt = null, SentAt = null, PdfPath = null, PdfSha256 = null,
        }, cancellation ? AuditActions.CancellationCreated : AuditActions.CorrectionCreated, out _);
    }

    /// <summary>Leerer Entwurf einer Korrektur zu einer Rechnung aus dem Altsystem (Nummer/Datum frei, ohne Betragsprüfung).</summary>
    public long CreateExternalCorrection(long senderId, DateOnly invoiceDate, PriceMode priceMode = PriceMode.Gross) => CreateDraft(new Invoice
    {
        Kind = InvoiceKind.Correction, SenderId = senderId, InvoiceDate = invoiceDate, ServiceDate = invoiceDate, PriceMode = priceMode,
        PaymentTerms = CorrectionTexts.RefundNote,
    }, AuditActions.ExternalCorrectionCreated, out _);

    /// <summary>Finalisierte/versendete Korrekturen und Stornos einer Rechnung (Entwürfe zählen nicht).</summary>
    public IReadOnlyList<Invoice> FinalCorrectionsOf(long originalId)
    {
        using var c = db.Open();
        return FinalCorrectionsOf(c, null, originalId);
    }

    private List<Invoice> FinalCorrectionsOf(DbConnection c, IDbTransaction? tx, long originalId)
    {
        var ids = c.Query<long>($"SELECT id FROM {Sql.Invoices} WHERE corrected_invoice_id = @originalId AND status <> 'Draft' ORDER BY id;",
            new { originalId }, tx).ToList();
        return ids.Select(id => Get(c, tx, id)!).ToList();
    }

    /// <summary>Korrekturstand einer Rechnung.</summary>
    public CorrectionState CorrectionStateOf(long originalId)
    {
        using var c = db.Open();
        var row = c.QuerySingle<(long Count, long Cancelled, string? Total)>($"""
            SELECT CAST(COUNT(*) AS bigint), CAST(COALESCE(MAX(x.is_cancellation), 0) AS bigint), (SELECT gross_total FROM {Sql.Invoices} WHERE id = @originalId)
            FROM {Sql.Invoices} x WHERE x.corrected_invoice_id = @originalId AND x.status <> 'Draft';
            """, new { originalId });
        // Korrekturbeträge neu berechnet (nicht die gespeicherten); nur nötig, wenn weder „keine“ noch „storniert“ feststeht
        var corrected = row.Count == 0 || row.Cancelled == 1
            ? 0m
            : FinalCorrectionsOf(c, null, originalId).Sum(i => InvoiceCalculator.Calculate(i).GrossTotal);
        return CorrectionRules.StateOf(row.Count, row.Cancelled == 1, DbText.Dec(row.Total ?? "0"), corrected);
    }

    /// <summary>Meldung, wenn eine prüfpflichtige Rechnung nicht freigegeben ist.</summary>
    public const string NotApprovedMessage =
        "Die Rechnung ist nicht freigegeben. Bei dieser Absendefirma muss eine Rechnung vor dem Finalisieren geprüft und " +
        "freigegeben werden (nach jeder Änderung erneut).";

    // ------------------------------------------------------------------ Statuswechsel

    /// <summary>
    /// Setzt einen Entwurf auf „finalisiert“. Wird vom Finalisieren-Ablauf aufgerufen, nachdem die
    /// Rechnung geprüft und PDF/A-3 + XML erzeugt wurden.
    /// <para>
    /// Läuft in einer IMMEDIATE-Transaktion (Schreibsperre ab dem ersten Befehl): Zwischen Lesen und Sperren kann keine
    /// andere Sitzung schreiben. Darin wird geprüft, dass der Entwurf noch dem Stand <paramref name="expectedFingerprint"/>
    /// (<see cref="Fingerprint"/> des Stands, aus dem das PDF erzeugt wurde) entspricht, und bei Korrekturen die
    /// Betragsgrenze (<see cref="CorrectionRules.ValidateBalance"/>) erneut geprüft. Abweichungen →
    /// <see cref="FinalizeConflictException"/>, es wird nichts geändert.
    /// </para>
    /// </summary>
    /// <param name="pdfPath">Relativer Ablagepfad; <c>null</c>, wenn das PDF nur in der Datenbank liegt.</param>
    /// <param name="expectedFingerprint">Erwarteter Stand; <c>null</c> überspringt den Vergleich.</param>
    /// <param name="pdf">
    /// Das PDF, in derselben Transaktion gespeichert (nur bei <see cref="SqlDialect.SupportsPdfStorage"/>, sonst
    /// <see cref="NotSupportedException"/>); <c>null</c> speichert keins.
    /// </param>
    /// <param name="requireApproval">
    /// Prüfung vorgeschrieben (Absendefirma): nur eine freigegebene, seitdem unveränderte Rechnung wird gesperrt.
    /// </param>
    public void MarkFinalized(long id, SenderCompany senderSnapshot, string? pdfPath, string pdfSha256, DateTimeOffset finalizedAt,
        string? expectedFingerprint = null, byte[]? pdf = null, bool requireApproval = false)
    {
        if (pdf is not null && !Sql.SupportsPdfStorage)
            throw new NotSupportedException("Diese Datenbank speichert keine PDFs.");
        string? number = null;
        Execute(() =>
        {
            using var c = db.Open();
            using var tx = db.BeginWrite(c); // Schreibsperre sofort (SQLite: BEGIN IMMEDIATE)
            EnsureDraft(c, tx, id);
            var current = Get(c, tx, id)!;
            number = current.Number;
            if (string.IsNullOrWhiteSpace(number))
                throw new InvalidOperationException("Ohne Rechnungsnummer kann nicht finalisiert werden.");
            if (expectedFingerprint is not null && Fingerprint(current) != expectedFingerprint)
                throw new FinalizeConflictException(
                    "Der Entwurf wurde während des Finalisierens geändert (z. B. in einer anderen Sitzung). Bitte prüfen und erneut finalisieren.");
            if (requireApproval && current.DocumentType == DocumentType.Invoice && !IsApproved(current))
                throw new FinalizeConflictException(NotApprovedMessage);
            if (current.Kind == InvoiceKind.Correction && current.CorrectedInvoiceId is long originalId
                && Get(c, tx, originalId) is { } original
                && CorrectionRules.ValidateBalance(current, original, FinalCorrectionsOf(c, tx, originalId)) is { Count: > 0 } conflicts)
                throw new FinalizeConflictException(string.Join(" ", conflicts.Select(i => i.Message)));
            try
            {
                if (pdf is not null)
                    c.Execute($"INSERT INTO {Sql.InvoiceDocuments} (invoice_id, pdf) VALUES (@id, @pdf);", new { id, pdf }, tx);
                c.Execute($"""
                    UPDATE {Sql.Invoices} SET status = 'Finalized', sender_snapshot = @snapshot, pdf_path = @pdfPath,
                                        pdf_sha256 = @pdfSha256, finalized_at = @finalizedAt
                    WHERE id = @id;
                    """, new { id, snapshot = DbText.ToJson(senderSnapshot), pdfPath, pdfSha256, finalizedAt = DbText.Time(finalizedAt) }, tx);
                if (current.DocumentType == DocumentType.Invoice) WriteTotals(c, tx, id, current); // Auswertungen nur für Rechnungen
            }
            catch (DbException ex) when (Sql.IsDuplicatePdfPath(ex))
            {
                throw new DuplicatePdfPathException(pdfPath ?? "", ex);
            }
            AuditLog.Write(db, c, tx, AuditEntity.Invoice, id, AuditLabel(current), AuditActions.Finalized,
            [
                new("GrossTotal", null, DbText.Dec(InvoiceCalculator.Calculate(current).GrossTotal)),
                new("PdfSha256", null, pdfSha256),
                new("PdfPath", null, pdfPath),
                new("PdfInDatabase", null, pdf is null ? "false" : "true"),
            ]);
            tx.Commit();
        }, () => number);
    }

    /// <summary>
    /// Summen je Steuergruppe (Tabelle <c>invoice_totals</c>) – mit dem Rechenkern, also genau wie auf der PDF. Für
    /// Auswertungen (Sicht <c>v_rechnungssummen</c>); unveränderlich wie die Rechnung.
    /// </summary>
    private void WriteTotals(DbConnection c, IDbTransaction tx, long id, Invoice invoice)
    {
        foreach (var t in InvoiceCalculator.Calculate(invoice).TaxBreakdowns)
            c.Execute($"""
                INSERT INTO {Sql.InvoiceTotals} (invoice_id, tax_category, tax_rate, net, tax, gross)
                VALUES (@id, @category, @rate, @net, @tax, @gross);
                """,
                new
                {
                    id, category = t.Category.ToString(), rate = DbText.Dec(t.Rate),
                    net = DbText.Dec(t.Net), tax = DbText.Dec(t.Tax), gross = DbText.Dec(t.Gross),
                }, tx);
    }

    /// <summary>
    /// Ergänzt die Summen je Steuergruppe für finalisierte Rechnungen, die noch keine haben (vor Schema 7 finalisiert).
    /// Läuft beim Start; mehrere Sitzungen gleichzeitig sind unschädlich (wer zuerst schreibt, gewinnt – die anderen
    /// überspringen die Rechnung). Liefert die Zahl der ergänzten Rechnungen.
    /// </summary>
    public int CompleteTotals()
    {
        List<long> missing;
        using (var c = db.Open())
            missing = c.Query<long>($"""
                SELECT i.id FROM {Sql.Invoices} i
                WHERE i.status <> 'Draft' AND i.document_type = 'Invoice'
                  AND NOT EXISTS (SELECT 1 FROM {Sql.InvoiceTotals} t WHERE t.invoice_id = i.id);
                """).ToList();
        var done = 0;
        foreach (var invoice in GetMany(missing).Values)
        {
            using var c = db.Open();
            using var tx = db.BeginWrite(c);
            if (c.ExecuteScalar<long>($"SELECT COUNT(*) FROM {Sql.InvoiceTotals} WHERE invoice_id = @id;", new { id = invoice.Id }, tx) > 0)
                continue;
            try
            {
                WriteTotals(c, tx, invoice.Id, invoice);
                tx.Commit();
                done++;
            }
            catch (DbException) when (HasTotals(invoice.Id))
            {
                // eine andere Sitzung war schneller
            }
        }
        return done;
    }

    private bool HasTotals(long id)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>($"SELECT COUNT(*) FROM {Sql.InvoiceTotals} WHERE invoice_id = @id;", new { id }) > 0;
    }

    /// <summary>
    /// Protokolliert, dass die Ablagedatei einer finalisierten Rechnung aus dem PDF der Datenbank wiederhergestellt wurde
    /// (die Datei selbst schreibt der Workflow).
    /// </summary>
    public void RecordFileRestored(long id, string path)
    {
        using var c = db.Open();
        using var tx = db.BeginWrite(c);
        var invoice = Get(c, tx, id) ?? throw new RecordDeletedException("Die Rechnung existiert nicht.");
        AuditLog.Write(db, c, tx, AuditEntity.Invoice, id, AuditLabel(invoice), AuditActions.FileRestored, [new("PdfPath", null, path)]);
        tx.Commit();
    }

    /// <summary>Die Datenbank kann Rechnungs-PDFs speichern (SQL Server; SQLite legt sie nur als Datei ab).</summary>
    public bool SupportsPdfStorage => Sql.SupportsPdfStorage;

    /// <summary>In der Datenbank gespeichertes PDF der Rechnung oder <c>null</c> (keins gespeichert bzw. nicht unterstützt).</summary>
    public byte[]? GetPdf(long id)
    {
        if (!Sql.SupportsPdfStorage) return null;
        using var c = db.Open();
        return c.ExecuteScalar<byte[]?>($"SELECT pdf FROM {Sql.InvoiceDocuments} WHERE invoice_id = @id;", new { id });
    }

    /// <summary>Manueller Marker „versendet“ (nur von „finalisiert“ aus).</summary>
    public void MarkSent(long id, DateTimeOffset sentAt)
    {
        Execute(() =>
        {
            using var c = db.Open();
            using var tx = db.BeginWrite(c);
            var n = c.Execute($"UPDATE {Sql.Invoices} SET status = 'Sent', sent_at = @sentAt WHERE id = @id AND status = 'Finalized';",
                new { id, sentAt = DbText.Time(sentAt) }, tx);
            if (n == 0) throw new InvalidOperationException("Nur finalisierte Rechnungen können als versendet markiert werden.");
            AuditLog.Write(db, c, tx, AuditEntity.Invoice, id, AuditLabel(Get(c, tx, id)!), AuditActions.Sent,
                [new("SentAt", null, DbText.Time(sentAt))]);
            tx.Commit();
        });
    }

    // ------------------------------------------------------------------ Lesen

    public Invoice? Get(long id)
    {
        using var c = db.Open();
        return Get(c, null, id);
    }

    private Invoice? Get(DbConnection c, IDbTransaction? tx, long id)
    {
        var row = c.QuerySingleOrDefault<InvoiceRow>($"{SelectWithOffer(Sql)} WHERE i.id = @id;", new { id }, tx);
        if (row is null) return null;
        var lines = c.Query<LineRow>($"SELECT {LineColumns} FROM {Sql.InvoiceLines} WHERE invoice_id = @id ORDER BY position;", new { id }, tx);
        return FromRow(row, lines.Select(FromRow).ToList());
    }

    /// <summary>
    /// Mehrere Rechnungen inkl. Positionen mit einer Verbindung und zwei Abfragen (z. B. für den Listenexport statt
    /// <see cref="Get(long)"/> je Zeile). Nicht vorhandene Ids fehlen im Ergebnis.
    /// </summary>
    public IReadOnlyDictionary<long, Invoice> GetMany(IEnumerable<long> ids)
    {
        // Ids als ein JSON-Parameter: keine Obergrenze für die Anzahl der SQL-Parameter
        var json = DbText.ToJson(ids.Distinct().ToArray())!;
        using var c = db.Open();
        var rows = c.Query<InvoiceRow>($"{SelectWithOffer(Sql)} WHERE i.id IN ({Sql.JsonArrayValues("@json")});", new { json }).ToList();
        var lines = c.Query<LineRow>(
                $"SELECT {LineColumns} FROM {Sql.InvoiceLines} WHERE invoice_id IN ({Sql.JsonArrayValues("@json")}) ORDER BY invoice_id, position;",
                new { json })
            .ToLookup(l => l.InvoiceId, FromRow);
        return rows.ToDictionary(r => r.Id, r => FromRow(r, lines[r.Id].ToList()));
    }

    /// <summary>
    /// Prüfsumme des gespeicherten Stands einer Rechnung (SHA-256 über die JSON-Darstellung aller Felder und Positionen).
    /// <see cref="MarkFinalized"/> vergleicht sie, damit nur der Stand gesperrt wird, aus dem PDF und Hash erzeugt wurden.
    /// </summary>
    public static string Fingerprint(Invoice invoice) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(DbText.ToJson(invoice)!)));

    /// <summary>
    /// Rechnungsliste, neueste zuerst; <paramref name="limit"/> &lt; 0 = alle (Export). <paramref name="search"/>: alle
    /// Wörter müssen vorkommen (Kopfdaten, Empfänger, Positionen, Datum, Betrag – siehe <see cref="InvoiceSearch"/>).
    /// Nur Belege der <paramref name="documentType"/> (Vorgabe: Rechnungen; <c>null</c> = Rechnungen und Angebote);
    /// <paramref name="reviewStatus"/> filtert Entwürfe nach Prüfstatus, <paramref name="offerState"/> erstellte Angebote
    /// nach ihrem Stand (wie in der Liste angezeigt: „abgerechnet“ vor der Entscheidung des Kunden).
    /// </summary>
    public IReadOnlyList<InvoiceSummary> List(InvoiceStatus? status = null, long? senderId = null, string? search = null, int limit = 500,
        long? recipientId = null, DocumentType? documentType = DocumentType.Invoice, ReviewStatus? reviewStatus = null,
        OfferListState? offerState = null)
    {
        using var c = db.Open();
        var args = new DynamicParameters(new
        {
            status = status?.ToString(), senderId, recipientId, limit = SqlDialect.LimitValue(limit), documentType = documentType?.ToString(),
            review = reviewStatus?.ToString(),
        });
        // „abgerechnet“: aus dem Angebot ist eine Rechnung finalisiert (abgeleitet, siehe IsOfferBilled)
        var billed = $"EXISTS (SELECT 1 FROM {Sql.Invoices} b WHERE b.offer_id = i.id AND b.status <> 'Draft')";
        const string createdOffer = "\n  AND i.document_type = 'Offer' AND i.status <> 'Draft'";
        var offerCondition = offerState switch
        {
            OfferListState.Billed => $"{createdOffer} AND {billed}",
            OfferListState.Accepted => $"{createdOffer} AND i.offer_decision = 'Accepted' AND NOT {billed}",
            OfferListState.Rejected => $"{createdOffer} AND i.offer_decision = 'Rejected' AND NOT {billed}",
            _ => "",
        };
        var searchCondition = InvoiceSearch.Condition(Sql, InvoiceSearch.Parse(search), args);
        // Korrekturstand aller Rechnungen in einem Durchgang (statt drei Unterabfragen je Zeile)
        return c.Query<SummaryRow>($"""
                SELECT i.*,
                       COALESCE(x.correction_count, 0) AS correction_count,
                       COALESCE(x.cancelled, 0) AS cancelled,
                       x.corrected_totals,
                       CASE WHEN i.document_type = 'Offer' AND {billed} THEN 1 ELSE 0 END AS offer_billed
                FROM {Sql.Invoices} i
                LEFT JOIN (SELECT corrected_invoice_id, COUNT(*) AS correction_count, MAX(is_cancellation) AS cancelled,
                                  {Sql.GroupConcat("gross_total", ";")} AS corrected_totals
                           FROM {Sql.Invoices}
                           WHERE corrected_invoice_id IS NOT NULL AND status <> 'Draft'
                           GROUP BY corrected_invoice_id) x ON x.corrected_invoice_id = i.id
                WHERE (@documentType IS NULL OR i.document_type = @documentType)
                  AND (@status IS NULL OR i.status = @status)
                  AND (@review IS NULL OR i.review_status = @review)
                  AND (@senderId IS NULL OR i.sender_id = @senderId)
                  AND (@recipientId IS NULL OR i.recipient_id = @recipientId){offerCondition}{searchCondition}
                ORDER BY i.invoice_date DESC, i.id DESC
                {Sql.Limit("@limit")};
                """, args)
            .Select(ToSummary)
            .ToList();
    }

    /// <summary>
    /// Prüft, ob die Nummer für die Absendefirma schon in einem nicht-Entwurf derselben Belegart vergeben ist (Angebote
    /// haben einen eigenen Nummernkreis).
    /// </summary>
    public bool NumberExists(long senderId, string number, DocumentType documentType = DocumentType.Invoice)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>($"""
            SELECT CAST(COUNT(*) AS bigint) FROM {Sql.Invoices}
            WHERE sender_id = @senderId AND document_type = @documentType AND number = @number AND status <> 'Draft';
            """, new { senderId, number = number.Trim(), documentType = documentType.ToString() }) > 0;
    }

    /// <summary>
    /// Nummer der nicht-Entwurfsrechnung, der der Ablagepfad (ohne Groß-/Kleinschreibung, wie unter Windows) zugeordnet
    /// ist, oder <c>null</c>. Verschiedene Nummern können denselben Dateinamen ergeben (z. B. „A/1“ und „A_1“).
    /// </summary>
    /// <param name="exceptId">Diese Rechnung nicht berücksichtigen (0 = keine).</param>
    public string? PdfPathOwner(string pdfPath, long exceptId = 0)
    {
        using var c = db.Open();
        return c.QueryFirstOrDefault<string?>(
            $"SELECT number FROM {Sql.Invoices} WHERE pdf_path = {Sql.NoCase("@pdfPath")} AND status <> 'Draft' AND id <> @exceptId ORDER BY id {Sql.Limit("1")};",
            new { pdfPath, exceptId });
    }

    // ------------------------------------------------------------------ Intern

    private void EnsureDraft(DbConnection c, IDbTransaction tx, long id)
    {
        var status = c.ExecuteScalar<string?>($"SELECT status FROM {Sql.Invoices} WHERE id = @id;", new { id }, tx)
                     ?? throw new RecordDeletedException("Der Entwurf existiert nicht mehr (z. B. in einer anderen Sitzung gelöscht).");
        if (status != nameof(InvoiceStatus.Draft))
            throw new InvoiceLockedException("Die Rechnung ist finalisiert und kann nicht mehr geändert werden.");
    }

    private void InsertLines(DbConnection c, IDbTransaction tx, long invoiceId, IReadOnlyList<InvoiceLine> lines)
    {
        if (lines.Count > Invoice.MaxLines)
            throw new ArgumentException($"Höchstens {Invoice.MaxLines} Positionen.", nameof(lines));
        for (int i = 0; i < lines.Count; i++)
        {
            c.Execute($"""
                INSERT INTO {Sql.InvoiceLines} (invoice_id, position, name, description, quantity, unit_key, gross_unit_price,
                                           tax_category, tax_rate, exemption_reason)
                VALUES (@invoiceId, @position, @Name, @Description, @Quantity, @UnitKey, @UnitPrice,
                        @TaxCategory, @TaxRate, @ExemptionReason);
                """, LineParameters(invoiceId, i + 1, lines[i]), tx);
        }
    }

    private void Execute(Action action, string? number = null) => Execute(action, () => number);

    private void Execute(Action action, Func<string?> number)
    {
        try
        {
            action();
        }
        catch (DbException ex) when (Sql.IsLocked(ex))
        {
            throw new InvoiceLockedException("Die Rechnung ist finalisiert und kann nicht mehr geändert werden.", ex);
        }
        catch (DbException ex) when (Sql.IsDuplicateNumber(ex))
        {
            throw new DuplicateInvoiceNumberException(number() ?? "", ex);
        }
    }
}
