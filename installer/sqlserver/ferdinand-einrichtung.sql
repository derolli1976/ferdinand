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
   OR DATABASE_PRINCIPAL_ID(N'ferdinand_auswertung') IS NOT NULL
BEGIN
    RAISERROR(N'Schema ferdinand oder Rolle ferdinand_benutzer bzw. ferdinand_auswertung existiert bereits – das Skript wurde nicht ausgeführt.', 16, 1);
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
    CONSTRAINT ck_invoices_sent CHECK (status <> 'Sent' OR sent_at IS NOT NULL),
    document_type nvarchar(20) COLLATE Latin1_General_100_CS_AS NOT NULL CONSTRAINT df_invoices_document_type DEFAULT 'Invoice' CONSTRAINT ck_invoices_document_type CHECK (document_type IN ('Invoice', 'Offer')),
            seller_order_reference nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
            valid_until nvarchar(10) COLLATE Latin1_General_100_CS_AS NULL,
            intro_text nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
            offer_id bigint NULL CONSTRAINT fk_invoices_offer REFERENCES ferdinand.invoices(id),
            offer_decision nvarchar(20) COLLATE Latin1_General_100_CS_AS NULL CONSTRAINT ck_invoices_offer_decision CHECK (offer_decision IN ('Accepted', 'Rejected')),
            review_status nvarchar(20) COLLATE Latin1_General_100_CS_AS NULL CONSTRAINT ck_invoices_review_status CHECK (review_status IN ('InReview', 'Approved')),
            approved_fingerprint nvarchar(64) COLLATE Latin1_General_100_CS_AS NULL,
            review_note nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    CONSTRAINT ck_invoices_offer_kind CHECK (document_type = 'Invoice' OR kind = 'Invoice'),
            CONSTRAINT ck_invoices_offer_ref CHECK (offer_id IS NULL OR document_type = 'Invoice'),
            CONSTRAINT ck_invoices_offer_decision_state CHECK (offer_decision IS NULL OR document_type = 'Offer' AND status <> 'Draft'),
            CONSTRAINT ck_invoices_review_type CHECK (review_status IS NULL OR document_type = 'Invoice')
);
CREATE UNIQUE INDEX ux_invoices_sender_number ON ferdinand.invoices(sender_id, document_type, number) WHERE status <> 'Draft';
CREATE INDEX ix_invoices_offer ON ferdinand.invoices(offer_id) WHERE offer_id IS NOT NULL;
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
          AND NOT (EXISTS (SELECT CAST(i.id AS varbinary(max)), CAST(i.kind AS varbinary(max)), CAST(i.sender_id AS varbinary(max)), CAST(i.sender_snapshot AS varbinary(max)), CAST(i.recipient_id AS varbinary(max)), CAST(i.recipient AS varbinary(max)), CAST(i.delivery_address AS varbinary(max)), CAST(i.number AS varbinary(max)), CAST(i.invoice_date AS varbinary(max)), CAST(i.service_date AS varbinary(max)), CAST(i.service_period_start AS varbinary(max)), CAST(i.service_period_end AS varbinary(max)), CAST(i.order_number AS varbinary(max)), CAST(i.buyer_reference AS varbinary(max)), CAST(i.contact_person AS varbinary(max)), CAST(i.corrected_invoice_number AS varbinary(max)), CAST(i.corrected_invoice_date AS varbinary(max)), CAST(i.payment_terms AS varbinary(max)), CAST(i.due_date AS varbinary(max)), CAST(i.free_text AS varbinary(max)), CAST(i.gross_total AS varbinary(max)), CAST(i.created_at AS varbinary(max)), CAST(i.finalized_at AS varbinary(max)), CAST(i.pdf_path AS varbinary(max)), CAST(i.pdf_sha256 AS varbinary(max)), CAST(i.corrected_invoice_id AS varbinary(max)), CAST(i.is_cancellation AS varbinary(max)), CAST(i.price_mode AS varbinary(max)), CAST(i.document_type AS varbinary(max)), CAST(i.seller_order_reference AS varbinary(max)), CAST(i.valid_until AS varbinary(max)), CAST(i.intro_text AS varbinary(max)), CAST(i.offer_id AS varbinary(max)), CAST(i.review_status AS varbinary(max)), CAST(i.approved_fingerprint AS varbinary(max)), CAST(i.review_note AS varbinary(max))
                           INTERSECT
                           SELECT CAST(d.id AS varbinary(max)), CAST(d.kind AS varbinary(max)), CAST(d.sender_id AS varbinary(max)), CAST(d.sender_snapshot AS varbinary(max)), CAST(d.recipient_id AS varbinary(max)), CAST(d.recipient AS varbinary(max)), CAST(d.delivery_address AS varbinary(max)), CAST(d.number AS varbinary(max)), CAST(d.invoice_date AS varbinary(max)), CAST(d.service_date AS varbinary(max)), CAST(d.service_period_start AS varbinary(max)), CAST(d.service_period_end AS varbinary(max)), CAST(d.order_number AS varbinary(max)), CAST(d.buyer_reference AS varbinary(max)), CAST(d.contact_person AS varbinary(max)), CAST(d.corrected_invoice_number AS varbinary(max)), CAST(d.corrected_invoice_date AS varbinary(max)), CAST(d.payment_terms AS varbinary(max)), CAST(d.due_date AS varbinary(max)), CAST(d.free_text AS varbinary(max)), CAST(d.gross_total AS varbinary(max)), CAST(d.created_at AS varbinary(max)), CAST(d.finalized_at AS varbinary(max)), CAST(d.pdf_path AS varbinary(max)), CAST(d.pdf_sha256 AS varbinary(max)), CAST(d.corrected_invoice_id AS varbinary(max)), CAST(d.is_cancellation AS varbinary(max)), CAST(d.price_mode AS varbinary(max)), CAST(d.document_type AS varbinary(max)), CAST(d.seller_order_reference AS varbinary(max)), CAST(d.valid_until AS varbinary(max)), CAST(d.intro_text AS varbinary(max)), CAST(d.offer_id AS varbinary(max)), CAST(d.review_status AS varbinary(max)), CAST(d.approved_fingerprint AS varbinary(max)), CAST(d.review_note AS varbinary(max)))
                   AND ((d.status = 'Finalized' AND i.status = 'Sent' AND i.sent_at IS NOT NULL
                         AND EXISTS (SELECT CAST(i.offer_decision AS varbinary(max)) INTERSECT SELECT CAST(d.offer_decision AS varbinary(max))))
                     OR (d.document_type = 'Offer' AND i.status = d.status
                         AND EXISTS (SELECT CAST(i.sent_at AS varbinary(max)) INTERSECT SELECT CAST(d.sent_at AS varbinary(max)))))))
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

