namespace Ferdinand.Data;

/// <summary>
/// Datenbankschema für SQL Server (ab 2019, Kompatibilitätsgrad 150) im eigenen Datenbankschema <see cref="Name"/>, damit
/// sich Ferdinand eine Datenbank mit anderen Anwendungen teilen kann. Das Programm führt keine DDL aus: Die IT richtet die
/// Datenbank mit dem Skript <see cref="SetupScript"/> ein (eingecheckt als <c>installer/sqlserver/ferdinand-einrichtung.sql</c>).
/// <list type="bullet">
/// <item>Gleiche Tabellen und Spalten wie <see cref="SqliteSchema"/>; Beträge, Datumswerte und Zeitpunkte als Text.</item>
/// <item>Jede Textspalte mit ausdrücklicher Sortierfolge – die Standard-Sortierfolge der Datenbank ist unbekannt. Ohne
/// Groß-/Kleinschreibung (<see cref="CaseInsensitive"/>) nur, wo SQLite <c>COLLATE NOCASE</c> nutzt (Kundennummer,
/// Ablagepfad), sonst <see cref="CaseSensitive"/> wie der Binärvergleich von SQLite.</item>
/// <item>Sperr-Trigger als <c>AFTER</c>-Trigger mit <c>THROW</c>; Vergleich byteweise (Groß-/Kleinschreibung und
/// Leerzeichen am Ende zählen), da <c>IS DISTINCT FROM</c> erst ab SQL Server 2022 verfügbar ist.</item>
/// <item>Rechnungs-PDFs in <c>invoice_documents</c> (nur Einfügen, nie Ändern oder Löschen).</item>
/// <item>Schemaversion in <c>schema_info</c>; Änderungen nur mit neuer Version und Update-Skript der IT.</item>
/// </list>
/// </summary>
internal static class SqlServerSchema
{
    /// <summary>Name des Datenbankschemas.</summary>
    public const string Name = "ferdinand";

    /// <summary>Datenbankrolle der Programmbenutzer (Lesen und Schreiben im Schema, keine DDL).</summary>
    public const string Role = "ferdinand_benutzer";

    /// <summary>
    /// Schemaversion (Tabelle <c>schema_info</c>). 1 = FERDInAND 0.6.x; 2 = Bearbeitungsprotokoll (0.7.x); ab 7 gemeinsame
    /// Zählung mit <see cref="SqliteSchema.Version"/> (Sprung 2 → 7): 7 = Einstellungen je Benutzer (0.8.x), 8 = Angebote,
    /// Prüfung vor dem Finalisieren, eigene Auftragsnummer.
    /// </summary>
    public const int Version = 8;

    /// <summary>Fehlernummer der Sperr-Trigger des Bearbeitungsprotokolls (Meldung <see cref="SqlDialect.AuditLockedMessage"/>).</summary>
    public const int AuditLockedErrorNumber = 50002;

    public const string CaseInsensitive = "Latin1_General_100_CI_AS";
    public const string CaseSensitive = "Latin1_General_100_CS_AS";

    /// <summary>Fehlernummer der Sperr-Trigger (<c>THROW</c>, Meldung <see cref="SqlDialect.LockedMessage"/>).</summary>
    public const int LockedErrorNumber = 50001;

    private const string Cs = "COLLATE " + CaseSensitive;
    private const string Ci = "COLLATE " + CaseInsensitive;
    private static readonly string Locked = $"THROW {LockedErrorNumber}, N'{SqlDialect.LockedMessage}', 1;";

    /// <summary>Byteweiser Vergleich einer Spalte (NULL-sicher über <c>INTERSECT</c>).</summary>
    private static string Bytes(string alias, string column) => $"CAST({alias}.{column} AS varbinary(max))";

    private static string LockTrigger()
    {
        var newValues = string.Join(", ", InvoiceMapping.LockedColumns.Select(c => Bytes("i", c)));
        var oldValues = string.Join(", ", InvoiceMapping.LockedColumns.Select(c => Bytes("d", c)));
        return $"""
            CREATE TRIGGER {Name}.trg_invoices_locked ON {Name}.invoices AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (
                    SELECT 1 FROM deleted d JOIN inserted i ON i.id = d.id
                    WHERE d.status <> 'Draft'
                      AND NOT (EXISTS (SELECT {newValues}
                                       INTERSECT
                                       SELECT {oldValues})
                               AND ((d.status = 'Finalized' AND i.status = 'Sent' AND i.sent_at IS NOT NULL
                                     AND EXISTS (SELECT {Bytes("i", "offer_decision")} INTERSECT SELECT {Bytes("d", "offer_decision")}))
                                 OR (d.document_type = 'Offer' AND i.status = d.status
                                     AND EXISTS (SELECT {Bytes("i", "sent_at")} INTERSECT SELECT {Bytes("d", "sent_at")})))))
                    {Locked}
            END
            """;
    }

    /// <summary>
    /// Spalten von Schema 8 am Ende von <c>invoices</c> – beim Anlegen und im Update-Skript (<c>ALTER TABLE … ADD</c>)
    /// wörtlich gleich.
    /// </summary>
    private static readonly string[] Version8Columns =
    [
        $"document_type nvarchar(20) {Cs} NOT NULL CONSTRAINT df_invoices_document_type DEFAULT 'Invoice' CONSTRAINT ck_invoices_document_type CHECK (document_type IN ('Invoice', 'Offer'))",
        $"seller_order_reference nvarchar(max) {Cs} NULL",
        $"valid_until nvarchar(10) {Cs} NULL",
        $"intro_text nvarchar(max) {Cs} NULL",
        $"offer_id bigint NULL CONSTRAINT fk_invoices_offer REFERENCES {Name}.invoices(id)",
        $"offer_decision nvarchar(20) {Cs} NULL CONSTRAINT ck_invoices_offer_decision CHECK (offer_decision IN ('Accepted', 'Rejected'))",
        $"review_status nvarchar(20) {Cs} NULL CONSTRAINT ck_invoices_review_status CHECK (review_status IN ('InReview', 'Approved'))",
        $"approved_fingerprint nvarchar(64) {Cs} NULL",
        $"review_note nvarchar(max) {Cs} NULL",
    ];

    /// <summary>Regeln von Schema 8 über mehrere Spalten (Angebote sind keine Korrekturen, Entscheidung nur bei erstellten Angeboten …).</summary>
    private static readonly string[] Version8Checks =
    [
        "CONSTRAINT ck_invoices_offer_kind CHECK (document_type = 'Invoice' OR kind = 'Invoice')",
        "CONSTRAINT ck_invoices_offer_ref CHECK (offer_id IS NULL OR document_type = 'Invoice')",
        "CONSTRAINT ck_invoices_offer_decision_state CHECK (offer_decision IS NULL OR document_type = 'Offer' AND status <> 'Draft')",
        "CONSTRAINT ck_invoices_review_type CHECK (review_status IS NULL OR document_type = 'Invoice')",
    ];

