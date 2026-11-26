-- Ferdinand: Einrichtung der Datenbank auf SQL Server (ab 2019)
--
-- Legt in der aktuellen Datenbank das Schema ferdinand mit Tabellen und Sperr-Triggern sowie die Rolle
-- ferdinand_benutzer an. Andere Schemata der Datenbank bleiben unberührt. Mit einem Konto mit Rechten zum Anlegen von
-- Schemata und Rollen (z. B. db_owner) in der Zieldatenbank ausführen:
--   sqlcmd -S <Server> -d <Datenbank> -E -i ferdinand-einrichtung.sql
-- Danach die Programmbenutzer berechtigen (siehe Ende des Skripts).
--
-- Dieses Skript wird aus dem Programmcode erzeugt (SqlServerSchema.SetupScript) – nicht von Hand ändern.

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF SCHEMA_ID(N'ferdinand') IS NOT NULL OR DATABASE_PRINCIPAL_ID(N'ferdinand_benutzer') IS NOT NULL
BEGIN
    RAISERROR(N'Schema ferdinand oder Rolle ferdinand_benutzer existiert bereits – das Skript wurde nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
GO

CREATE SCHEMA ferdinand AUTHORIZATION dbo;
GO

CREATE TABLE ferdinand.schema_info (
    version  int NOT NULL
);

CREATE TABLE ferdinand.senders (
    id                  bigint IDENTITY(1, 1) NOT NULL CONSTRAINT pk_senders PRIMARY KEY,
    short_name          nvarchar(max) COLLATE Latin1_General_100_CS_AS NOT NULL,
    data                nvarchar(max) COLLATE Latin1_General_100_CS_AS NOT NULL,          -- JSON: SenderCompany
    template_pdf        varbinary(max) NULL,
    template_file_name  nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    layout_json         nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    updated_at          nvarchar(40) COLLATE Latin1_General_100_CS_AS NOT NULL
);

CREATE TABLE ferdinand.recipients (
    id               bigint IDENTITY(1, 1) NOT NULL CONSTRAINT pk_recipients PRIMARY KEY,
    name             nvarchar(max) COLLATE Latin1_General_100_CS_AS NOT NULL,           -- für Suche
    data             nvarchar(max) COLLATE Latin1_General_100_CS_AS NOT NULL,           -- JSON: Recipient
    updated_at       nvarchar(40) COLLATE Latin1_General_100_CS_AS NOT NULL,
    customer_number  nvarchar(400) COLLATE Latin1_General_100_CI_AS NULL                -- eindeutig ohne Groß-/Kleinschreibung
);
CREATE UNIQUE INDEX ux_recipients_customer_number ON ferdinand.recipients(customer_number) WHERE customer_number IS NOT NULL;

CREATE TABLE ferdinand.settings (
    "key"  nvarchar(200) COLLATE Latin1_General_100_CS_AS NOT NULL CONSTRAINT pk_settings PRIMARY KEY,
    value  nvarchar(max) COLLATE Latin1_General_100_CS_AS NOT NULL
);

CREATE TABLE ferdinand.invoices (
    id                        bigint IDENTITY(1, 1) NOT NULL CONSTRAINT pk_invoices PRIMARY KEY,
    status                    nvarchar(20) COLLATE Latin1_General_100_CS_AS NOT NULL CONSTRAINT ck_invoices_status CHECK (status IN ('Draft', 'Finalized', 'Sent')),
    kind                      nvarchar(20) COLLATE Latin1_General_100_CS_AS NOT NULL CONSTRAINT ck_invoices_kind CHECK (kind IN ('Invoice', 'Correction')),
    sender_id                 bigint NOT NULL CONSTRAINT fk_invoices_sender REFERENCES ferdinand.senders(id),
    sender_snapshot           nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,       -- JSON, ab Finalisierung
    recipient_id              bigint NULL,                  -- nur Verweis zur Wiederverwendung, kein FK
    recipient                 nvarchar(max) COLLATE Latin1_General_100_CS_AS NOT NULL,   -- JSON: Recipient (Stand dieser Rechnung)
    delivery_address          nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,       -- JSON: Address
    number                    nvarchar(400) COLLATE Latin1_General_100_CS_AS NULL,
    invoice_date              nvarchar(10) COLLATE Latin1_General_100_CS_AS NOT NULL,
    service_date              nvarchar(10) COLLATE Latin1_General_100_CS_AS NULL,
    service_period_start      nvarchar(10) COLLATE Latin1_General_100_CS_AS NULL,
    service_period_end        nvarchar(10) COLLATE Latin1_General_100_CS_AS NULL,
    order_number              nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    buyer_reference           nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    contact_person            nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    corrected_invoice_number  nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    corrected_invoice_date    nvarchar(10) COLLATE Latin1_General_100_CS_AS NULL,
    payment_terms             nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    due_date                  nvarchar(10) COLLATE Latin1_General_100_CS_AS NULL,
    free_text                 nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    gross_total               nvarchar(50) COLLATE Latin1_General_100_CS_AS NOT NULL,
    created_at                nvarchar(40) COLLATE Latin1_General_100_CS_AS NOT NULL,
    finalized_at              nvarchar(40) COLLATE Latin1_General_100_CS_AS NULL,
    sent_at                   nvarchar(40) COLLATE Latin1_General_100_CS_AS NULL,
    pdf_path                  nvarchar(400) COLLATE Latin1_General_100_CI_AS NULL,
    pdf_sha256                nvarchar(64) COLLATE Latin1_General_100_CS_AS NULL,
    corrected_invoice_id      bigint NULL CONSTRAINT fk_invoices_corrected REFERENCES ferdinand.invoices(id),
    is_cancellation           int NOT NULL CONSTRAINT df_invoices_is_cancellation DEFAULT 0
                              CONSTRAINT ck_invoices_is_cancellation CHECK (is_cancellation IN (0, 1)),
    price_mode                nvarchar(10) COLLATE Latin1_General_100_CS_AS NOT NULL CONSTRAINT df_invoices_price_mode DEFAULT 'Gross'
                              CONSTRAINT ck_invoices_price_mode CHECK (price_mode IN ('Gross', 'Net')),
    CONSTRAINT ck_invoices_final CHECK (status = 'Draft' OR (number IS NOT NULL AND sender_snapshot IS NOT NULL
                                        AND finalized_at IS NOT NULL AND pdf_sha256 IS NOT NULL)),
    CONSTRAINT ck_invoices_sent CHECK (status <> 'Sent' OR sent_at IS NOT NULL)
);
CREATE UNIQUE INDEX ux_invoices_sender_number ON ferdinand.invoices(sender_id, number) WHERE status <> 'Draft';
CREATE INDEX ix_invoices_status ON ferdinand.invoices(status);
CREATE INDEX ix_invoices_corrected ON ferdinand.invoices(corrected_invoice_id) WHERE corrected_invoice_id IS NOT NULL;
-- NULL zählt in SQL Server als Wert: ohne Datei (PDF nur in der Datenbank) kein Eintrag im Index
CREATE UNIQUE INDEX ux_invoices_pdf_path ON ferdinand.invoices(pdf_path) WHERE status <> 'Draft' AND pdf_path IS NOT NULL;

CREATE TABLE ferdinand.invoice_lines (
    invoice_id        bigint NOT NULL CONSTRAINT fk_invoice_lines_invoice REFERENCES ferdinand.invoices(id) ON DELETE CASCADE,
    position          int NOT NULL CONSTRAINT ck_invoice_lines_position CHECK (position BETWEEN 1 AND 3),
    name              nvarchar(max) COLLATE Latin1_General_100_CS_AS NOT NULL,
    description       nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    quantity          nvarchar(50) COLLATE Latin1_General_100_CS_AS NOT NULL,
    unit_key          nvarchar(20) COLLATE Latin1_General_100_CS_AS NOT NULL,
    gross_unit_price  nvarchar(50) COLLATE Latin1_General_100_CS_AS NOT NULL,           -- Einzelpreis in der Preisart der Rechnung
    tax_category      nvarchar(10) COLLATE Latin1_General_100_CS_AS NOT NULL,
    tax_rate          nvarchar(20) COLLATE Latin1_General_100_CS_AS NOT NULL,
    exemption_reason  nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    CONSTRAINT pk_invoice_lines PRIMARY KEY (invoice_id, position)
);

-- Rechnungs-PDF, eingefügt in derselben Transaktion wie das Finalisieren
CREATE TABLE ferdinand.invoice_documents (
    invoice_id  bigint NOT NULL CONSTRAINT pk_invoice_documents PRIMARY KEY
                CONSTRAINT fk_invoice_documents_invoice REFERENCES ferdinand.invoices(id),
    pdf         varbinary(max) NOT NULL
);
GO

CREATE TRIGGER ferdinand.trg_invoices_no_delete ON ferdinand.invoices AFTER DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted WHERE status <> 'Draft')
        THROW 50001, N'invoice_locked', 1;