-- Summen je Steuergruppe einer finalisierten Rechnung (wie auf der PDF), vom Programm beim Finalisieren geschrieben
CREATE TABLE ferdinand.invoice_totals (
    invoice_id    bigint NOT NULL CONSTRAINT fk_invoice_totals_invoice REFERENCES ferdinand.invoices(id),
    tax_category  nvarchar(10) COLLATE Latin1_General_100_CS_AS NOT NULL,
    tax_rate      nvarchar(20) COLLATE Latin1_General_100_CS_AS NOT NULL,
    net           nvarchar(50) COLLATE Latin1_General_100_CS_AS NOT NULL,
    tax           nvarchar(50) COLLATE Latin1_General_100_CS_AS NOT NULL,
    gross         nvarchar(50) COLLATE Latin1_General_100_CS_AS NOT NULL,
    CONSTRAINT pk_invoice_totals PRIMARY KEY (invoice_id, tax_category, tax_rate)
);
GO

CREATE TRIGGER ferdinand.trg_invoice_totals_locked ON ferdinand.invoice_totals AFTER UPDATE, DELETE AS
BEGIN
    SET NOCOUNT ON;
    THROW 50001, N'invoice_locked', 1;
END
GO

CREATE VIEW ferdinand.v_rechnungen AS
SELECT i.id,
       CASE i.status WHEN 'Draft' THEN N'Entwurf' WHEN 'Finalized' THEN N'Finalisiert' ELSE N'Versendet' END AS status,
       CASE WHEN i.kind = 'Invoice' THEN N'Rechnung' WHEN i.is_cancellation = 1 THEN N'Storno' ELSE N'Korrektur' END AS art,
       i.number AS rechnungsnummer,
       i.sender_id AS firma_id,
       s.short_name AS firma_kurzname,
       COALESCE(JSON_VALUE(i.sender_snapshot, '$.Address.Name'), JSON_VALUE(s.data, '$.Address.Name')) AS firma_name,
       TRY_CONVERT(date, i.invoice_date, 23) AS rechnungsdatum,
       TRY_CONVERT(date, i.service_date, 23) AS leistungsdatum,
       TRY_CONVERT(date, i.service_period_start, 23) AS leistungszeitraum_von,
       TRY_CONVERT(date, i.service_period_end, 23) AS leistungszeitraum_bis,
       TRY_CONVERT(date, i.due_date, 23) AS faellig_am,
       i.recipient_id AS empfaenger_id,
       JSON_VALUE(i.recipient, '$.CustomerNumber') AS kundennummer,
       JSON_VALUE(i.recipient, '$.Address.Name') AS empfaenger_name,
       JSON_VALUE(i.recipient, '$.Address.Line2') AS empfaenger_zusatz,
       JSON_VALUE(i.recipient, '$.Address.Street') AS empfaenger_strasse,
       JSON_VALUE(i.recipient, '$.Address.Postcode') AS empfaenger_plz,
       JSON_VALUE(i.recipient, '$.Address.City') AS empfaenger_ort,
       JSON_VALUE(i.recipient, '$.Address.CountryCode') AS empfaenger_land,
       JSON_VALUE(i.recipient, '$.VatId') AS empfaenger_ust_idnr,
       JSON_VALUE(i.recipient, '$.ElectronicAddress') AS empfaenger_e_rechnung_adresse,
       JSON_VALUE(i.delivery_address, '$.Name') AS lieferadresse_name,
       JSON_VALUE(i.delivery_address, '$.Street') AS lieferadresse_strasse,
       JSON_VALUE(i.delivery_address, '$.Postcode') AS lieferadresse_plz,
       JSON_VALUE(i.delivery_address, '$.City') AS lieferadresse_ort,
       i.order_number AS bestellnummer,
       i.buyer_reference AS ihre_referenz,
       i.contact_person AS ansprechpartner,
       i.payment_terms AS zahlungsbedingungen,
       i.free_text AS freitext,
       i.corrected_invoice_id AS ursprungsrechnung_id,
       i.corrected_invoice_number AS ursprungsrechnung_nummer,
       TRY_CONVERT(date, i.corrected_invoice_date, 23) AS ursprungsrechnung_datum,
       CASE i.price_mode WHEN 'Net' THEN N'netto' ELSE N'brutto' END AS preisart,
       TRY_CONVERT(decimal(18, 2), i.gross_total) AS betrag_brutto,
       t.netto AS betrag_netto,
       t.ust AS betrag_ust,
       TRY_CONVERT(datetimeoffset(7), i.created_at) AS erstellt_am,
       TRY_CONVERT(datetimeoffset(7), i.finalized_at) AS finalisiert_am,
       TRY_CONVERT(datetimeoffset(7), i.sent_at) AS versendet_am,
       i.pdf_path AS ablagepfad,
       CASE i.review_status WHEN 'InReview' THEN N'zur Prüfung' WHEN 'Approved' THEN N'freigegeben' END AS pruefstatus,
       i.seller_order_reference AS auftragsnummer,
       i.offer_id AS angebot_id