    /// <summary>Nummern je Absendefirma und Belegart eindeutig; Index auf den Bezug Rechnung → Angebot.</summary>
    private const string NumberIndexes = $"""
        CREATE UNIQUE INDEX ux_invoices_sender_number ON {Name}.invoices(sender_id, document_type, number) WHERE status <> 'Draft';
        CREATE INDEX ix_invoices_offer ON {Name}.invoices(offer_id) WHERE offer_id IS NOT NULL;
        """;

    /// <summary>Batches zum Anlegen der Tabellen und Trigger (ohne Rolle und Prüfungen, siehe <see cref="SetupScript"/>).</summary>
    public static IReadOnlyList<string> CreateBatches() =>
    [
        $"CREATE SCHEMA {Name} AUTHORIZATION dbo;",
        $"""
        CREATE TABLE {Name}.schema_info (
            version  int NOT NULL
        );

        CREATE TABLE {Name}.senders (
            id                  bigint IDENTITY(1, 1) NOT NULL CONSTRAINT pk_senders PRIMARY KEY,
            short_name          nvarchar(max) {Cs} NOT NULL,
            data                nvarchar(max) {Cs} NOT NULL,          -- JSON: SenderCompany
            template_pdf        varbinary(max) NULL,
            template_file_name  nvarchar(max) {Cs} NULL,
            layout_json         nvarchar(max) {Cs} NULL,
            updated_at          nvarchar(40) {Cs} NOT NULL
        );

        CREATE TABLE {Name}.recipients (
            id               bigint IDENTITY(1, 1) NOT NULL CONSTRAINT pk_recipients PRIMARY KEY,
            name             nvarchar(max) {Cs} NOT NULL,           -- für Suche
            data             nvarchar(max) {Cs} NOT NULL,           -- JSON: Recipient
            updated_at       nvarchar(40) {Cs} NOT NULL,
            customer_number  nvarchar(400) {Ci} NULL                -- eindeutig ohne Groß-/Kleinschreibung
        );
        CREATE UNIQUE INDEX ux_recipients_customer_number ON {Name}.recipients(customer_number) WHERE customer_number IS NOT NULL;

        CREATE TABLE {Name}.settings (
            "key"  nvarchar(200) {Cs} NOT NULL CONSTRAINT pk_settings PRIMARY KEY,
            value  nvarchar(max) {Cs} NOT NULL
        );

        CREATE TABLE {Name}.invoices (
            id                        bigint IDENTITY(1, 1) NOT NULL CONSTRAINT pk_invoices PRIMARY KEY,
            status                    nvarchar(20) {Cs} NOT NULL CONSTRAINT ck_invoices_status CHECK (status IN ('Draft', 'Finalized', 'Sent')),
            kind                      nvarchar(20) {Cs} NOT NULL CONSTRAINT ck_invoices_kind CHECK (kind IN ('Invoice', 'Correction')),
            sender_id                 bigint NOT NULL CONSTRAINT fk_invoices_sender REFERENCES {Name}.senders(id),
            sender_snapshot           nvarchar(max) {Cs} NULL,       -- JSON, ab Finalisierung
            recipient_id              bigint NULL,                  -- nur Verweis zur Wiederverwendung, kein FK
            recipient                 nvarchar(max) {Cs} NOT NULL,   -- JSON: Recipient (Stand dieser Rechnung)
            delivery_address          nvarchar(max) {Cs} NULL,       -- JSON: Address
            number                    nvarchar(400) {Cs} NULL,
            invoice_date              nvarchar(10) {Cs} NOT NULL,
            service_date              nvarchar(10) {Cs} NULL,
            service_period_start      nvarchar(10) {Cs} NULL,
            service_period_end        nvarchar(10) {Cs} NULL,
            order_number              nvarchar(max) {Cs} NULL,
            buyer_reference           nvarchar(max) {Cs} NULL,
            contact_person            nvarchar(max) {Cs} NULL,
            corrected_invoice_number  nvarchar(max) {Cs} NULL,
            corrected_invoice_date    nvarchar(10) {Cs} NULL,
            payment_terms             nvarchar(max) {Cs} NULL,
            due_date                  nvarchar(10) {Cs} NULL,
            free_text                 nvarchar(max) {Cs} NULL,
            gross_total               nvarchar(50) {Cs} NOT NULL,
            created_at                nvarchar(40) {Cs} NOT NULL,
            finalized_at              nvarchar(40) {Cs} NULL,
            sent_at                   nvarchar(40) {Cs} NULL,
            pdf_path                  nvarchar(400) {Ci} NULL,
            pdf_sha256                nvarchar(64) {Cs} NULL,
            corrected_invoice_id      bigint NULL CONSTRAINT fk_invoices_corrected REFERENCES {Name}.invoices(id),
            is_cancellation           int NOT NULL CONSTRAINT df_invoices_is_cancellation DEFAULT 0
                                      CONSTRAINT ck_invoices_is_cancellation CHECK (is_cancellation IN (0, 1)),
            price_mode                nvarchar(10) {Cs} NOT NULL CONSTRAINT df_invoices_price_mode DEFAULT 'Gross'
                                      CONSTRAINT ck_invoices_price_mode CHECK (price_mode IN ('Gross', 'Net')),
            CONSTRAINT ck_invoices_final CHECK (status = 'Draft' OR (number IS NOT NULL AND sender_snapshot IS NOT NULL
                                                AND finalized_at IS NOT NULL AND pdf_sha256 IS NOT NULL)),
            CONSTRAINT ck_invoices_sent CHECK (status <> 'Sent' OR sent_at IS NOT NULL),
            {string.Join(",\n            ", Version8Columns)},
            {string.Join(",\n            ", Version8Checks)}
        );
        {NumberIndexes}
        CREATE INDEX ix_invoices_status ON {Name}.invoices(status);
        CREATE INDEX ix_invoices_corrected ON {Name}.invoices(corrected_invoice_id) WHERE corrected_invoice_id IS NOT NULL;
        -- NULL zählt in SQL Server als Wert: ohne Datei (PDF nur in der Datenbank) kein Eintrag im Index
        CREATE UNIQUE INDEX ux_invoices_pdf_path ON {Name}.invoices(pdf_path) WHERE status <> 'Draft' AND pdf_path IS NOT NULL;

        CREATE TABLE {Name}.invoice_lines (
            invoice_id        bigint NOT NULL CONSTRAINT fk_invoice_lines_invoice REFERENCES {Name}.invoices(id) ON DELETE CASCADE,
            position          int NOT NULL CONSTRAINT ck_invoice_lines_position CHECK (position BETWEEN 1 AND 3),
            name              nvarchar(max) {Cs} NOT NULL,
            description       nvarchar(max) {Cs} NULL,
            quantity          nvarchar(50) {Cs} NOT NULL,
            unit_key          nvarchar(20) {Cs} NOT NULL,
            gross_unit_price  nvarchar(50) {Cs} NOT NULL,           -- Einzelpreis in der Preisart der Rechnung
            tax_category      nvarchar(10) {Cs} NOT NULL,
            tax_rate          nvarchar(20) {Cs} NOT NULL,
            exemption_reason  nvarchar(max) {Cs} NULL,
            CONSTRAINT pk_invoice_lines PRIMARY KEY (invoice_id, position)
        );

        -- Rechnungs-PDF, eingefügt in derselben Transaktion wie das Finalisieren
        CREATE TABLE {Name}.invoice_documents (
            invoice_id  bigint NOT NULL CONSTRAINT pk_invoice_documents PRIMARY KEY
                        CONSTRAINT fk_invoice_documents_invoice REFERENCES {Name}.invoices(id),
            pdf         varbinary(max) NOT NULL
        );
        """,
        // GoBD: finalisierte Rechnungen und ihre PDFs sind unveränderlich
        $"""
        CREATE TRIGGER {Name}.trg_invoices_no_delete ON {Name}.invoices AFTER DELETE AS
        BEGIN
            SET NOCOUNT ON;
            IF EXISTS (SELECT 1 FROM deleted WHERE status <> 'Draft')
                {Locked}
        END
        """,
        LockTrigger(),
        $"""
        CREATE TRIGGER {Name}.trg_lines_locked ON {Name}.invoice_lines AFTER INSERT, UPDATE, DELETE AS
        BEGIN
            SET NOCOUNT ON;
            IF EXISTS (SELECT 1 FROM inserted l JOIN {Name}.invoices i ON i.id = l.invoice_id WHERE i.status <> 'Draft')
            OR EXISTS (SELECT 1 FROM deleted l JOIN {Name}.invoices i ON i.id = l.invoice_id WHERE i.status <> 'Draft')
                {Locked}
        END
        """,
        $"""
        CREATE TRIGGER {Name}.trg_invoice_documents_locked ON {Name}.invoice_documents AFTER UPDATE, DELETE AS
        BEGIN
            SET NOCOUNT ON;
            {Locked}
        END
        """,
        .. AuditLogBatches(),
        .. Version7Tables(),
        .. ViewBatches(),
        ReportRoleBatch(Views),
        $"""
        CREATE ROLE {Role} AUTHORIZATION dbo;
        GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::{Name} TO {Role};
        DENY INSERT, UPDATE, DELETE ON {Name}.schema_info TO {Role};
        {AuditLogRights}
        INSERT INTO {Name}.schema_info (version) VALUES ({Version});
        """,
    ];