END
GO

CREATE TRIGGER ferdinand.trg_invoices_locked ON ferdinand.invoices AFTER UPDATE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (
        SELECT 1 FROM deleted d JOIN inserted i ON i.id = d.id
        WHERE d.status <> 'Draft'
          AND NOT (d.status = 'Finalized' AND i.status = 'Sent' AND i.sent_at IS NOT NULL
                   AND EXISTS (SELECT CAST(i.id AS varbinary(max)), CAST(i.kind AS varbinary(max)), CAST(i.sender_id AS varbinary(max)), CAST(i.sender_snapshot AS varbinary(max)), CAST(i.recipient_id AS varbinary(max)), CAST(i.recipient AS varbinary(max)), CAST(i.delivery_address AS varbinary(max)), CAST(i.number AS varbinary(max)), CAST(i.invoice_date AS varbinary(max)), CAST(i.service_date AS varbinary(max)), CAST(i.service_period_start AS varbinary(max)), CAST(i.service_period_end AS varbinary(max)), CAST(i.order_number AS varbinary(max)), CAST(i.buyer_reference AS varbinary(max)), CAST(i.contact_person AS varbinary(max)), CAST(i.corrected_invoice_number AS varbinary(max)), CAST(i.corrected_invoice_date AS varbinary(max)), CAST(i.payment_terms AS varbinary(max)), CAST(i.due_date AS varbinary(max)), CAST(i.free_text AS varbinary(max)), CAST(i.gross_total AS varbinary(max)), CAST(i.created_at AS varbinary(max)), CAST(i.finalized_at AS varbinary(max)), CAST(i.pdf_path AS varbinary(max)), CAST(i.pdf_sha256 AS varbinary(max)), CAST(i.corrected_invoice_id AS varbinary(max)), CAST(i.is_cancellation AS varbinary(max)), CAST(i.price_mode AS varbinary(max))
                               INTERSECT
                               SELECT CAST(d.id AS varbinary(max)), CAST(d.kind AS varbinary(max)), CAST(d.sender_id AS varbinary(max)), CAST(d.sender_snapshot AS varbinary(max)), CAST(d.recipient_id AS varbinary(max)), CAST(d.recipient AS varbinary(max)), CAST(d.delivery_address AS varbinary(max)), CAST(d.number AS varbinary(max)), CAST(d.invoice_date AS varbinary(max)), CAST(d.service_date AS varbinary(max)), CAST(d.service_period_start AS varbinary(max)), CAST(d.service_period_end AS varbinary(max)), CAST(d.order_number AS varbinary(max)), CAST(d.buyer_reference AS varbinary(max)), CAST(d.contact_person AS varbinary(max)), CAST(d.corrected_invoice_number AS varbinary(max)), CAST(d.corrected_invoice_date AS varbinary(max)), CAST(d.payment_terms AS varbinary(max)), CAST(d.due_date AS varbinary(max)), CAST(d.free_text AS varbinary(max)), CAST(d.gross_total AS varbinary(max)), CAST(d.created_at AS varbinary(max)), CAST(d.finalized_at AS varbinary(max)), CAST(d.pdf_path AS varbinary(max)), CAST(d.pdf_sha256 AS varbinary(max)), CAST(d.corrected_invoice_id AS varbinary(max)), CAST(d.is_cancellation AS varbinary(max)), CAST(d.price_mode AS varbinary(max)))))
        THROW 50001, N'invoice_locked', 1;
