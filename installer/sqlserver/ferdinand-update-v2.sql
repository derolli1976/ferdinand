-- FERDInAND: Update der Datenbank auf SQL Server von Schemaversion 1 (FERDInAND 0.6.x) auf 2 (ab 0.7.0)
--
-- Legt im Schema ferdinand das Bearbeitungsprotokoll (Tabelle audit_log mit Sperr-Triggern) an. Vorhandene Daten
-- bleiben unverändert. Vorher alle Benutzer FERDInAND beenden lassen und die Datenbank sichern; danach FERDInAND
-- auf allen Arbeitsplätzen auf die neue Version aktualisieren. Mit einem Konto mit db_owner-Rechten ausführen:
--   sqlcmd -S <Server> -d <Datenbank> -E -i ferdinand-update-v2.sql
-- Bricht ohne Änderung ab, wenn die Datenbank nicht auf Schemaversion 1 steht.
--
-- Dieses Skript wird aus dem Programmcode erzeugt (SqlServerSchema.UpdateScriptV2) – nicht von Hand ändern.

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'ferdinand.schema_info', N'U') IS NULL OR (SELECT MAX(version) FROM ferdinand.schema_info) <> 1
BEGIN
    RAISERROR(N'Die Datenbank steht nicht auf Schemaversion 1 – das Update-Skript wurde nicht ausgeführt.', 16, 1);
    SET NOEXEC ON;
END
GO

BEGIN TRANSACTION;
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

IF @@TRANCOUNT = 1 AND OBJECT_ID(N'ferdinand.audit_log', N'U') IS NOT NULL
BEGIN
    DENY UPDATE, DELETE ON ferdinand.audit_log TO ferdinand_benutzer;
    UPDATE ferdinand.schema_info SET version = 2;
    COMMIT TRANSACTION;
    PRINT N'Update auf Schemaversion 2 abgeschlossen.';
END
ELSE
BEGIN
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    RAISERROR(N'Das Update ist fehlgeschlagen und wurde vollständig zurückgenommen (siehe Meldungen oben).', 16, 1);
END
GO

SET NOEXEC OFF;
GO