    /// <summary>
    /// Bearbeitungsprotokoll (ab Schema 2): eine Zeile je ändernder Aktion, in derselben Transaktion wie die Änderung.
    /// Zeitpunkt, Benutzer und Rechner setzt der Server (Vorgabewerte); ein Trigger lehnt Einträge ab, deren Benutzer
    /// nicht dem tatsächlichen Login entspricht (<c>ORIGINAL_LOGIN()</c>, auch unter <c>EXECUTE AS</c>). Einträge sind
    /// unveränderbar und nicht löschbar.
    /// </summary>
    private static IReadOnlyList<string> AuditLogBatches() =>
    [
        $"""
        CREATE TABLE {Name}.audit_log (
            id         bigint IDENTITY(1, 1) NOT NULL CONSTRAINT pk_audit_log PRIMARY KEY,
            at         nvarchar(40) {Cs} NOT NULL CONSTRAINT df_audit_log_at DEFAULT CONVERT(nvarchar(40), SYSDATETIMEOFFSET(), 127),
            user_name  nvarchar(256) {Cs} NOT NULL CONSTRAINT df_audit_log_user DEFAULT ORIGINAL_LOGIN(),
            machine    nvarchar(256) {Cs} NULL CONSTRAINT df_audit_log_machine DEFAULT HOST_NAME(),
            entity     nvarchar(20) {Cs} NOT NULL CONSTRAINT ck_audit_log_entity CHECK (entity IN ('invoice', 'sender', 'recipient', 'setting')),
            entity_id  bigint NULL,
            label      nvarchar(400) {Cs} NULL,
            action     nvarchar(50) {Cs} NOT NULL,
            changes    nvarchar(max) {Cs} NULL                 -- JSON: geänderte Felder (alt → neu)
        );
        CREATE INDEX ix_audit_log_entity ON {Name}.audit_log(entity, entity_id, id);
        CREATE INDEX ix_audit_log_at ON {Name}.audit_log(at);
        """,
        $"""
        CREATE TRIGGER {Name}.trg_audit_log_user ON {Name}.audit_log AFTER INSERT AS
        BEGIN
            SET NOCOUNT ON;
            IF EXISTS (SELECT 1 FROM inserted WHERE user_name <> ORIGINAL_LOGIN() {Cs})
                THROW {AuditLockedErrorNumber}, N'{SqlDialect.AuditLockedMessage}', 1;
        END
        """,
        $"""
        CREATE TRIGGER {Name}.trg_audit_log_locked ON {Name}.audit_log AFTER UPDATE, DELETE AS
        BEGIN
            SET NOCOUNT ON;
            THROW {AuditLockedErrorNumber}, N'{SqlDialect.AuditLockedMessage}', 1;
        END
        """,
    ];

    /// <summary>
    /// Einstellungen je Benutzer (ab Schema 7), z. B. die Spalten der Rechnungsliste. Den Benutzer setzt der Server
    /// (<c>ORIGINAL_LOGIN()</c>); das Programm liest und schreibt nur die Zeilen des angemeldeten Benutzers.
    /// </summary>
    private static string UserSettingsBatch() => $"""
        CREATE TABLE {Name}.user_settings (
            user_name  nvarchar(256) {Ci} NOT NULL CONSTRAINT df_user_settings_user DEFAULT ORIGINAL_LOGIN(),
            "key"      nvarchar(200) {Cs} NOT NULL,
            value      nvarchar(max) {Cs} NOT NULL,
            CONSTRAINT pk_user_settings PRIMARY KEY (user_name, "key")
        );
        """;

    /// <summary>Datenbankrolle für Auswertungen: liest nur die Sichten (<c>v_…</c>), nicht die Tabellen.</summary>
    public const string ReportRole = "ferdinand_auswertung";

    /// <summary>Namen der Auswertungssichten (für Rechte und Tests).</summary>
    public static readonly IReadOnlyList<string> Views =
        ["v_rechnungen", "v_rechnungssummen", "v_positionen", "v_empfaenger", "v_absendefirmen", "v_angebote", "v_angebotspositionen"];

    /// <summary>Sichten von Schema 7 (eingefroren für <see cref="UpdateScriptV7"/>).</summary>
    private static readonly IReadOnlyList<string> ViewsV7 = ["v_rechnungen", "v_rechnungssummen", "v_positionen", "v_empfaenger", "v_absendefirmen"];