FROM ferdinand.invoices i
JOIN ferdinand.senders s ON s.id = i.sender_id
LEFT JOIN (SELECT invoice_id, SUM(TRY_CONVERT(decimal(18, 2), net)) AS netto, SUM(TRY_CONVERT(decimal(18, 2), tax)) AS ust
           FROM ferdinand.invoice_totals GROUP BY invoice_id) t ON t.invoice_id = i.id
WHERE i.document_type = 'Invoice';
GO

CREATE VIEW ferdinand.v_rechnungssummen AS
SELECT t.invoice_id AS rechnung_id,
       i.number AS rechnungsnummer,
       CASE WHEN i.kind = 'Invoice' THEN N'Rechnung' WHEN i.is_cancellation = 1 THEN N'Storno' ELSE N'Korrektur' END AS art,
       t.tax_category AS steuerkategorie,
       TRY_CONVERT(decimal(5, 2), t.tax_rate) AS steuersatz,
       TRY_CONVERT(decimal(18, 2), t.net) AS netto,
       TRY_CONVERT(decimal(18, 2), t.tax) AS ust,
       TRY_CONVERT(decimal(18, 2), t.gross) AS brutto
FROM ferdinand.invoice_totals t
JOIN ferdinand.invoices i ON i.id = t.invoice_id
WHERE i.document_type = 'Invoice';
GO

