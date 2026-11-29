-- FERDInAND: Update der Datenbank auf SQL Server von Schemaversion 7 (FERDInAND 0.8.x) auf 8
--
-- Ergänzt im Schema ferdinand die Tabelle invoices um Spalten für Angebote (Belegart, gültig bis, Einleitung,
-- Entscheidung, Bezug Rechnung → Angebot), die Prüfung vor dem Finalisieren und die eigene Auftragsnummer;
-- erneuert den Sperr-Trigger der Rechnungen und den Index der Nummern (eigener Nummernkreis je Belegart).
-- Die Sichten v_rechnungen, v_rechnungssummen und v_positionen enthalten danach nur Rechnungen (mit drei
-- zusätzlichen Spalten am Ende); neu sind v_angebote und v_angebotspositionen. Die Leserechte der Rolle
-- ferdinand_auswertung werden neu vergeben. Vorhandene Daten bleiben unverändert (alle Belege werden Rechnungen).
-- Vorher alle Benutzer FERDInAND beenden lassen und die Datenbank sichern; danach FERDInAND auf allen
-- Arbeitsplätzen auf die neue Version aktualisieren. Mit einem Konto mit db_owner-Rechten ausführen:
--   sqlcmd -S <Server> -d <Datenbank> -E -b -i ferdinand-update-v8.sql
-- Steht die Datenbank auf einer älteren Schemaversion, vorher die Update-Skripte bis Version 7 ausführen.
-- Bricht ohne Änderung ab, wenn die Datenbank nicht auf Schemaversion 7 steht. Scheitert ein Schritt, wird
-- alles zurückgenommen, und die weiteren Schritte werden nicht ausgeführt (auch ohne -b und in Management Studio).
--
-- Dieses Skript wird aus dem Programmcode erzeugt (SqlServerSchema.UpdateScriptV8) – nicht von Hand ändern.

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'ferdinand.schema_info', N'U') IS NULL OR (SELECT MAX(version) FROM ferdinand.schema_info) <> 7
BEGIN
    RAISERROR(N'Die Datenbank steht nicht auf Schemaversion 7 – das Update-Skript wurde nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
GO

BEGIN TRANSACTION;
GO

ALTER TABLE ferdinand.invoices ADD
    document_type nvarchar(20) COLLATE Latin1_General_100_CS_AS NOT NULL CONSTRAINT df_invoices_document_type DEFAULT 'Invoice' CONSTRAINT ck_invoices_document_type CHECK (document_type IN ('Invoice', 'Offer')),
    seller_order_reference nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    valid_until nvarchar(10) COLLATE Latin1_General_100_CS_AS NULL,
    intro_text nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL,
    offer_id bigint NULL CONSTRAINT fk_invoices_offer REFERENCES ferdinand.invoices(id),
    offer_decision nvarchar(20) COLLATE Latin1_General_100_CS_AS NULL CONSTRAINT ck_invoices_offer_decision CHECK (offer_decision IN ('Accepted', 'Rejected')),
    review_status nvarchar(20) COLLATE Latin1_General_100_CS_AS NULL CONSTRAINT ck_invoices_review_status CHECK (review_status IN ('InReview', 'Approved')),
    approved_fingerprint nvarchar(64) COLLATE Latin1_General_100_CS_AS NULL,
    review_note nvarchar(max) COLLATE Latin1_General_100_CS_AS NULL;
GO

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
GO

ALTER TABLE ferdinand.invoices ADD
    CONSTRAINT ck_invoices_offer_kind CHECK (document_type = 'Invoice' OR kind = 'Invoice'),
    CONSTRAINT ck_invoices_offer_ref CHECK (offer_id IS NULL OR document_type = 'Invoice'),
    CONSTRAINT ck_invoices_offer_decision_state CHECK (offer_decision IS NULL OR document_type = 'Offer' AND status <> 'Draft'),
    CONSTRAINT ck_invoices_review_type CHECK (review_status IS NULL OR document_type = 'Invoice');
DROP INDEX ux_invoices_sender_number ON ferdinand.invoices;
CREATE UNIQUE INDEX ux_invoices_sender_number ON ferdinand.invoices(sender_id, document_type, number) WHERE status <> 'Draft';
CREATE INDEX ix_invoices_offer ON ferdinand.invoices(offer_id) WHERE offer_id IS NOT NULL;
GO

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
GO

DROP TRIGGER ferdinand.trg_invoices_locked;
GO

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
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

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
GO

DROP VIEW ferdinand.v_rechnungen;
DROP VIEW ferdinand.v_rechnungssummen;
DROP VIEW ferdinand.v_positionen;
DROP VIEW ferdinand.v_empfaenger;
DROP VIEW ferdinand.v_absendefirmen;
GO

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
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

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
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

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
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

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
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

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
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

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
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

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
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

IF @@TRANCOUNT = 0
BEGIN
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
GO

IF @@TRANCOUNT = 1 AND OBJECT_ID(N'ferdinand.v_angebote', N'V') IS NOT NULL
BEGIN
    GRANT SELECT ON ferdinand.v_rechnungen TO ferdinand_auswertung;
    GRANT SELECT ON ferdinand.v_rechnungssummen TO ferdinand_auswertung;
    GRANT SELECT ON ferdinand.v_positionen TO ferdinand_auswertung;
    GRANT SELECT ON ferdinand.v_empfaenger TO ferdinand_auswertung;
    GRANT SELECT ON ferdinand.v_absendefirmen TO ferdinand_auswertung;
    GRANT SELECT ON ferdinand.v_angebote TO ferdinand_auswertung;
    GRANT SELECT ON ferdinand.v_angebotspositionen TO ferdinand_auswertung;
    UPDATE ferdinand.schema_info SET version = 8;
    COMMIT TRANSACTION;
    PRINT N'Update auf Schemaversion 8 abgeschlossen.';
END
ELSE
BEGIN
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldungen oben).', 16, 1);
END
GO

SET NOEXEC OFF;
GO