    private static string GrantViews(IEnumerable<string> views) => string.Join("\n", views.Select(v => $"GRANT SELECT ON {Name}.{v} TO {ReportRole};"));

    private static string ReportRoleBatch(IReadOnlyList<string> views) => $"""
        CREATE ROLE {ReportRole} AUTHORIZATION dbo;
        {GrantViews(views)}
        """;

    /// <summary>Schema 7 im Stand von 0.8 (für <see cref="UpdateScriptV7"/>): Tabellen, Sichten von damals und ihre Rolle.</summary>
    private static IReadOnlyList<string> Version7Batches() =>
    [
        .. Version7Tables(),
        .. ViewBatchesV7(),
        ReportRoleBatch(ViewsV7),
    ];

    /// <summary>Tabellen von Schema 7: Einstellungen je Benutzer, Summen je Steuergruppe.</summary>
    private static IReadOnlyList<string> Version7Tables() =>
    [
        UserSettingsBatch(),
        $"""
        -- Summen je Steuergruppe einer finalisierten Rechnung (wie auf der PDF), vom Programm beim Finalisieren geschrieben
        CREATE TABLE {Name}.invoice_totals (
            invoice_id    bigint NOT NULL CONSTRAINT fk_invoice_totals_invoice REFERENCES {Name}.invoices(id),
            tax_category  nvarchar(10) {Cs} NOT NULL,
            tax_rate      nvarchar(20) {Cs} NOT NULL,
            net           nvarchar(50) {Cs} NOT NULL,
            tax           nvarchar(50) {Cs} NOT NULL,
            gross         nvarchar(50) {Cs} NOT NULL,
            CONSTRAINT pk_invoice_totals PRIMARY KEY (invoice_id, tax_category, tax_rate)
        );
        """,
        $"""
        CREATE TRIGGER {Name}.trg_invoice_totals_locked ON {Name}.invoice_totals AFTER UPDATE, DELETE AS
        BEGIN
            SET NOCOUNT ON;
            {Locked}
        END
        """,
    ];

    /// <summary>
    /// Umstellung von Schema 7 auf 8 (Update-Skript): neue Spalten und Regeln, Sperr-Trigger, Nummern je Belegart,
    /// Sichten nur für Rechnungen und neue Angebotssichten.
    /// </summary>
    private static IReadOnlyList<string> Version8Batches() =>
    [
        $"ALTER TABLE {Name}.invoices ADD\n    {string.Join(",\n    ", Version8Columns)};",
        $"""
        ALTER TABLE {Name}.invoices ADD
            {string.Join(",\n    ", Version8Checks)};
        DROP INDEX ux_invoices_sender_number ON {Name}.invoices;
        {NumberIndexes}
        """,
        $"DROP TRIGGER {Name}.trg_invoices_locked;",
        LockTrigger(),
        $"DROP VIEW {Name}.v_rechnungen;\nDROP VIEW {Name}.v_rechnungssummen;\nDROP VIEW {Name}.v_positionen;\nDROP VIEW {Name}.v_empfaenger;\nDROP VIEW {Name}.v_absendefirmen;",
        .. ViewBatches(),
    ];

    private static string Date(string column) => $"TRY_CONVERT(date, {column}, 23)";
    private static string Time(string column) => $"TRY_CONVERT(datetimeoffset(7), {column})";
    private static string Amount(string column) => $"TRY_CONVERT(decimal(18, 2), {column})";
    private static string Json(string column, string path) => $"JSON_VALUE({column}, '{path}')";

    private static string Art(string i) => $"CASE WHEN {i}.kind = 'Invoice' THEN N'Rechnung' WHEN {i}.is_cancellation = 1 THEN N'Storno' ELSE N'Korrektur' END";
    private const string PriceModeText = "CASE i.price_mode WHEN 'Net' THEN N'netto' ELSE N'brutto' END";
    private static string UnitLabel() => "CASE l.unit_key " + string.Join(" ", Core.Model.Units.All.Select(u => $"WHEN '{u.Key}' THEN N'{u.Label}'"))
                                         + " ELSE l.unit_key END";