CREATE VIEW ferdinand.v_positionen AS
SELECT l.invoice_id AS rechnung_id,
       i.number AS rechnungsnummer,
       l.position,
       l.name AS bezeichnung,
       l.description AS beschreibung,
       TRY_CONVERT(decimal(18, 4), l.quantity) AS menge,
       CASE l.unit_key WHEN 'STK' THEN N'Stk' WHEN 'TSD' THEN N'Tsd. Stk' WHEN 'STD' THEN N'Std' WHEN 'TAG' THEN N'Tag' WHEN 'KG' THEN N'kg' WHEN 'M' THEN N'm' WHEN 'M2' THEN N'm²' WHEN 'L' THEN N'l' WHEN 'PAU' THEN N'pauschal' ELSE l.unit_key END AS einheit,
       l.unit_key AS einheit_code,
       TRY_CONVERT(decimal(18, 4), l.gross_unit_price) AS einzelpreis,
       CASE i.price_mode WHEN 'Net' THEN N'netto' ELSE N'brutto' END AS preisart,
       l.tax_category AS steuerkategorie,
       TRY_CONVERT(decimal(5, 2), l.tax_rate) AS steuersatz,
       l.exemption_reason AS befreiungsgrund
FROM ferdinand.invoice_lines l
JOIN ferdinand.invoices i ON i.id = l.invoice_id
WHERE i.document_type = 'Invoice';
GO

CREATE VIEW ferdinand.v_empfaenger AS
SELECT r.id,
       r.customer_number AS kundennummer,
       r.name,
       JSON_VALUE(r.data, '$.Address.Line2') AS zusatz,
       JSON_VALUE(r.data, '$.Address.Street') AS strasse,
       JSON_VALUE(r.data, '$.Address.Postcode') AS plz,
       JSON_VALUE(r.data, '$.Address.City') AS ort,
       JSON_VALUE(r.data, '$.Address.CountryCode') AS land,
       JSON_VALUE(r.data, '$.VatId') AS ust_idnr,
       JSON_VALUE(r.data, '$.DefaultContact') AS ansprechpartner,
       JSON_VALUE(r.data, '$.ElectronicAddress') AS e_rechnung_adresse,
       TRY_CONVERT(datetimeoffset(7), r.updated_at) AS geaendert_am
FROM ferdinand.recipients r;
GO

CREATE VIEW ferdinand.v_absendefirmen AS
SELECT s.id,
       s.short_name AS kurzname,
       JSON_VALUE(s.data, '$.Address.Name') AS name,
       JSON_VALUE(s.data, '$.Address.Line2') AS zusatz,
       JSON_VALUE(s.data, '$.Address.Street') AS strasse,
       JSON_VALUE(s.data, '$.Address.Postcode') AS plz,
       JSON_VALUE(s.data, '$.Address.City') AS ort,
       JSON_VALUE(s.data, '$.Address.CountryCode') AS land,
       JSON_VALUE(s.data, '$.VatId') AS ust_idnr,
       JSON_VALUE(s.data, '$.TaxNumber') AS steuernummer,
       JSON_VALUE(s.data, '$.CommercialRegister') AS handelsregister,
       JSON_VALUE(s.data, '$.Iban') AS iban,
       JSON_VALUE(s.data, '$.Bic') AS bic,
       JSON_VALUE(s.data, '$.BankName') AS bank,
       JSON_VALUE(s.data, '$.ContactName') AS kontakt_name,
       JSON_VALUE(s.data, '$.ContactPhone') AS kontakt_telefon,
       JSON_VALUE(s.data, '$.ContactEmail') AS kontakt_email,
       JSON_VALUE(s.data, '$.ElectronicAddress') AS e_rechnung_adresse,
       CASE JSON_VALUE(s.data, '$.PriceMode') WHEN 'Net' THEN N'netto' ELSE N'brutto' END AS preisart,
       TRY_CONVERT(datetimeoffset(7), s.updated_at) AS geaendert_am
FROM ferdinand.senders s;
GO

