using System.Data;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data;

/// <summary>Kurzinfo für die Rechnungsliste.</summary>
public sealed record InvoiceSummary(
    long Id, InvoiceStatus Status, InvoiceKind Kind, long SenderId, string? Number,
    string RecipientName, DateOnly InvoiceDate, decimal GrossTotal, DateTimeOffset? SentAt,
    bool IsCancellation = false, string? CorrectedInvoiceNumber = null, CorrectionState CorrectionState = CorrectionState.None,
    string? CustomerNumber = null);

/// <summary>Zuletzt verwendete Position (Vorschlagsliste, kein Artikelstamm).</summary>
/// <param name="PriceMode">Preisart der Rechnung, aus der die Position stammt (Vorschläge nur aus derselben Preisart).</param>
public sealed record LineSuggestion(string Name, string? Description, string UnitKey, decimal UnitPrice,
    TaxCategory TaxCategory, decimal TaxRate, string? ExemptionReason, PriceMode PriceMode = PriceMode.Gross);

public sealed class InvoiceRepository(Database db)
{
    // ------------------------------------------------------------------ Entwürfe

    public long CreateDraft(Invoice invoice)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        var row = ToRow(invoice with { Status = InvoiceStatus.Draft, CreatedAt = DateTimeOffset.Now });
        var id = c.ExecuteScalar<long>($"""
            INSERT INTO invoices ({string.Join(", ", HeaderColumns)}, status, created_at)
            VALUES ({string.Join(", ", HeaderColumns.Select(Param))}, 'Draft', @CreatedAt)
            RETURNING id;
            """, row, tx);
        InsertLines(c, tx, id, invoice.Lines);
        tx.Commit();
        return id;
    }

    /// <summary>
    /// Überschreibt Kopf und Positionen eines Entwurfs. Art, Bezug und Storno-Kennzeichen (<see cref="Invoice.Kind"/>,
    /// <see cref="Invoice.CorrectedInvoiceId"/>, <see cref="Invoice.IsCancellation"/>) werden nur beim Anlegen gesetzt
    /// und hier nicht geändert.
    /// </summary>
    public void UpdateDraft(Invoice invoice)
    {
        Execute(() =>
        {
            using var c = db.Open();
            using var tx = c.BeginTransaction();
            EnsureDraft(c, tx, invoice.Id);
            var row = ToRow(invoice);
            c.Execute($"UPDATE invoices SET {string.Join(", ", UpdateColumns.Select(col => $"{col} = {Param(col)}"))} WHERE id = @Id;", row, tx);
            c.Execute("DELETE FROM invoice_lines WHERE invoice_id = @Id;", new { invoice.Id }, tx);
            InsertLines(c, tx, invoice.Id, invoice.Lines);
            tx.Commit();
        }, invoice.Number);
    }

    public void DeleteDraft(long id)
    {
        Execute(() =>
        {
            using var c = db.Open();
            using var tx = c.BeginTransaction();
            EnsureDraft(c, tx, id);
            c.Execute("DELETE FROM invoices WHERE id = @id;", new { id }, tx);
            tx.Commit();
        });
    }

    /// <summary>Neuer Entwurf als Kopie (ohne Nummer, mit neuem Rechnungsdatum). Korrekturen werden nicht dupliziert.</summary>
    public long Duplicate(long id, DateOnly invoiceDate)
    {
        var src = Get(id) ?? throw new KeyNotFoundException($"Rechnung {id} nicht gefunden.");
        if (src.Kind == InvoiceKind.Correction)
            throw new InvalidOperationException("Korrekturen und Stornos können nicht dupliziert werden.");
        return CreateDraft(src with
        {
            Id = 0, Number = null, InvoiceDate = invoiceDate, SenderSnapshot = null,
            FinalizedAt = null, SentAt = null, PdfPath = null, PdfSha256 = null,
        });
    }

    /// <summary>
    /// Neuer Entwurf einer Teilkorrektur bzw. eines Stornos (<paramref name="cancellation"/>) mit festem Bezug auf eine
    /// finalisierte Rechnung. Positionen werden übernommen; Zahlungsbedingungen werden durch den Erstattungshinweis ersetzt.
    /// </summary>
    public long CreateCorrection(long originalId, DateOnly invoiceDate, bool cancellation = false)
    {
        var src = Get(originalId) ?? throw new KeyNotFoundException($"Rechnung {originalId} nicht gefunden.");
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
            CorrectedInvoiceNumber = src.Number, CorrectedInvoiceDate = src.InvoiceDate,
            PaymentTerms = CorrectionTexts.RefundNote, DueDate = null, // Zahlungsziel gilt nicht für die Korrektur
            FreeText = null, // z. B. „Vielen Dank für Ihren Auftrag“ passt nicht zu einer Korrektur
            SenderSnapshot = null, FinalizedAt = null, SentAt = null, PdfPath = null, PdfSha256 = null,
        });
    }

    /// <summary>Leerer Entwurf einer Korrektur zu einer Rechnung aus dem Altsystem (Nummer/Datum frei, ohne Betragsprüfung).</summary>
    public long CreateExternalCorrection(long senderId, DateOnly invoiceDate, PriceMode priceMode = PriceMode.Gross) => CreateDraft(new Invoice
    {
        Kind = InvoiceKind.Correction, SenderId = senderId, InvoiceDate = invoiceDate, ServiceDate = invoiceDate, PriceMode = priceMode,
        PaymentTerms = CorrectionTexts.RefundNote,
    });

    /// <summary>Finalisierte/versendete Korrekturen und Stornos einer Rechnung (Entwürfe zählen nicht).</summary>
    public IReadOnlyList<Invoice> FinalCorrectionsOf(long originalId)
    {
        using var c = db.Open();
        return FinalCorrectionsOf(c, null, originalId);
    }

    private static List<Invoice> FinalCorrectionsOf(SqliteConnection c, IDbTransaction? tx, long originalId)
    {
        var ids = c.Query<long>("SELECT id FROM invoices WHERE corrected_invoice_id = @originalId AND status <> 'Draft' ORDER BY id;",
            new { originalId }, tx).ToList();
        return ids.Select(id => Get(c, tx, id)!).ToList();
    }

    /// <summary>Korrekturstand einer Rechnung.</summary>
    public CorrectionState CorrectionStateOf(long originalId)
    {
        using var c = db.Open();
        var row = c.QuerySingle<(long Count, long Cancelled, string? Total)>("""
            SELECT COUNT(*), COALESCE(MAX(x.is_cancellation), 0), (SELECT gross_total FROM invoices WHERE id = @originalId)
            FROM invoices x WHERE x.corrected_invoice_id = @originalId AND x.status <> 'Draft';
            """, new { originalId });
        if (row.Count == 0) return CorrectionState.None;
        if (row.Cancelled == 1) return CorrectionState.Cancelled;
        var corrected = FinalCorrectionsOf(originalId).Sum(i => InvoiceCalculator.Calculate(i).GrossTotal);
        return corrected >= DbText.Dec(row.Total ?? "0") ? CorrectionState.FullyCorrected : CorrectionState.Partial;
    }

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
    /// <param name="expectedFingerprint">Erwarteter Stand; <c>null</c> überspringt den Vergleich.</param>
    public void MarkFinalized(long id, SenderCompany senderSnapshot, string pdfPath, string pdfSha256, DateTimeOffset finalizedAt,
        string? expectedFingerprint = null)
    {
        string? number = null;
        Execute(() =>
        {
            using var c = db.Open();
            using var tx = c.BeginTransaction(deferred: false); // BEGIN IMMEDIATE
            EnsureDraft(c, tx, id);
            var current = Get(c, tx, id)!;
            number = current.Number;
            if (string.IsNullOrWhiteSpace(number))
                throw new InvalidOperationException("Ohne Rechnungsnummer kann nicht finalisiert werden.");
            if (expectedFingerprint is not null && Fingerprint(current) != expectedFingerprint)
                throw new FinalizeConflictException(
                    "Der Entwurf wurde während des Finalisierens geändert (z. B. in einer anderen Sitzung). Bitte prüfen und erneut finalisieren.");
            if (current.Kind == InvoiceKind.Correction && current.CorrectedInvoiceId is long originalId
                && Get(c, tx, originalId) is { } original
                && CorrectionRules.ValidateBalance(current, original, FinalCorrectionsOf(c, tx, originalId)) is { Count: > 0 } conflicts)
                throw new FinalizeConflictException(string.Join(" ", conflicts.Select(i => i.Message)));
            try
            {
                c.Execute("""
                    UPDATE invoices SET status = 'Finalized', sender_snapshot = @snapshot, pdf_path = @pdfPath,
                                        pdf_sha256 = @pdfSha256, finalized_at = @finalizedAt
                    WHERE id = @id;
                    """, new { id, snapshot = DbText.ToJson(senderSnapshot), pdfPath, pdfSha256, finalizedAt = DbText.Time(finalizedAt) }, tx);
            }
            catch (SqliteException ex) when (SqliteErrors.IsDuplicatePdfPath(ex))
            {
                throw new DuplicatePdfPathException(pdfPath, ex);
            }
            tx.Commit();
        }, () => number);
    }

    /// <summary>Manueller Marker „versendet“ (nur von „finalisiert“ aus).</summary>
    public void MarkSent(long id, DateTimeOffset sentAt)
    {
        Execute(() =>
        {
            using var c = db.Open();
            var n = c.Execute("UPDATE invoices SET status = 'Sent', sent_at = @sentAt WHERE id = @id AND status = 'Finalized';",
                new { id, sentAt = DbText.Time(sentAt) });
            if (n == 0) throw new InvalidOperationException("Nur finalisierte Rechnungen können als versendet markiert werden.");
        });
    }

    // ------------------------------------------------------------------ Lesen

    public Invoice? Get(long id)
    {
        using var c = db.Open();
        return Get(c, null, id);
    }

    private static Invoice? Get(SqliteConnection c, IDbTransaction? tx, long id)
    {
        var row = c.QuerySingleOrDefault<InvoiceRow>("SELECT * FROM invoices WHERE id = @id;", new { id }, tx);
        if (row is null) return null;
        var lines = c.Query<LineRow>($"SELECT {LineColumns} FROM invoice_lines WHERE invoice_id = @id ORDER BY position;", new { id }, tx);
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
        var rows = c.Query<InvoiceRow>("SELECT * FROM invoices WHERE id IN (SELECT value FROM json_each(@json));", new { json }).ToList();
        var lines = c.Query<LineRow>(
                $"SELECT {LineColumns} FROM invoice_lines WHERE invoice_id IN (SELECT value FROM json_each(@json)) ORDER BY invoice_id, position;",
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

    /// <summary>Rechnungsliste, neueste zuerst; <paramref name="limit"/> &lt; 0 = alle (Export).</summary>
    public IReadOnlyList<InvoiceSummary> List(InvoiceStatus? status = null, long? senderId = null, string? search = null, int limit = 500)
    {
        using var c = db.Open();
        var pattern = string.IsNullOrWhiteSpace(search) ? null : DbText.LikeContains(search.Trim());
        // Korrekturstand aller Rechnungen in einem Durchgang (statt drei Unterabfragen je Zeile)
        return c.Query<SummaryRow>("""
                SELECT i.*,
                       COALESCE(x.correction_count, 0) AS correction_count,
                       COALESCE(x.cancelled, 0) AS cancelled,
                       x.corrected_totals
                FROM invoices i
                LEFT JOIN (SELECT corrected_invoice_id, COUNT(*) AS correction_count, MAX(is_cancellation) AS cancelled,
                                  group_concat(gross_total, ';') AS corrected_totals
                           FROM invoices
                           WHERE corrected_invoice_id IS NOT NULL AND status <> 'Draft'
                           GROUP BY corrected_invoice_id) x ON x.corrected_invoice_id = i.id
                WHERE (@status IS NULL OR i.status = @status)
                  AND (@senderId IS NULL OR i.sender_id = @senderId)
                  AND (@pattern IS NULL OR i.number LIKE @pattern ESCAPE '\'
                       OR json_extract(i.recipient, '$.Address.Name') LIKE @pattern ESCAPE '\'
                       OR json_extract(i.recipient, '$.CustomerNumber') LIKE @pattern ESCAPE '\')
                ORDER BY i.invoice_date DESC, i.id DESC
                LIMIT @limit;
                """, new { status = status?.ToString(), senderId, pattern, limit })
            .Select(r =>
            {
                var recipient = DbText.FromJson<Recipient>(r.Recipient)!;
                return new InvoiceSummary(r.Id, Enum.Parse<InvoiceStatus>(r.Status), Enum.Parse<InvoiceKind>(r.Kind), r.SenderId,
                    r.Number, recipient.Address.Name, DbText.Date(r.InvoiceDate)!.Value,
                    DbText.Dec(r.GrossTotal), DbText.Time(r.SentAt), r.IsCancellation != 0, r.CorrectedInvoiceNumber, StateOf(r),
                    recipient.CustomerNumber);
            })
            .ToList();
    }

    /// <summary>Prüft, ob die Nummer für die Absendefirma schon in einer nicht-Entwurfsrechnung vergeben ist.</summary>
    public bool NumberExists(long senderId, string number)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long>("SELECT COUNT(*) FROM invoices WHERE sender_id = @senderId AND number = @number AND status <> 'Draft';",
            new { senderId, number = number.Trim() }) > 0;
    }

    /// <summary>Ist der Ablagepfad bereits einer nicht-Entwurfsrechnung zugeordnet?</summary>
    public bool PdfPathInUse(string pdfPath) => PdfPathOwner(pdfPath) is not null;

    /// <summary>
    /// Nummer der nicht-Entwurfsrechnung, der der Ablagepfad (ohne Groß-/Kleinschreibung, wie unter Windows) zugeordnet
    /// ist, oder <c>null</c>. Verschiedene Nummern können denselben Dateinamen ergeben (z. B. „A/1“ und „A_1“).
    /// </summary>
    /// <param name="exceptId">Diese Rechnung nicht berücksichtigen (0 = keine).</param>
    public string? PdfPathOwner(string pdfPath, long exceptId = 0)
    {
        using var c = db.Open();
        return c.QueryFirstOrDefault<string?>(
            "SELECT number FROM invoices WHERE pdf_path = @pdfPath COLLATE NOCASE AND status <> 'Draft' AND id <> @exceptId LIMIT 1;",
            new { pdfPath, exceptId });
    }

    // ------------------------------------------------------------------ Wiederverwendung

    public IReadOnlyList<string> RecentPaymentTerms(int limit = 20) => RecentTexts("payment_terms", limit);

    public IReadOnlyList<string> RecentFreeTexts(int limit = 20) => RecentTexts("free_text", limit);

    /// <summary>
    /// Zuletzt verwendete Positionen ohne Wiederholungen, neueste zuerst, je Preisart bis zu <paramref name="limit"/>
    /// Einträge. Eindeutigkeit und Begrenzung erledigt die Datenbank (Fensterfunktionen), es werden nicht alle Positionen
    /// geladen.
    /// </summary>
    public IReadOnlyList<LineSuggestion> RecentLines(int limit = 30)
    {
        // Dezimaltexte ohne Nullen am Ende vergleichen ("10.50" = "10.5"), wie die decimal-Gleichheit der Vorschläge
        static string Number(string column) =>
            $"(CASE WHEN instr({column}, '.') > 0 THEN rtrim(rtrim({column}, '0'), '.') ELSE {column} END)";
        var newest = $"{DbText.Chronological("i.created_at")} DESC, i.id DESC, l.position";
        using var c = db.Open();
        return c.Query<SuggestionRow>($"""
                WITH lines AS (
                    SELECT {LineColumns}, i.price_mode, i.created_at, i.id AS invoice_order,
                           ROW_NUMBER() OVER (PARTITION BY l.name, l.description, l.unit_key, {Number("l.gross_unit_price")},
                                                           l.tax_category, {Number("l.tax_rate")}, l.exemption_reason, i.price_mode
                                              ORDER BY {newest}) AS occurrence
                    FROM invoice_lines l JOIN invoices i ON i.id = l.invoice_id
                ),
                distinct_lines AS (
                    SELECT *, ROW_NUMBER() OVER (PARTITION BY price_mode
                                                 ORDER BY {DbText.Chronological("created_at")} DESC, invoice_order DESC, position) AS suggestion_rank
                    FROM lines WHERE occurrence = 1
                )
                SELECT * FROM distinct_lines WHERE suggestion_rank <= @limit
                ORDER BY {DbText.Chronological("created_at")} DESC, invoice_order DESC, position;
                """, new { limit })
            .Select(r => (Line: FromRow(r), Mode: Enum.Parse<PriceMode>(r.PriceMode)))
            .Select(x => new LineSuggestion(x.Line.Name, x.Line.Description, x.Line.UnitKey, x.Line.UnitPrice, x.Line.TaxCategory,
                x.Line.TaxRate, x.Line.ExemptionReason, x.Mode))
            .Distinct() // nur zur Sicherheit, die Datenbank liefert bereits eindeutige Einträge
            .GroupBy(s => s.PriceMode)
            .SelectMany(g => g)
            .ToList();
    }

    private IReadOnlyList<string> RecentTexts(string column, int limit)
    {
        using var c = db.Open();
        return c.Query<string>($"""
            SELECT {column} FROM invoices WHERE {column} IS NOT NULL AND trim({column}) <> ''
            GROUP BY {column} ORDER BY MAX({DbText.Chronological("created_at")}) DESC, MAX(id) DESC LIMIT @limit;
            """, new { limit }).ToList();
    }

    // ------------------------------------------------------------------ Intern

    /// <summary>Kopfspalten, die beim Anlegen/Ändern eines Entwurfs geschrieben werden.</summary>
    private static readonly string[] HeaderColumns =
    [
        "kind", "sender_id", "recipient_id", "recipient", "delivery_address", "number", "invoice_date",
        "service_date", "service_period_start", "service_period_end", "order_number", "buyer_reference",
        "contact_person", "corrected_invoice_number", "corrected_invoice_date", "payment_terms", "due_date",
        "free_text", "gross_total", "corrected_invoice_id", "is_cancellation", "price_mode",
    ];

    /// <summary>Beim Ändern eines Entwurfs: ohne Art und Bezug (BT-25/26 bleiben für Korrekturen zu Altrechnungen änderbar).</summary>
    private static readonly string[] UpdateColumns =
        HeaderColumns.Except(["kind", "corrected_invoice_id", "is_cancellation"]).ToArray();

    private static string Param(string column) => "@" + string.Concat(column.Split('_').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));

    private static void EnsureDraft(SqliteConnection c, IDbTransaction tx, long id)
    {
        var status = c.ExecuteScalar<string?>("SELECT status FROM invoices WHERE id = @id;", new { id }, tx)
                     ?? throw new KeyNotFoundException($"Rechnung {id} nicht gefunden.");
        if (status != nameof(InvoiceStatus.Draft))
            throw new InvoiceLockedException("Die Rechnung ist finalisiert und kann nicht mehr geändert werden.");
    }

    private static void InsertLines(SqliteConnection c, IDbTransaction tx, long invoiceId, IReadOnlyList<InvoiceLine> lines)
    {
        if (lines.Count > Invoice.MaxLines)
            throw new ArgumentException($"Höchstens {Invoice.MaxLines} Positionen.", nameof(lines));
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            c.Execute("""
                INSERT INTO invoice_lines (invoice_id, position, name, description, quantity, unit_key, gross_unit_price,
                                           tax_category, tax_rate, exemption_reason)
                VALUES (@invoiceId, @position, @Name, @Description, @Quantity, @UnitKey, @UnitPrice,
                        @TaxCategory, @TaxRate, @ExemptionReason);
                """, new
            {
                invoiceId, position = i + 1, l.Name, Description = DbText.NullIfBlank(l.Description),
                Quantity = DbText.Dec(l.Quantity), l.UnitKey, UnitPrice = DbText.Dec(l.UnitPrice),
                TaxCategory = l.TaxCategory.ToString(), TaxRate = DbText.Dec(l.TaxRate), ExemptionReason = DbText.NullIfBlank(l.ExemptionReason),
            }, tx);
        }
    }

    private static void Execute(Action action, string? number = null) => Execute(action, () => number);

    private static void Execute(Action action, Func<string?> number)
    {
        try
        {
            action();
        }
        catch (SqliteException ex) when (SqliteErrors.IsLocked(ex))
        {
            throw new InvoiceLockedException("Die Rechnung ist finalisiert und kann nicht mehr geändert werden.", ex);
        }
        catch (SqliteException ex) when (SqliteErrors.IsDuplicateNumber(ex))
        {
            throw new DuplicateInvoiceNumberException(number() ?? "", ex);
        }
    }

    private static InvoiceRow ToRow(Invoice i) => new()
    {
        Id = i.Id,
        Kind = i.Kind.ToString(),
        SenderId = i.SenderId,
        RecipientId = i.RecipientId,
        Recipient = DbText.ToJson(i.Recipient)!,
        DeliveryAddress = DbText.ToJson(i.DeliveryAddress),
        Number = DbText.NullIfBlank(i.Number),
        InvoiceDate = DbText.Date(i.InvoiceDate)!,
        ServiceDate = DbText.Date(i.ServiceDate),
        ServicePeriodStart = DbText.Date(i.ServicePeriodStart),
        ServicePeriodEnd = DbText.Date(i.ServicePeriodEnd),
        OrderNumber = DbText.NullIfBlank(i.OrderNumber),
        BuyerReference = DbText.NullIfBlank(i.BuyerReference),
        ContactPerson = DbText.NullIfBlank(i.ContactPerson),
        CorrectedInvoiceNumber = DbText.NullIfBlank(i.CorrectedInvoiceNumber),
        CorrectedInvoiceDate = DbText.Date(i.CorrectedInvoiceDate),
        CorrectedInvoiceId = i.Kind == InvoiceKind.Correction ? i.CorrectedInvoiceId : null,
        IsCancellation = i.Kind == InvoiceKind.Correction && i.IsCancellation ? 1 : 0,
        PaymentTerms = DbText.NullIfBlank(i.PaymentTerms),
        DueDate = DbText.Date(i.DueDate),
        FreeText = DbText.NullIfBlank(i.FreeText),
        GrossTotal = DbText.Dec(InvoiceCalculator.Calculate(i).GrossTotal),
        PriceMode = i.PriceMode.ToString(),
        CreatedAt = DbText.Time(i.CreatedAt)!,
    };

    private static Invoice FromRow(InvoiceRow r, IReadOnlyList<InvoiceLine> lines) => new()
    {
        Id = r.Id,
        Status = Enum.Parse<InvoiceStatus>(r.Status),
        Kind = Enum.Parse<InvoiceKind>(r.Kind),
        PriceMode = Enum.Parse<PriceMode>(r.PriceMode),
        SenderId = r.SenderId,
        SenderSnapshot = DbText.FromJson<SenderCompany>(r.SenderSnapshot),
        RecipientId = r.RecipientId,
        Recipient = DbText.FromJson<Recipient>(r.Recipient)!,
        DeliveryAddress = DbText.FromJson<Address>(r.DeliveryAddress),
        Number = r.Number,
        InvoiceDate = DbText.Date(r.InvoiceDate)!.Value,
        ServiceDate = DbText.Date(r.ServiceDate),
        ServicePeriodStart = DbText.Date(r.ServicePeriodStart),
        ServicePeriodEnd = DbText.Date(r.ServicePeriodEnd),
        OrderNumber = r.OrderNumber,
        BuyerReference = r.BuyerReference,
        ContactPerson = r.ContactPerson,
        CorrectedInvoiceNumber = r.CorrectedInvoiceNumber,
        CorrectedInvoiceDate = DbText.Date(r.CorrectedInvoiceDate),
        CorrectedInvoiceId = r.CorrectedInvoiceId,
        IsCancellation = r.IsCancellation != 0,
        PaymentTerms = r.PaymentTerms,
        DueDate = DbText.Date(r.DueDate),
        FreeText = r.FreeText,
        Lines = lines,
        CreatedAt = DbText.Time(r.CreatedAt)!.Value,
        FinalizedAt = DbText.Time(r.FinalizedAt),
        SentAt = DbText.Time(r.SentAt),
        PdfPath = r.PdfPath,
        PdfSha256 = r.PdfSha256,
    };

    private static InvoiceLine FromRow(LineRow r) => new()
    {
        Name = r.Name,
        Description = r.Description,
        Quantity = DbText.Dec(r.Quantity),
        UnitKey = r.UnitKey,
        UnitPrice = DbText.Dec(r.UnitPrice),
        TaxCategory = Enum.Parse<TaxCategory>(r.TaxCategory),
        TaxRate = DbText.Dec(r.TaxRate),
        ExemptionReason = r.ExemptionReason,
    };

    private class InvoiceRow
    {
        public long Id { get; set; }
        public string Status { get; set; } = "";
        public string Kind { get; set; } = "";
        public long SenderId { get; set; }
        public string? SenderSnapshot { get; set; }
        public long? RecipientId { get; set; }
        public string Recipient { get; set; } = "";
        public string? DeliveryAddress { get; set; }
        public string? Number { get; set; }
        public string InvoiceDate { get; set; } = "";
        public string? ServiceDate { get; set; }
        public string? ServicePeriodStart { get; set; }
        public string? ServicePeriodEnd { get; set; }
        public string? OrderNumber { get; set; }
        public string? BuyerReference { get; set; }
        public string? ContactPerson { get; set; }
        public string? CorrectedInvoiceNumber { get; set; }
        public string? CorrectedInvoiceDate { get; set; }
        public long? CorrectedInvoiceId { get; set; }
        public long IsCancellation { get; set; }
        public string? PaymentTerms { get; set; }
        public string? DueDate { get; set; }
        public string? FreeText { get; set; }
        public string GrossTotal { get; set; } = "0";
        public string PriceMode { get; set; } = nameof(Core.Model.PriceMode.Gross);
        public string CreatedAt { get; set; } = "";
        public string? FinalizedAt { get; set; }
        public string? SentAt { get; set; }
        public string? PdfPath { get; set; }
        public string? PdfSha256 { get; set; }
    }

    private static CorrectionState StateOf(SummaryRow r)
    {
        if (r.CorrectionCount == 0) return CorrectionState.None;
        if (r.Cancelled != 0) return CorrectionState.Cancelled;
        var corrected = (r.CorrectedTotals ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Sum(t => DbText.Dec(t));
        return corrected >= DbText.Dec(r.GrossTotal) ? CorrectionState.FullyCorrected : CorrectionState.Partial;
    }

    private sealed class SummaryRow : InvoiceRow
    {
        public long CorrectionCount { get; set; }
        public long Cancelled { get; set; }
        public string? CorrectedTotals { get; set; }
    }

    /// <summary>
    /// Spalten einer Position. Die Spalte <c>gross_unit_price</c> enthält den Einzelpreis in der Preisart der Rechnung
    /// (brutto oder netto); der Name bleibt aus Kompatibilität mit vorhandenen Datenbanken.
    /// </summary>
    private const string LineColumns =
        "invoice_id, position, name, description, quantity, unit_key, gross_unit_price AS unit_price, tax_category, tax_rate, exemption_reason";

    private class LineRow
    {
        public long InvoiceId { get; set; }
        public long Position { get; set; }
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public string Quantity { get; set; } = "0";
        public string UnitKey { get; set; } = "";
        /// <summary>Einzelpreis in der Preisart der Rechnung (Spalte <c>gross_unit_price</c>, siehe <see cref="LineColumns"/>).</summary>
        public string UnitPrice { get; set; } = "0";
        public string TaxCategory { get; set; } = "";
        public string TaxRate { get; set; } = "0";
        public string? ExemptionReason { get; set; }
    }

    private sealed class SuggestionRow : LineRow
    {
        public string PriceMode { get; set; } = nameof(Core.Model.PriceMode.Gross);
    }
}