    /// <summary>
    /// Auswertungssichten (ab Schema 8, nur SQL Server): deutsche Spaltennamen, echte Datentypen, Inhalte der
    /// JSON-Spalten als einzelne Spalten. Stabile Schnittstelle für Auswertungen und andere Anwendungen; Beträge von
    /// Korrekturen und Stornos positiv wie gespeichert (Art in <c>art</c>). Die Rechnungssichten enthalten nur Rechnungen
    /// (ab Schema 8 mit Prüfstatus, Auftragsnummer und Angebotsbezug am Ende); Angebote stehen in eigenen Sichten.
    /// </summary>
    private static IReadOnlyList<string> ViewBatches()
    {
        var v7 = ViewBatchesV7();
        return
        [
            $"""
            CREATE VIEW {Name}.v_rechnungen AS
            SELECT i.id,
                   CASE i.status WHEN 'Draft' THEN N'Entwurf' WHEN 'Finalized' THEN N'Finalisiert' ELSE N'Versendet' END AS status,
                   {Art("i")} AS art,
                   i.number AS rechnungsnummer,
                   i.sender_id AS firma_id,
                   s.short_name AS firma_kurzname,
                   COALESCE({Json("i.sender_snapshot", "$.Address.Name")}, {Json("s.data", "$.Address.Name")}) AS firma_name,
                   {Date("i.invoice_date")} AS rechnungsdatum,
                   {Date("i.service_date")} AS leistungsdatum,
                   {Date("i.service_period_start")} AS leistungszeitraum_von,
                   {Date("i.service_period_end")} AS leistungszeitraum_bis,
                   {Date("i.due_date")} AS faellig_am,
                   i.recipient_id AS empfaenger_id,
                   {Json("i.recipient", "$.CustomerNumber")} AS kundennummer,
                   {Json("i.recipient", "$.Address.Name")} AS empfaenger_name,
                   {Json("i.recipient", "$.Address.Line2")} AS empfaenger_zusatz,
                   {Json("i.recipient", "$.Address.Street")} AS empfaenger_strasse,
                   {Json("i.recipient", "$.Address.Postcode")} AS empfaenger_plz,
                   {Json("i.recipient", "$.Address.City")} AS empfaenger_ort,
                   {Json("i.recipient", "$.Address.CountryCode")} AS empfaenger_land,
                   {Json("i.recipient", "$.VatId")} AS empfaenger_ust_idnr,
                   {Json("i.recipient", "$.ElectronicAddress")} AS empfaenger_e_rechnung_adresse,
                   {Json("i.delivery_address", "$.Name")} AS lieferadresse_name,
                   {Json("i.delivery_address", "$.Street")} AS lieferadresse_strasse,
                   {Json("i.delivery_address", "$.Postcode")} AS lieferadresse_plz,
                   {Json("i.delivery_address", "$.City")} AS lieferadresse_ort,
                   i.order_number AS bestellnummer,
                   i.buyer_reference AS ihre_referenz,
                   i.contact_person AS ansprechpartner,
                   i.payment_terms AS zahlungsbedingungen,
                   i.free_text AS freitext,
                   i.corrected_invoice_id AS ursprungsrechnung_id,
                   i.corrected_invoice_number AS ursprungsrechnung_nummer,
                   {Date("i.corrected_invoice_date")} AS ursprungsrechnung_datum,
                   {PriceModeText} AS preisart,
                   {Amount("i.gross_total")} AS betrag_brutto,
                   t.netto AS betrag_netto,
                   t.ust AS betrag_ust,
                   {Time("i.created_at")} AS erstellt_am,
                   {Time("i.finalized_at")} AS finalisiert_am,
                   {Time("i.sent_at")} AS versendet_am,
                   i.pdf_path AS ablagepfad,
                   CASE i.review_status WHEN 'InReview' THEN N'zur Prüfung' WHEN 'Approved' THEN N'freigegeben' END AS pruefstatus,
                   i.seller_order_reference AS auftragsnummer,
                   i.offer_id AS angebot_id
            FROM {Name}.invoices i
            JOIN {Name}.senders s ON s.id = i.sender_id
            LEFT JOIN (SELECT invoice_id, SUM({Amount("net")}) AS netto, SUM({Amount("tax")}) AS ust
                       FROM {Name}.invoice_totals GROUP BY invoice_id) t ON t.invoice_id = i.id
            WHERE i.document_type = 'Invoice';
            """,
            $"""
            CREATE VIEW {Name}.v_rechnungssummen AS
            SELECT t.invoice_id AS rechnung_id,
                   i.number AS rechnungsnummer,
                   {Art("i")} AS art,
                   t.tax_category AS steuerkategorie,
                   TRY_CONVERT(decimal(5, 2), t.tax_rate) AS steuersatz,
                   {Amount("t.net")} AS netto,
                   {Amount("t.tax")} AS ust,
                   {Amount("t.gross")} AS brutto
            FROM {Name}.invoice_totals t
            JOIN {Name}.invoices i ON i.id = t.invoice_id
            WHERE i.document_type = 'Invoice';
            """,
            PositionsView("v_positionen", "rechnung_id", "rechnungsnummer", "Invoice"),
            v7[3], // v_empfaenger
            v7[4], // v_absendefirmen
            $"""
            CREATE VIEW {Name}.v_angebote AS
            SELECT i.id,
                   CASE i.status WHEN 'Draft' THEN N'Entwurf' WHEN 'Finalized' THEN N'Erstellt' ELSE N'Versendet' END AS status,
                   i.number AS angebotsnummer,
                   i.sender_id AS firma_id,
                   s.short_name AS firma_kurzname,
                   COALESCE({Json("i.sender_snapshot", "$.Address.Name")}, {Json("s.data", "$.Address.Name")}) AS firma_name,
                   {Date("i.invoice_date")} AS angebotsdatum,
                   {Date("i.valid_until")} AS gueltig_bis,
                   i.recipient_id AS empfaenger_id,
                   {Json("i.recipient", "$.CustomerNumber")} AS kundennummer,
                   {Json("i.recipient", "$.Address.Name")} AS empfaenger_name,
                   {Json("i.recipient", "$.Address.City")} AS empfaenger_ort,
                   i.order_number AS bestellnummer,
                   i.buyer_reference AS ihre_referenz,
                   i.contact_person AS ansprechpartner,
                   i.seller_order_reference AS auftragsnummer,
                   i.intro_text AS einleitung,
                   i.payment_terms AS zahlungsbedingungen,
                   i.free_text AS freitext,
                   {PriceModeText} AS preisart,
                   {Amount("i.gross_total")} AS betrag_brutto,
                   CASE i.offer_decision WHEN 'Accepted' THEN N'angenommen' WHEN 'Rejected' THEN N'abgelehnt' END AS entscheidung,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM {Name}.invoices r WHERE r.offer_id = i.id AND r.status <> 'Draft')
                             THEN 1 ELSE 0 END AS bit) AS abgerechnet,
                   {Time("i.created_at")} AS angelegt_am,
                   {Time("i.finalized_at")} AS erstellt_am,
                   {Time("i.sent_at")} AS versendet_am,
                   i.pdf_path AS ablagepfad
            FROM {Name}.invoices i
            JOIN {Name}.senders s ON s.id = i.sender_id
            WHERE i.document_type = 'Offer';
            """,
            PositionsView("v_angebotspositionen", "angebot_id", "angebotsnummer", "Offer"),
        ];
    }

    /// <summary>Positionen der Rechnungen bzw. Angebote.</summary>
    private static string PositionsView(string view, string idColumn, string numberColumn, string documentType) => $"""
        CREATE VIEW {Name}.{view} AS
        SELECT l.invoice_id AS {idColumn},
               i.number AS {numberColumn},
               l.position,
               l.name AS bezeichnung,
               l.description AS beschreibung,
               TRY_CONVERT(decimal(18, 4), l.quantity) AS menge,
               {UnitLabel()} AS einheit,
               l.unit_key AS einheit_code,
               TRY_CONVERT(decimal(18, 4), l.gross_unit_price) AS einzelpreis,
               {PriceModeText} AS preisart,
               l.tax_category AS steuerkategorie,
               TRY_CONVERT(decimal(5, 2), l.tax_rate) AS steuersatz,
               l.exemption_reason AS befreiungsgrund
        FROM {Name}.invoice_lines l
        JOIN {Name}.invoices i ON i.id = l.invoice_id
        WHERE i.document_type = '{documentType}';
        """;