CREATE VIEW ferdinand.v_angebote AS
SELECT i.id,
       CASE i.status WHEN 'Draft' THEN N'Entwurf' WHEN 'Finalized' THEN N'Erstellt' ELSE N'Versendet' END AS status,
       i.number AS angebotsnummer,
       i.sender_id AS firma_id,
       s.short_name AS firma_kurzname,
       COALESCE(JSON_VALUE(i.sender_snapshot, '$.Address.Name'), JSON_VALUE(s.data, '$.Address.Name')) AS firma_name,
       TRY_CONVERT(date, i.invoice_date, 23) AS angebotsdatum,
       TRY_CONVERT(date, i.valid_until, 23) AS gueltig_bis,
       i.recipient_id AS empfaenger_id,
       JSON_VALUE(i.recipient, '$.CustomerNumber') AS kundennummer,
       JSON_VALUE(i.recipient, '$.Address.Name') AS empfaenger_name,
       JSON_VALUE(i.recipient, '$.Address.City') AS empfaenger_ort,
       i.order_number AS bestellnummer,
       i.buyer_reference AS ihre_referenz,
       i.contact_person AS ansprechpartner,
       i.seller_order_reference AS auftragsnummer,
       i.intro_text AS einleitung,
       i.payment_terms AS zahlungsbedingungen,
       i.free_text AS freitext,
       CASE i.price_mode WHEN 'Net' THEN N'netto' ELSE N'brutto' END AS preisart,
       TRY_CONVERT(decimal(18, 2), i.gross_total) AS betrag_brutto,
       CASE i.offer_decision WHEN 'Accepted' THEN N'angenommen' WHEN 'Rejected' THEN N'abgelehnt' END AS entscheidung,
       CAST(CASE WHEN EXISTS (SELECT 1 FROM ferdinand.invoices r WHERE r.offer_id = i.id AND r.status <> 'Draft')
                 THEN 1 ELSE 0 END AS bit) AS abgerechnet,
       TRY_CONVERT(datetimeoffset(7), i.created_at) AS angelegt_am,
       TRY_CONVERT(datetimeoffset(7), i.finalized_at) AS erstellt_am,
       TRY_CONVERT(datetimeoffset(7), i.sent_at) AS versendet_am,
       i.pdf_path AS ablagepfad
FROM ferdinand.invoices i
JOIN ferdinand.senders s ON s.id = i.sender_id
WHERE i.document_type = 'Offer';
GO

CREATE VIEW ferdinand.v_angebotspositionen AS
SELECT l.invoice_id AS angebot_id,
       i.number AS angebotsnummer,
       l.position,
       l.name AS bezeichnung,
       l.description AS beschreibung,
       TRY_CONVERT(decimal(18, 4), l.quantity) AS menge,
       CASE l.unit_key WHEN 'STK' THEN N'Stk' WHEN 'TSD' THEN N'Tsd. Stk' WHEN 'STD' THEN N'Std' WHEN 'TAG' THEN N'Tag' WHEN 'KG' THEN N'kg' WHEN 'M' THEN N'm' WHEN 'M2' THEN N'm²' WHEN 'L' THEN N'l' WHEN 'PAU' THEN N'pauschal' ELSE l.unit_key END AS einheit,
       l.unit_key AS einheit_code,
       TRY_CONVERT(decimal(18, 4), l.gross_unit_price) AS einzelpreis,
       CASE i.price_mode WHEN 'Net' THEN N'netto' ELSE N'brutto' END AS preisart,
       l.tax_category AS steuerkategorie,
       TRY_CONVERT(decimal(5, 2), l.tax_rate) AS steuersatz,
       l.exemption_reason AS befreiungsgrund
FROM ferdinand.invoice_lines l
JOIN ferdinand.invoices i ON i.id = l.invoice_id
WHERE i.document_type = 'Offer';
GO

CREATE ROLE ferdinand_auswertung AUTHORIZATION dbo;
GRANT SELECT ON ferdinand.v_rechnungen TO ferdinand_auswertung;
GRANT SELECT ON ferdinand.v_rechnungssummen TO ferdinand_auswertung;
GRANT SELECT ON ferdinand.v_positionen TO ferdinand_auswertung;
GRANT SELECT ON ferdinand.v_empfaenger TO ferdinand_auswertung;
GRANT SELECT ON ferdinand.v_absendefirmen TO ferdinand_auswertung;
GRANT SELECT ON ferdinand.v_angebote TO ferdinand_auswertung;
GRANT SELECT ON ferdinand.v_angebotspositionen TO ferdinand_auswertung;
GO

CREATE ROLE ferdinand_benutzer AUTHORIZATION dbo;
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::ferdinand TO ferdinand_benutzer;
DENY INSERT, UPDATE, DELETE ON ferdinand.schema_info TO ferdinand_benutzer;
DENY UPDATE, DELETE ON ferdinand.audit_log TO ferdinand_benutzer;
INSERT INTO ferdinand.schema_info (version) VALUES (8);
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
-- Auswertungen (z. B. andere Anwendungen, Berichte): Konten in die Rolle ferdinand_auswertung aufnehmen – sie liest
-- nur die Sichten ferdinand.v_rechnungen, v_rechnungssummen, v_positionen, v_empfaenger, v_absendefirmen,
-- v_angebote, v_angebotspositionen:
--   ALTER ROLE ferdinand_auswertung ADD MEMBER [DOMAENE\Auswertung];
--
-- Notfall: vergessene Admin-PIN entfernen
--   DELETE FROM ferdinand.settings WHERE "key" = N'admin_pin';
