namespace Ferdinand.Data;

/// <summary>
/// Datenbankschema. Hinweise:
/// <list type="bullet">
/// <item>Beträge, Preise, Mengen als TEXT in invarianter Kultur – SQLite würde DECIMAL/NUMERIC in double wandeln.</item>
/// <item>Datumswerte als ISO-TEXT (yyyy-MM-dd bzw. ISO 8601 mit Offset).</item>
/// <item>Finalisierte Rechnungen sind per Trigger gesperrt; einzig erlaubt: Finalized → Sent (mit sent_at).</item>
/// </list>
/// </summary>
internal static class Schema
{
    public const int Version = 5;

    /// <summary>Spalten, die sich nach dem Finalisieren nicht mehr ändern dürfen (alle außer status und sent_at).</summary>
    private static readonly string[] LockedInvoiceColumns =
    [
        "id", "kind", "sender_id", "sender_snapshot", "recipient_id", "recipient", "delivery_address",
        "number", "invoice_date", "service_date", "service_period_start", "service_period_end",
        "order_number", "buyer_reference", "contact_person", "corrected_invoice_number", "corrected_invoice_date",
        "payment_terms", "due_date", "free_text", "gross_total", "created_at", "finalized_at", "pdf_path", "pdf_sha256",
    ];

    /// <summary>In Version 2 hinzugekommene, ebenfalls gesperrte Spalten.</summary>
    private static readonly string[] LockedInvoiceColumnsV2 = ["corrected_invoice_id", "is_cancellation"];

    /// <summary>In Version 5 hinzugekommene, ebenfalls gesperrte Spalte.</summary>
    private static readonly string[] LockedInvoiceColumnsV5 = ["price_mode"];

    private static string LockTrigger(IEnumerable<string> columns)
    {
        var unchanged = string.Join(" AND ", columns.Select(c => $"NEW.{c} IS OLD.{c}"));
        return $"""
        CREATE TRIGGER trg_invoices_locked BEFORE UPDATE ON invoices
        WHEN OLD.status <> 'Draft'
         AND NOT (OLD.status = 'Finalized' AND NEW.status = 'Sent' AND NEW.sent_at IS NOT NULL AND {unchanged})
        BEGIN SELECT RAISE(ABORT, 'invoice_locked'); END;
        """;
    }

    /// <summary>
    /// Version 2 (Phase 5): fester Bezug einer Korrektur auf ihre Ursprungsrechnung und Kennzeichen „Storno“.
    /// Nur Spalten ergänzen – kein Neuaufbau der Tabelle (Fremdschlüssel/Sperr-Trigger würden Daten gefährden).
    /// Der Sperr-Trigger wird mit den neuen Spalten neu angelegt.
    /// </summary>
    public static string MigrateV2() => $"""
        ALTER TABLE invoices ADD COLUMN corrected_invoice_id INTEGER REFERENCES invoices(id);
        ALTER TABLE invoices ADD COLUMN is_cancellation INTEGER NOT NULL DEFAULT 0 CHECK (is_cancellation IN (0, 1));
        CREATE INDEX ix_invoices_corrected ON invoices(corrected_invoice_id) WHERE corrected_invoice_id IS NOT NULL;
        DROP TRIGGER trg_invoices_locked;
        {LockTrigger([.. LockedInvoiceColumns, .. LockedInvoiceColumnsV2])}
        """;

    /// <summary>
    /// Version 3 (Phase 5b, C2): Ablagepfad finalisierter Rechnungen eindeutig (ohne Groß-/Kleinschreibung, wie
    /// das Dateisystem). Vorher prüft <see cref="Database.EnsureCreated"/> auf vorhandene Dubletten (<see cref="DuplicatePdfPaths"/>).
    /// </summary>
    public const string MigrateV3 = """
        CREATE UNIQUE INDEX ux_invoices_pdf_path ON invoices(pdf_path COLLATE NOCASE) WHERE status <> 'Draft';
        """;

    /// <summary>
    /// Version 4 (Phase 7): Kundennummer der Empfänger (eindeutig ohne Groß-/Kleinschreibung; vorhandene Empfänger
    /// erhalten in der Reihenfolge ihrer Anlage die Nummern ab 10001) und Tabelle <c>settings</c> für zentrale
    /// Einstellungen (Admin-PIN). Rechnungen bleiben unverändert (Sperr-Trigger, Empfänger-Stand der Rechnung).
    /// </summary>
    public const string MigrateV4 = """
        ALTER TABLE recipients ADD COLUMN customer_number TEXT;
        UPDATE recipients SET customer_number = CAST(10000 + (SELECT COUNT(*) FROM recipients r2 WHERE r2.id <= recipients.id) AS TEXT);
        CREATE UNIQUE INDEX ux_recipients_customer_number ON recipients(customer_number COLLATE NOCASE) WHERE customer_number IS NOT NULL;
        CREATE TABLE settings (
            key    TEXT PRIMARY KEY,
            value  TEXT NOT NULL
        );
        """;