END
GO

CREATE TRIGGER ferdinand.trg_lines_locked ON ferdinand.invoice_lines AFTER INSERT, UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted l JOIN ferdinand.invoices i ON i.id = l.invoice_id WHERE i.status <> 'Draft')
    OR EXISTS (SELECT 1 FROM deleted l JOIN ferdinand.invoices i ON i.id = l.invoice_id WHERE i.status <> 'Draft')
        THROW 50001, N'invoice_locked', 1;
END
GO

CREATE TRIGGER ferdinand.trg_invoice_documents_locked ON ferdinand.invoice_documents AFTER UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    THROW 50001, N'invoice_locked', 1;
END
GO

CREATE TABLE ferdinand.audit_log (
    id         bigint IDENTITY(1, 1) NOT NULL CONSTRAINT pk_audit_log PRIMARY KEY,
    at         nvarchar(40) COLLATE Latin1_General_100_CS_AS NOT NULL CONSTRAINT df_audit_log_at DEFAULT CONVERT(nvarchar(40), SYSDATETIMEOFFSET(), 127),
    user_name  nvarchar(256) COLLATE Latin1_General_100_CS_AS NOT NULL CONSTRAINT df_audit_log_user DEFAULT ORIGINAL_LOGIN(),
    machine    nvarchar(256) COLLATE Latin1_General_100_CS_AS NULL CONSTRAINT df_audit_log_machine DEFAULT HOST_NAME(),
    entity     nvarchar(20) COLLATE Latin1_General_100_CS_AS NOT NULL CONSTRAINT ck_audit_log_entity CHECK (entity IN ('invoice', 'sender', 'recipient', 'setting')),
    entity_id  bigint NULL,
    label      nvarchar(400) COLLATE Latin1_General_100_CS_AS NULL,
    action     nvarchar(50) COLLATE Latin1_General_100_CS_AS NOT NULL,
    changes    nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL                 -- JSON: geänderte Felder (alt → neu)
);
CREATE INDEX ix_audit_log_entity ON ferdinand.audit_log(entity, entity_id, id);
CREATE INDEX ix_audit_log_at ON ferdinand.audit_log(at);
GO