    /// <summary>Auswertungssichten im Stand von Schema 7 (0.8) – eingefroren für <see cref="UpdateScriptV7"/>, nicht ändern.</summary>
    private static IReadOnlyList<string> ViewBatchesV7()
    {
        string Art(string i) => $"CASE WHEN {i}.kind = 'Invoice' THEN N'Rechnung' WHEN {i}.is_cancellation = 1 THEN N'Storno' ELSE N'Korrektur' END";
        const string PriceMode = "CASE i.price_mode WHEN 'Net' THEN N'netto' ELSE N'brutto' END";
        var unitLabel = "CASE l.unit_key " + string.Join(" ", Core.Model.Units.All.Select(u => $"WHEN '{u.Key}' THEN N'{u.Label}'"))
                        + " ELSE l.unit_key END";
        return
        [
            $"""
            CREATE VIEW {Name}.v_rechnungen AS
            SELECT i.id,
                   CASE i.status WHEN 'Draft' THEN N'Entwurf' WHEN 'Finalized' THEN N'Finalisiert' ELSE N'Versendet' END AS status,
                   {Art("i")} AS art,
                   i.number AS rechnungsnummer,
                   i.sender_id AS firma_id,
                   s.short_name AS firma_kurzname,
                   COALESCE({Json("i.sender_snapshot", "$.Address.Name")}, {Json("s.data", "$.Address.Name")}) AS firma_name,
                   {Date("i.invoice_date")} AS rechnungsdatum,
                   {Date("i.service_date")} AS leistungsdatum,
                   {Date("i.service_period_start")} AS leistungszeitraum_von,
                   {Date("i.service_period_end")} AS leistungszeitraum_bis,
                   {Date("i.due_date")} AS faellig_am,
                   i.recipient_id AS empfaenger_id,
                   {Json("i.recipient", "$.CustomerNumber")} AS kundennummer,
                   {Json("i.recipient", "$.Address.Name")} AS empfaenger_name,
                   {Json("i.recipient", "$.Address.Line2")} AS empfaenger_zusatz,
                   {Json("i.recipient", "$.Address.Street")} AS empfaenger_strasse,
                   {Json("i.recipient", "$.Address.Postcode")} AS empfaenger_plz,
                   {Json("i.recipient", "$.Address.City")} AS empfaenger_ort,
                   {Json("i.recipient", "$.Address.CountryCode")} AS empfaenger_land,
                   {Json("i.recipient", "$.VatId")} AS empfaenger_ust_idnr,
                   {Json("i.recipient", "$.ElectronicAddress")} AS empfaenger_e_rechnung_adresse,
                   {Json("i.delivery_address", "$.Name")} AS lieferadresse_name,
                   {Json("i.delivery_address", "$.Street")} AS lieferadresse_strasse,
                   {Json("i.delivery_address", "$.Postcode")} AS lieferadresse_plz,
                   {Json("i.delivery_address", "$.City")} AS lieferadresse_ort,
                   i.order_number AS bestellnummer,
                   i.buyer_reference AS ihre_referenz,
                   i.contact_person AS ansprechpartner,
                   i.payment_terms AS zahlungsbedingungen,
                   i.free_text AS freitext,
                   i.corrected_invoice_id AS ursprungsrechnung_id,
                   i.corrected_invoice_number AS ursprungsrechnung_nummer,
                   {Date("i.corrected_invoice_date")} AS ursprungsrechnung_datum,
                   {PriceMode} AS preisart,
                   {Amount("i.gross_total")} AS betrag_brutto,
                   t.netto AS betrag_netto,
                   t.ust AS betrag_ust,
                   {Time("i.created_at")} AS erstellt_am,
                   {Time("i.finalized_at")} AS finalisiert_am,
                   {Time("i.sent_at")} AS versendet_am,
                   i.pdf_path AS ablagepfad
            FROM {Name}.invoices i
            JOIN {Name}.senders s ON s.id = i.sender_id
            LEFT JOIN (SELECT invoice_id, SUM({Amount("net")}) AS netto, SUM({Amount("tax")}) AS ust
                       FROM {Name}.invoice_totals GROUP BY invoice_id) t ON t.invoice_id = i.id;
            """,
            $"""
            CREATE VIEW {Name}.v_rechnungssummen AS
            SELECT t.invoice_id AS rechnung_id,
                   i.number AS rechnungsnummer,
                   {Art("i")} AS art,
                   t.tax_category AS steuerkategorie,
                   TRY_CONVERT(decimal(5, 2), t.tax_rate) AS steuersatz,
                   {Amount("t.net")} AS netto,
                   {Amount("t.tax")} AS ust,
                   {Amount("t.gross")} AS brutto
            FROM {Name}.invoice_totals t
            JOIN {Name}.invoices i ON i.id = t.invoice_id;
            """,
            $"""
            CREATE VIEW {Name}.v_positionen AS
            SELECT l.invoice_id AS rechnung_id,
                   i.number AS rechnungsnummer,
                   l.position,
                   l.name AS bezeichnung,
                   l.description AS beschreibung,
                   TRY_CONVERT(decimal(18, 4), l.quantity) AS menge,
                   {unitLabel} AS einheit,
                   l.unit_key AS einheit_code,
                   TRY_CONVERT(decimal(18, 4), l.gross_unit_price) AS einzelpreis,
                   {PriceMode} AS preisart,
                   l.tax_category AS steuerkategorie,
                   TRY_CONVERT(decimal(5, 2), l.tax_rate) AS steuersatz,
                   l.exemption_reason AS befreiungsgrund
            FROM {Name}.invoice_lines l
            JOIN {Name}.invoices i ON i.id = l.invoice_id;
            """,
            $"""
            CREATE VIEW {Name}.v_empfaenger AS
            SELECT r.id,
                   r.customer_number AS kundennummer,
                   r.name,
                   {Json("r.data", "$.Address.Line2")} AS zusatz,
                   {Json("r.data", "$.Address.Street")} AS strasse,
                   {Json("r.data", "$.Address.Postcode")} AS plz,
                   {Json("r.data", "$.Address.City")} AS ort,
                   {Json("r.data", "$.Address.CountryCode")} AS land,
                   {Json("r.data", "$.VatId")} AS ust_idnr,
                   {Json("r.data", "$.DefaultContact")} AS ansprechpartner,
                   {Json("r.data", "$.ElectronicAddress")} AS e_rechnung_adresse,
                   {Time("r.updated_at")} AS geaendert_am
            FROM {Name}.recipients r;
            """,
            $"""
            CREATE VIEW {Name}.v_absendefirmen AS
            SELECT s.id,
                   s.short_name AS kurzname,
                   {Json("s.data", "$.Address.Name")} AS name,
                   {Json("s.data", "$.Address.Line2")} AS zusatz,
                   {Json("s.data", "$.Address.Street")} AS strasse,
                   {Json("s.data", "$.Address.Postcode")} AS plz,
                   {Json("s.data", "$.Address.City")} AS ort,
                   {Json("s.data", "$.Address.CountryCode")} AS land,
                   {Json("s.data", "$.VatId")} AS ust_idnr,
                   {Json("s.data", "$.TaxNumber")} AS steuernummer,
                   {Json("s.data", "$.CommercialRegister")} AS handelsregister,
                   {Json("s.data", "$.Iban")} AS iban,
                   {Json("s.data", "$.Bic")} AS bic,
                   {Json("s.data", "$.BankName")} AS bank,
                   {Json("s.data", "$.ContactName")} AS kontakt_name,
                   {Json("s.data", "$.ContactPhone")} AS kontakt_telefon,
                   {Json("s.data", "$.ContactEmail")} AS kontakt_email,
                   {Json("s.data", "$.ElectronicAddress")} AS e_rechnung_adresse,
                   CASE {Json("s.data", "$.PriceMode")} WHEN 'Net' THEN N'netto' ELSE N'brutto' END AS preisart,
                   {Time("s.updated_at")} AS geaendert_am
            FROM {Name}.senders s;
            """,
        ];
    }

