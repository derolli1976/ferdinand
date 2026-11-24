namespace Ferdinand.Data;

/// <summary>
/// Datenbankschema für SQLite. Hinweise:
/// <list type="bullet">
/// <item>Beträge, Preise, Mengen als TEXT in invarianter Kultur – SQLite würde DECIMAL/NUMERIC in double wandeln.</item>
/// <item>Datumswerte als ISO-TEXT (yyyy-MM-dd bzw. ISO 8601 mit Offset).</item>
/// <item>Finalisierte Rechnungen sind per Trigger gesperrt; einzig erlaubt: Finalized → Sent (mit sent_at).</item>
/// <item>Ein Absender-Snapshot und die Kopie des Empfängers sichern den Stand der Rechnung beim Finalisieren.</item>
/// <item>Die Struktur entspricht ausgelieferten Datenbanken mit Schemaversion <see cref="Version"/> und darf sich nur
/// zusammen mit einer neuen Version und einer Migration ändern (Test <c>SchemaCompatibilityTests</c>).</item>
/// </list>
/// </summary>
internal static class SqliteSchema
{
    /// <summary>Schemaversion (<c>PRAGMA user_version</c>).</summary>
    public const int Version = 5;

    /// <summary>Spalten, die sich nach dem Finalisieren nicht mehr ändern dürfen (alle außer status und sent_at).</summary>
    private static readonly string[] LockedInvoiceColumns =
    [
        "id", "kind", "sender_id", "sender_snapshot", "recipient_id", "recipient", "delivery_address",
        "number", "invoice_date", "service_date", "service_period_start", "service_period_end",
        "order_number", "buyer_reference", "contact_person", "corrected_invoice_number", "corrected_invoice_date",
        "payment_terms", "due_date", "free_text", "gross_total", "created_at", "finalized_at", "pdf_path", "pdf_sha256",
        "corrected_invoice_id", "is_cancellation", "price_mode",
    ];

    private static string LockTrigger()
    {
        var unchanged = string.Join(" AND ", LockedInvoiceColumns.Select(c => $"NEW.{c} IS OLD.{c}"));
        return $"""
        CREATE TRIGGER trg_invoices_locked BEFORE UPDATE ON invoices
        WHEN OLD.status <> 'Draft'
         AND NOT (OLD.status = 'Finalized' AND NEW.status = 'Sent' AND NEW.sent_at IS NOT NULL AND {unchanged})
        BEGIN SELECT RAISE(ABORT, '{SqlDialect.LockedMessage}'); END;
        """;
    }

    /// <summary>
    /// Umstellung einer Datenbank mit Schemaversion 4 (Ferdinand 0.3.0) auf Version 5 – dieselbe Änderung wie in 0.4.0:
    /// Preisart je Rechnung (alle vorhandenen Rechnungen wurden brutto erfasst) und der Sperr-Trigger mit der neuen
    /// Spalte. Die Preisart der Absendefirmen fehlt in deren JSON und gilt dann als brutto.
    /// </summary>
    public static string MigrateFrom4() => $"""
        ALTER TABLE invoices ADD COLUMN price_mode TEXT NOT NULL DEFAULT 'Gross' CHECK (price_mode IN ('Gross', 'Net'));
        DROP TRIGGER trg_invoices_locked;
        {LockTrigger()}
        """;

    public static string Create()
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
            updated_at  TEXT NOT NULL,
            customer_number TEXT                        -- eindeutig, siehe ux_recipients_customer_number
        );
        CREATE INDEX ix_recipients_name ON recipients(name COLLATE NOCASE);
        CREATE UNIQUE INDEX ux_recipients_customer_number ON recipients(customer_number COLLATE NOCASE) WHERE customer_number IS NOT NULL;

        CREATE TABLE settings (
            key    TEXT PRIMARY KEY,
            value  TEXT NOT NULL
        );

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
            corrected_invoice_id      INTEGER REFERENCES invoices(id),  -- Ursprungsrechnung einer Korrektur aus diesem Programm
            is_cancellation           INTEGER NOT NULL DEFAULT 0 CHECK (is_cancellation IN (0, 1)),
            price_mode                TEXT NOT NULL DEFAULT 'Gross' CHECK (price_mode IN ('Gross', 'Net')),
            CHECK (status = 'Draft' OR (number IS NOT NULL AND sender_snapshot IS NOT NULL
                                        AND finalized_at IS NOT NULL AND pdf_sha256 IS NOT NULL)),
            CHECK (status <> 'Sent' OR sent_at IS NOT NULL)
        );
        CREATE UNIQUE INDEX ux_invoices_sender_number ON invoices(sender_id, number) WHERE status <> 'Draft';
        CREATE INDEX ix_invoices_status ON invoices(status);
        CREATE INDEX ix_invoices_corrected ON invoices(corrected_invoice_id) WHERE corrected_invoice_id IS NOT NULL;
        CREATE UNIQUE INDEX ux_invoices_pdf_path ON invoices(pdf_path COLLATE NOCASE) WHERE status <> 'Draft';

        CREATE TABLE invoice_lines (
            invoice_id        INTEGER NOT NULL REFERENCES invoices(id) ON DELETE CASCADE,
            position          INTEGER NOT NULL CHECK (position BETWEEN 1 AND 3),
            name              TEXT NOT NULL,
            description       TEXT,
            quantity          TEXT NOT NULL,
            unit_key          TEXT NOT NULL,
            gross_unit_price  TEXT NOT NULL,            -- Einzelpreis in der Preisart der Rechnung (brutto oder netto)
            tax_category      TEXT NOT NULL,
            tax_rate          TEXT NOT NULL,
            exemption_reason  TEXT,
            PRIMARY KEY (invoice_id, position)
        );

        -- GoBD: finalisierte Rechnungen sind unveränderlich ------------------------------
        CREATE TRIGGER trg_invoices_no_delete BEFORE DELETE ON invoices
        WHEN OLD.status <> 'Draft'
        BEGIN SELECT RAISE(ABORT, '{SqlDialect.LockedMessage}'); END;

        {LockTrigger()}

        CREATE TRIGGER trg_lines_insert_locked BEFORE INSERT ON invoice_lines
        WHEN (SELECT status FROM invoices WHERE id = NEW.invoice_id) <> 'Draft'
        BEGIN SELECT RAISE(ABORT, '{SqlDialect.LockedMessage}'); END;

        CREATE TRIGGER trg_lines_update_locked BEFORE UPDATE ON invoice_lines
        WHEN (SELECT status FROM invoices WHERE id = OLD.invoice_id) <> 'Draft'
          OR (SELECT status FROM invoices WHERE id = NEW.invoice_id) <> 'Draft'
        BEGIN SELECT RAISE(ABORT, '{SqlDialect.LockedMessage}'); END;

        CREATE TRIGGER trg_lines_delete_locked BEFORE DELETE ON invoice_lines
        WHEN (SELECT status FROM invoices WHERE id = OLD.invoice_id) <> 'Draft'
        BEGIN SELECT RAISE(ABORT, '{SqlDialect.LockedMessage}'); END;
        """;
    }
}