    /// <summary>
    /// Version 5 (Phase 11): Preisart je Rechnung (<c>Gross</c> = Bruttoeinzelpreise, <c>Net</c> = Nettoeinzelpreise).
    /// Alle vorhandenen Rechnungen wurden brutto erfasst und erhalten <c>Gross</c>. Die Spalte <c>gross_unit_price</c>
    /// behält ihren Namen und enthält den Einzelpreis in der Preisart der Rechnung. Der Sperr-Trigger wird mit der neuen
    /// Spalte neu angelegt. Die Preisart der Absendefirmen steht in deren JSON (<c>senders.data</c>, fehlt = brutto).
    /// </summary>
    public static string MigrateV5() => $"""
        ALTER TABLE invoices ADD COLUMN price_mode TEXT NOT NULL DEFAULT 'Gross' CHECK (price_mode IN ('Gross', 'Net'));
        DROP TRIGGER trg_invoices_locked;
        {LockTrigger([.. LockedInvoiceColumns, .. LockedInvoiceColumnsV2, .. LockedInvoiceColumnsV5])}
        """;

    /// <summary>Ablagepfade, die bei finalisierten Rechnungen mehrfach vorkommen (verhindern Version 3).</summary>
    public const string DuplicatePdfPaths = """
        SELECT pdf_path FROM invoices
        WHERE status <> 'Draft' AND pdf_path IS NOT NULL
        GROUP BY pdf_path COLLATE NOCASE HAVING COUNT(*) > 1;
        """;

    public static string CreateV1()
    {
        return $"""
        CREATE TABLE senders (
            id                  INTEGER PRIMARY KEY,
            short_name          TEXT NOT NULL,
            data                TEXT NOT NULL,          -- JSON: SenderCompany
            template_pdf        BLOB,
            template_file_name  TEXT,
            layout_json         TEXT,
            updated_at          TEXT NOT NULL
        );

        CREATE TABLE recipients (
            id          INTEGER PRIMARY KEY,
            name        TEXT NOT NULL,                  -- für Suche
            data        TEXT NOT NULL,                  -- JSON: Recipient
            updated_at  TEXT NOT NULL
        );
        CREATE INDEX ix_recipients_name ON recipients(name COLLATE NOCASE);

        CREATE TABLE invoices (
            id                        INTEGER PRIMARY KEY,
            status                    TEXT NOT NULL CHECK (status IN ('Draft','Finalized','Sent')),
            kind                      TEXT NOT NULL CHECK (kind IN ('Invoice','Correction')),
            sender_id                 INTEGER NOT NULL REFERENCES senders(id),
            sender_snapshot           TEXT,             -- JSON, ab Finalisierung
            recipient_id              INTEGER,          -- nur Verweis zur Wiederverwendung, kein FK
            recipient                 TEXT NOT NULL,    -- JSON: Recipient (Stand dieser Rechnung)
            delivery_address          TEXT,             -- JSON: Address
            number                    TEXT,
            invoice_date              TEXT NOT NULL,
            service_date              TEXT,
            service_period_start      TEXT,
            service_period_end        TEXT,
            order_number              TEXT,
            buyer_reference           TEXT,
            contact_person            TEXT,
            corrected_invoice_number  TEXT,
            corrected_invoice_date    TEXT,
            payment_terms             TEXT,
            due_date                  TEXT,
            free_text                 TEXT,
            gross_total               TEXT NOT NULL,
            created_at                TEXT NOT NULL,
            finalized_at              TEXT,
            sent_at                   TEXT,
            pdf_path                  TEXT,
            pdf_sha256                TEXT,
            CHECK (status = 'Draft' OR (number IS NOT NULL AND sender_snapshot IS NOT NULL
                                        AND finalized_at IS NOT NULL AND pdf_sha256 IS NOT NULL)),
            CHECK (status <> 'Sent' OR sent_at IS NOT NULL)
        );
        CREATE UNIQUE INDEX ux_invoices_sender_number ON invoices(sender_id, number) WHERE status <> 'Draft';
        CREATE INDEX ix_invoices_status ON invoices(status);

        CREATE TABLE invoice_lines (
            invoice_id        INTEGER NOT NULL REFERENCES invoices(id) ON DELETE CASCADE,
            position          INTEGER NOT NULL CHECK (position BETWEEN 1 AND 3),
            name              TEXT NOT NULL,
            description       TEXT,
            quantity          TEXT NOT NULL,
            unit_key          TEXT NOT NULL,
            gross_unit_price  TEXT NOT NULL,
            tax_category      TEXT NOT NULL,
            tax_rate          TEXT NOT NULL,
            exemption_reason  TEXT,
            PRIMARY KEY (invoice_id, position)
        );

        -- GoBD: finalisierte Rechnungen sind unveränderlich ------------------------------
        CREATE TRIGGER trg_invoices_no_delete BEFORE DELETE ON invoices
        WHEN OLD.status <> 'Draft'
        BEGIN SELECT RAISE(ABORT, 'invoice_locked'); END;

        {LockTrigger(LockedInvoiceColumns)}

        CREATE TRIGGER trg_lines_insert_locked BEFORE INSERT ON invoice_lines
        WHEN (SELECT status FROM invoices WHERE id = NEW.invoice_id) <> 'Draft'
        BEGIN SELECT RAISE(ABORT, 'invoice_locked'); END;

        CREATE TRIGGER trg_lines_update_locked BEFORE UPDATE ON invoice_lines
        WHEN (SELECT status FROM invoices WHERE id = OLD.invoice_id) <> 'Draft'
          OR (SELECT status FROM invoices WHERE id = NEW.invoice_id) <> 'Draft'
        BEGIN SELECT RAISE(ABORT, 'invoice_locked'); END;

        CREATE TRIGGER trg_lines_delete_locked BEFORE DELETE ON invoice_lines
        WHEN (SELECT status FROM invoices WHERE id = OLD.invoice_id) <> 'Draft'
        BEGIN SELECT RAISE(ABORT, 'invoice_locked'); END;
        """;
    }
}