    /// <summary>Protokoll: lesen und anfügen, nie ändern oder löschen (zusätzlich zu den Sperr-Triggern).</summary>
    private static string AuditLogRights => $"DENY UPDATE, DELETE ON {Name}.audit_log TO {Role};";

    /// <summary>
    /// Einrichtungsskript für die IT (SQL Server Management Studio oder <c>sqlcmd</c>), Batches durch <c>GO</c> getrennt.
    /// Bricht ohne Änderung ab, wenn Schema oder Rolle schon existieren.
    /// </summary>
    public static string SetupScript()
    {
        var batches = new List<string>
        {
            "SET ANSI_NULLS ON;\nSET QUOTED_IDENTIFIER ON;",
            $"""
            IF SCHEMA_ID(N'{Name}') IS NOT NULL OR DATABASE_PRINCIPAL_ID(N'{Role}') IS NOT NULL
               OR DATABASE_PRINCIPAL_ID(N'{ReportRole}') IS NOT NULL
            BEGIN
                RAISERROR(N'Schema {Name} oder Rolle {Role} bzw. {ReportRole} existiert bereits – das Skript wurde nicht ausgeführt.', 16, 1);
                SET NOEXEC ON;
            END
            """,
        };
        batches.AddRange(CreateBatches());
        batches.Add("SET NOEXEC OFF;");
        return Header + string.Join("\nGO\n\n", batches) + "\nGO\n" + Footer;
    }

    /// <summary>
    /// Update-Skript von Schemaversion 1 (FERDInAND 0.6.x) auf 2 für die IT: legt das Bearbeitungsprotokoll an und
    /// setzt die Version. Bricht ohne Änderung ab, wenn die Datenbank nicht auf Version 1 steht.
    /// </summary>
    public static string UpdateScriptV2() =>
        UpdateScript(1, 2, AuditLogBatches(), "audit_log", AuditLogRights, UpdateHeaderV2);

    /// <summary>
    /// Update-Skript von Schemaversion 2 (FERDInAND 0.7.x) auf 7 für die IT: legt Einstellungen je Benutzer, Summen je
    /// Steuergruppe, Auswertungssichten und die Rolle <see cref="ReportRole"/> an und setzt die Version (ab 7 gemeinsame
    /// Zählung mit SQLite). Bricht ohne Änderung ab, wenn die Datenbank nicht auf Version 2 steht.
    /// </summary>
    public static string UpdateScriptV7() =>
        UpdateScript(2, 7, Version7Batches(), "invoice_totals", null, UpdateHeaderV7);

    /// <summary>
    /// Update-Skript von Schemaversion 7 (FERDInAND 0.8.x) auf 8 für die IT: Spalten für Angebote, Prüfung vor dem
    /// Finalisieren und die eigene Auftragsnummer, Sperr-Trigger, Nummern je Belegart, Sichten (Rechnungssichten nur noch
    /// mit Rechnungen, neue Angebotssichten) samt Leserechten. Bricht ohne Änderung ab, wenn die Datenbank nicht auf
    /// Version 7 steht.
    /// </summary>
    public static string UpdateScriptV8() =>
        UpdateScript(7, 8, Version8Batches(), "v_angebote", GrantViews(Views).Replace("\n", "\n    "), UpdateHeaderV8, checkType: "V",
            guarded: true);

    /// <summary>
    /// Wächter zwischen den Änderungs-Batches: <c>XACT_ABORT</c> nimmt bei einem Fehler die Transaktion zurück, aber
    /// <c>sqlcmd</c> ohne <c>-b</c> und Management Studio führen die folgenden Batches trotzdem aus – dann einzeln und
    /// ohne Transaktion (z. B. <c>DROP TRIGGER</c> des Sperr-Triggers). Ist die Transaktion weg, überspringt
    /// <c>NOEXEC</c> alles Weitere bis zum Ende des Skripts.
    /// </summary>
    private const string UpdateGuard = """
        IF @@TRANCOUNT = 0
        BEGIN
            RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldung oben). Die weiteren Schritte wurden nicht ausgeführt.', 16, 1);
            SET NOEXEC ON;
        END
        """;

    /// <summary>
    /// Gemeinsamer Aufbau der Update-Skripte: Versionsprüfung, eine Transaktion mit <c>XACT_ABORT</c>, Version nur
    /// setzen, wenn die Transaktion noch offen und <paramref name="checkTable"/> angelegt ist – sonst zurücknehmen.
    /// </summary>
    /// <param name="guarded">
    /// Nach jedem Änderungs-Batch <see cref="UpdateGuard"/> einfügen. Pflicht für Skripte, die Vorhandenes entfernen
    /// oder ersetzen (ab v8). Die Skripte v2 und v7 sind veröffentlicht und bleiben wortgleich; sie legen nur an – nach
    /// einem Fehler bleiben dort höchstens Reste, kein Schutz geht verloren.
    /// </param>
    private static string UpdateScript(int from, int to, IReadOnlyList<string> changes, string checkTable, string? rights, string header,
        string checkType = "U", bool guarded = false)
    {
        var batches = new List<string>
        {
            // XACT_ABORT: jeder Fehler nimmt die ganze Transaktion zurück (auch wenn sqlcmd ohne -b weiterläuft)
            "SET ANSI_NULLS ON;\nSET QUOTED_IDENTIFIER ON;\nSET XACT_ABORT ON;",
            $"""
            IF OBJECT_ID(N'{Name}.schema_info', N'U') IS NULL OR (SELECT MAX(version) FROM {Name}.schema_info) <> {from}
            BEGIN
                RAISERROR(N'Die Datenbank steht nicht auf Schemaversion {from} – das Update-Skript wurde nicht ausgeführt.', 16, 1);
                SET NOEXEC ON;
            END
            """,
            "BEGIN TRANSACTION;",
        };
        foreach (var change in changes)
        {
            batches.Add(change);
            if (guarded) batches.Add(UpdateGuard);
        }
        var rightsLine = rights is null ? "" : $"\n    {rights}";
        // Version nur setzen, wenn alles geklappt hat (Transaktion offen, Tabelle vorhanden) – sonst zurücknehmen
        batches.Add($"""
            IF @@TRANCOUNT = 1 AND OBJECT_ID(N'{Name}.{checkTable}', N'{checkType}') IS NOT NULL
            BEGIN{rightsLine}
                UPDATE {Name}.schema_info SET version = {to};
                COMMIT TRANSACTION;
                PRINT N'Update auf Schemaversion {to} abgeschlossen.';
            END
            ELSE
            BEGIN
                IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldungen oben).', 16, 1);
            END
            """);
        batches.Add("SET NOEXEC OFF;");
        return header + string.Join("\nGO\n\n", batches) + "\nGO\n";
    }

