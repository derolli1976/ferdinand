using Microsoft.Data.SqlClient;

namespace Ferdinand.Data;

/// <summary>Verschlüsselung der Verbindung zu SQL Server (Einstellungsdialog).</summary>
public enum SqlServerEncryption
{
    /// <summary>Verschlüsselt, Zertifikat des Servers wird geprüft (<c>Encrypt=Mandatory</c>).</summary>
    Verified,
    /// <summary>
    /// Verschlüsselt ohne Zertifikatsprüfung (<c>TrustServerCertificate=True</c>): SQL Server ohne eigenes Zertifikat
    /// verschlüsselt mit einem selbst erzeugten. Vorgabe.
    /// </summary>
    Unverified,
    /// <summary>Unverschlüsselt, wenn der Server es zulässt (<c>Encrypt=Optional</c>).</summary>
    None,
}

/// <summary>
/// Verbindungsangaben, die der Einstellungsdialog als Felder zeigt: Server, Datenbank, Verschlüsselung; immer mit
/// Windows-Anmeldung. Gespeichert wird weiterhin die Verbindungszeichenfolge (<c>SqlServerConnectionString</c>); weitere
/// Angaben darin (z. B. aus einer Vorgabedatei) bleiben beim Zusammensetzen erhalten.
/// </summary>
public sealed record SqlServerConnection(string Server, string Database, SqlServerEncryption Encryption = SqlServerEncryption.Unverified)
{
    /// <summary>Zerlegt eine Verbindungszeichenfolge; <c>null</c>, wenn sie leer oder ungültig ist.</summary>
    /// <param name="representable">
    /// <c>true</c>, wenn die Zeichenfolge nur Angaben enthält, die die Felder abbilden (sonst z. B. SQL-Anmeldung,
    /// geänderte Zeitlimits oder <c>Encrypt=Strict</c>).
    /// </param>
    public static SqlServerConnection? Parse(string? connectionString, out bool representable)
    {
        representable = false;
        if (string.IsNullOrWhiteSpace(connectionString)) return null;
        SqlConnectionStringBuilder builder;
        try { builder = new SqlConnectionStringBuilder(connectionString); }
        catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException) { return null; }

        var encryption = builder.Encrypt == SqlConnectionEncryptOption.Optional ? SqlServerEncryption.None
            : builder.TrustServerCertificate ? SqlServerEncryption.Unverified
            : SqlServerEncryption.Verified;
        var result = new SqlServerConnection(builder.DataSource, builder.InitialCatalog, encryption);
        representable = builder.Encrypt != SqlConnectionEncryptOption.Strict
                        && Normalized(builder).EquivalentTo(Normalized(new SqlConnectionStringBuilder(result.ToConnectionString())));
        return result;
    }

    /// <summary>
    /// Verbindungszeichenfolge mit Windows-Anmeldung. Mit <paramref name="basedOn"/> bleiben dessen übrige Angaben
    /// erhalten; nur Server, Datenbank, Anmeldung und Verschlüsselung werden gesetzt.
    /// </summary>
    public string ToConnectionString(string? basedOn = null)
    {
        SqlConnectionStringBuilder builder;
        try { builder = new SqlConnectionStringBuilder(basedOn ?? ""); }
        catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException) { builder = new SqlConnectionStringBuilder(); }

        builder.DataSource = Server.Trim();
        builder.InitialCatalog = Database.Trim();
        builder.IntegratedSecurity = true;
        builder.Remove("User ID");
        builder.Remove("Password");
        builder.Encrypt = Encryption == SqlServerEncryption.None ? SqlConnectionEncryptOption.Optional : SqlConnectionEncryptOption.Mandatory;
        if (Encryption == SqlServerEncryption.Unverified) builder.TrustServerCertificate = true;
        else builder.Remove("Trust Server Certificate");
        return builder.ConnectionString;
    }

    /// <summary>Server und Datenbank für Statuszeile und Meldungen, z. B. „sql01 / Buchhaltung“.</summary>
    public string Display => $"{Server} / {Database}";

    /// <summary>Text der Verschlüsselungsstufe für Dialog und Info-Fenster.</summary>
    public static string Describe(SqlServerEncryption encryption) => encryption switch
    {
        SqlServerEncryption.Verified => "Verschlüsselt, Zertifikat wird geprüft",
        SqlServerEncryption.Unverified => "Verschlüsselt, ohne Zertifikatsprüfung",
        _ => "Unverschlüsselt",
    };

    /// <summary>Verschlüsselung, Zertifikatsprüfung und Anmeldung ausdrücklich gesetzt, damit Standardwerte gleich zählen.</summary>
    private static SqlConnectionStringBuilder Normalized(SqlConnectionStringBuilder source)
    {
        var copy = new SqlConnectionStringBuilder(source.ConnectionString);
        copy.Encrypt = copy.Encrypt;
        copy.TrustServerCertificate = copy.TrustServerCertificate;
        copy.IntegratedSecurity = copy.IntegratedSecurity;
        return copy;
    }
}