CREATE TRIGGER ferdinand.trg_audit_log_user ON ferdinand.audit_log AFTER INSERT AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM inserted WHERE user_name <> ORIGINAL_LOGIN() COLLATE Latin1_General_100_CS_AS)
        THROW 50002, N'audit_log_locked', 1;
END
GO

CREATE TRIGGER ferdinand.trg_audit_log_locked ON ferdinand.audit_log AFTER UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    THROW 50002, N'audit_log_locked', 1;
END
GO

CREATE TABLE ferdinand.user_settings (
    user_name  nvarchar(256) COLLATE Latin1_General_100_CI_AS NOT NULL CONSTRAINT df_user_settings_user DEFAULT ORIGINAL_LOGIN(),
    "key"      nvarchar(200) COLLATE Latin1_General_100_CS_AS NOT NULL,
    value      nvarchar(max) COLLATE Latin1_General_100_CS_AS NOT NULL,
    CONSTRAINT pk_user_settings PRIMARY KEY (user_name, "key")
);
GO

CREATE ROLE ferdinand_benutzer AUTHORIZATION dbo;
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::ferdinand TO ferdinand_benutzer;
DENY INSERT, UPDATE, DELETE ON ferdinand.schema_info TO ferdinand_benutzer;
DENY UPDATE, DELETE ON ferdinand.audit_log TO ferdinand_benutzer;
INSERT INTO ferdinand.schema_info (version) VALUES (7);
GO

SET NOEXEC OFF;
GO

-- Programmbenutzer berechtigen (Platzhalter anpassen, einmalig je Windows-Gruppe):
--   CREATE LOGIN [DOMAENE\Ferdinand-Benutzer] FROM WINDOWS;                          -- falls noch kein Login existiert
--   CREATE USER [DOMAENE\Ferdinand-Benutzer] FOR LOGIN [DOMAENE\Ferdinand-Benutzer];
--   ALTER ROLE ferdinand_benutzer ADD MEMBER [DOMAENE\Ferdinand-Benutzer];
-- Die Rolle darf Daten lesen und schreiben, aber keine Tabellen oder Trigger ändern. Mitglieder von db_owner
-- oder sysadmin könnten die Sperr-Trigger abschalten – Programmbenutzer nicht in diese Rollen aufnehmen.
--
-- Notfall: vergessene Admin-PIN entfernen
--   DELETE FROM ferdinand.settings WHERE "key" = N'admin_pin';