    private const string UpdateHeaderV8 = $"""
        -- FERDInAND: Update der Datenbank auf SQL Server von Schemaversion 7 (FERDInAND 0.8.x) auf 8
        --
        -- Ergänzt im Schema {Name} die Tabelle invoices um Spalten für Angebote (Belegart, gültig bis, Einleitung,
        -- Entscheidung, Bezug Rechnung → Angebot), die Prüfung vor dem Finalisieren und die eigene Auftragsnummer;
        -- erneuert den Sperr-Trigger der Rechnungen und den Index der Nummern (eigener Nummernkreis je Belegart).
        -- Die Sichten v_rechnungen, v_rechnungssummen und v_positionen enthalten danach nur Rechnungen (mit drei
        -- zusätzlichen Spalten am Ende); neu sind v_angebote und v_angebotspositionen. Die Leserechte der Rolle
        -- {ReportRole} werden neu vergeben. Vorhandene Daten bleiben unverändert (alle Belege werden Rechnungen).
        -- Vorher alle Benutzer FERDInAND beenden lassen und die Datenbank sichern; danach FERDInAND auf allen
        -- Arbeitsplätzen auf die neue Version aktualisieren. Mit einem Konto mit db_owner-Rechten ausführen:
        --   sqlcmd -S <Server> -d <Datenbank> -E -b -i ferdinand-update-v8.sql
        -- Steht die Datenbank auf einer älteren Schemaversion, vorher die Update-Skripte bis Version 7 ausführen.
        -- Bricht ohne Änderung ab, wenn die Datenbank nicht auf Schemaversion 7 steht. Scheitert ein Schritt, wird
        -- alles zurückgenommen, und die weiteren Schritte werden nicht ausgeführt (auch ohne -b und in Management Studio).
        --
        -- Dieses Skript wird aus dem Programmcode erzeugt (SqlServerSchema.UpdateScriptV8) – nicht von Hand ändern.


        """;

    private const string UpdateHeaderV7 = $"""
        -- FERDInAND: Update der Datenbank auf SQL Server von Schemaversion 2 (FERDInAND 0.7.x) auf 7 (ab 0.8.0)
        --
        -- Legt im Schema {Name} an: user_settings (Einstellungen je Benutzer, z. B. Spalten der Rechnungsliste),
        -- invoice_totals (Summen je Steuergruppe, ergänzt FERDInAND beim ersten Start für vorhandene Rechnungen), die
        -- Auswertungssichten v_rechnungen, v_rechnungssummen, v_positionen, v_empfaenger, v_absendefirmen und die Rolle
        -- {ReportRole} (nur Lesen der Sichten). Ab Version 7 zählen SQLite und SQL Server dieselbe Schemaversion
        -- (daher der Sprung von 2 auf 7). Vorhandene Daten bleiben unverändert. Vorher alle Benutzer FERDInAND beenden lassen und die Datenbank sichern; danach
        -- FERDInAND auf allen Arbeitsplätzen auf die neue Version aktualisieren. Mit einem Konto mit db_owner-Rechten
        -- ausführen:
        --   sqlcmd -S <Server> -d <Datenbank> -E -i ferdinand-update-v7.sql
        -- Steht die Datenbank noch auf Schemaversion 1 (FERDInAND 0.6.x), vorher ferdinand-update-v2.sql ausführen.
        -- Bricht ohne Änderung ab, wenn die Datenbank nicht auf Schemaversion 2 steht.
        --
        -- Dieses Skript wird aus dem Programmcode erzeugt (SqlServerSchema.UpdateScriptV7) – nicht von Hand ändern.


        """;

    private const string UpdateHeaderV2 = $"""
        -- FERDInAND: Update der Datenbank auf SQL Server von Schemaversion 1 (FERDInAND 0.6.x) auf 2 (ab 0.7.0)
        --
        -- Legt im Schema {Name} das Bearbeitungsprotokoll (Tabelle audit_log mit Sperr-Triggern) an. Vorhandene Daten
        -- bleiben unverändert. Vorher alle Benutzer FERDInAND beenden lassen und die Datenbank sichern; danach FERDInAND
        -- auf allen Arbeitsplätzen auf die neue Version aktualisieren. Mit einem Konto mit db_owner-Rechten ausführen:
        --   sqlcmd -S <Server> -d <Datenbank> -E -i ferdinand-update-v2.sql
        -- Bricht ohne Änderung ab, wenn die Datenbank nicht auf Schemaversion 1 steht.
        --
        -- Dieses Skript wird aus dem Programmcode erzeugt (SqlServerSchema.UpdateScriptV2) – nicht von Hand ändern.


        """;

    private const string Header = $"""
        -- Ferdinand: Einrichtung der Datenbank auf SQL Server (ab 2019)
        --
        -- Legt in der aktuellen Datenbank das Schema {Name} mit Tabellen und Sperr-Triggern sowie die Rolle
        -- {Role} an. Andere Schemata der Datenbank bleiben unberührt. Mit einem Konto mit Rechten zum Anlegen von
        -- Schemata und Rollen (z. B. db_owner) in der Zieldatenbank ausführen:
        --   sqlcmd -S <Server> -d <Datenbank> -E -i ferdinand-einrichtung.sql
        -- Danach die Programmbenutzer berechtigen (siehe Ende des Skripts).
        --
        -- Dieses Skript wird aus dem Programmcode erzeugt (SqlServerSchema.SetupScript) – nicht von Hand ändern.


        """;

    private const string Footer = $"""

        -- Programmbenutzer berechtigen (Platzhalter anpassen, einmalig je Windows-Gruppe):
        --   CREATE LOGIN [DOMAENE\Ferdinand-Benutzer] FROM WINDOWS;                          -- falls noch kein Login existiert
        --   CREATE USER [DOMAENE\Ferdinand-Benutzer] FOR LOGIN [DOMAENE\Ferdinand-Benutzer];
        --   ALTER ROLE {Role} ADD MEMBER [DOMAENE\Ferdinand-Benutzer];
        -- Die Rolle darf Daten lesen und schreiben, aber keine Tabellen oder Trigger ändern. Mitglieder von db_owner
        -- oder sysadmin könnten die Sperr-Trigger abschalten – Programmbenutzer nicht in diese Rollen aufnehmen.
        --
        -- Auswertungen (z. B. andere Anwendungen, Berichte): Konten in die Rolle {ReportRole} aufnehmen – sie liest
        -- nur die Sichten {Name}.v_rechnungen, v_rechnungssummen, v_positionen, v_empfaenger, v_absendefirmen,
        -- v_angebote, v_angebotspositionen:
        --   ALTER ROLE {ReportRole} ADD MEMBER [DOMAENE\Auswertung];
        --
        -- Notfall: vergessene Admin-PIN entfernen
        --   DELETE FROM {Name}.settings WHERE "key" = N'admin_pin';

        """;
}
