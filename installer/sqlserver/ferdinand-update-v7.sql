-- FERDInAND: Update der Datenbank auf SQL Server von Schemaversion 2 (FERDInAND 0.7.x) auf 7 (ab 0.8.0)
--
-- Legt im Schema ferdinand die Tabelle user_settings (Einstellungen je Benutzer, z. B. Spalten der Rechnungsliste)
-- an. Ab Version 7 zählen SQLite und SQL Server dieselbe Schemaversion (daher der Sprung von 2 auf 7). Vorhandene
-- Daten bleiben unverändert. Vorher alle Benutzer FERDInAND beenden lassen und die Datenbank sichern; danach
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

IF @@TRANCOUNT = 1 AND OBJECT_ID(N'ferdinand.user_settings', N'U') IS NOT NULL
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
