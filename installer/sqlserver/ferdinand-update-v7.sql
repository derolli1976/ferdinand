-- FERDInAND: Update der Datenbank auf SQL Server von Schemaversion 2 (FERDInAND 0.7.x) auf 7 (ab 0.8.0)
--
-- Legt im Schema ferdinand an: user_settings (Einstellungen je Benutzer, z. B. Spalten der Rechnungsliste),
-- invoice_totals (Summen je Steuergruppe, ergänzt FERDInAND beim ersten Start für vorhandene Rechnungen), die
-- Auswertungssichten v_rechnungen, v_rechnungssummen, v_positionen, v_empfaenger, v_absendefirmen und die Rolle
-- ferdinand_auswertung (nur Lesen der Sichten). Ab Version 7 zählen SQLite und SQL Server dieselbe Schemaversion
-- (daher der Sprung von 2 auf 7). Vorhandene Daten bleiben unverändert. Vorher alle Benutzer FERDInAND beenden lassen und die Datenbank sichern; danach
-- FERDInAND auf allen Arbeitsplätzen auf die neue Version aktualisieren. Mit einem Konto mit db_owner-Rechten
-- ausführen:
--   sqlcmd -S <Server> -d <Datenbank> -E -i ferdinand-update-v7.sql
-- Steht die Datenbank noch auf Schemaversion 1 (FERDInAND 0.6.x), vorher ferdinand-update-v2.sql ausführen.
-- Bricht ohne Änderung ab, wenn die Datenbank nicht auf Schemaversion 2 steht.
--
-- Dieses Skript wird aus dem Programmcode erzeugt (SqlServerSchema.UpdateScriptV7) – nicht von Hand ändern.

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'ferdinand.schema_info', N'U') IS NULL OR (SELECT MAX(version) FROM ferdinand.schema_info) <> 2
BEGIN
    RAISERROR(N'Die Datenbank steht nicht auf Schemaversion 2 – das Update-Skript wurde nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
GO

BEGIN TRANSACTION;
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
       i.pdf_path AS ablagepfad
FROM ferdinand.invoices i
JOIN ferdinand.senders s ON s.id = i.sender_id
LEFT JOIN (SELECT invoice_id, SUM(TRY_CONVERT(decimal(18, 2), net)) AS netto, SUM(TRY_CONVERT(decimal(18, 2), tax)) AS ust
           FROM ferdinand.invoice_totals GROUP BY invoice_id) t ON t.invoice_id = i.id;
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
JOIN ferdinand.invoices i ON i.id = t.invoice_id;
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
JOIN ferdinand.invoices i ON i.id = l.invoice_id;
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

CREATE ROLE ferdinand_auswertung AUTHORIZATION dbo;
GRANT SELECT ON ferdinand.v_rechnungen TO ferdinand_auswertung;
GRANT SELECT ON ferdinand.v_rechnungssummen TO ferdinand_auswertung;
GRANT SELECT ON ferdinand.v_positionen TO ferdinand_auswertung;
GRANT SELECT ON ferdinand.v_empfaenger TO ferdinand_auswertung;
GRANT SELECT ON ferdinand.v_absendefirmen TO ferdinand_auswertung;
GO

IF @@TRANCOUNT = 1 AND OBJECT_ID(N'ferdinand.invoice_totals', N'U') IS NOT NULL
BEGIN
    UPDATE ferdinand.schema_info SET version = 7;
    COMMIT TRANSACTION;
    PRINT N'Update auf Schemaversion 7 abgeschlossen.';
END
ELSE
BEGIN
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldungen oben).', 16, 1);
END
GO

SET NOEXEC OFF;
GO
