using System.Text.Json;
using System.Text.Json.Serialization;
using Ferdinand.Data;

namespace Ferdinand.Application;

/// <summary>Art der Datenbank: SQLite-Datei im Datenordner (Einzelplatz) oder SQL Server (Mehrbenutzerbetrieb).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DatabaseKind>))]
public enum DatabaseKind
{
    /// <summary>Standard; gilt auch für Einstellungsdateien ohne diese Angabe (ältere Versionen).</summary>
    Sqlite = 0,
    SqlServer = 1,
}

/// <summary>
/// Speicherorte und Datenbank. Empfohlen: Netzlaufwerk (zentrale Datensicherung), z. B. \\server\buchhaltung\ferdinand.
/// </summary>
public sealed record AppSettings
{
    /// <summary>Art der Datenbank; fehlt die Angabe in der Datei, gilt SQLite.</summary>
    public DatabaseKind DatabaseKind { get; init; } = DatabaseKind.Sqlite;
    /// <summary>
    /// SQLite: Ordner der Datenbank (ferdinand.db) und der Sitzungssperre. Bei SQL Server ohne Wirkung (bleibt nach
    /// einem Wechsel gespeichert, für einen Wechsel zurück).
    /// </summary>
    public string DataDirectory { get; init; } = "";
    /// <summary>
    /// Ablage der Rechnungsdateien; leer = bei SQLite &lt;DataDirectory&gt;\Ablage, bei SQL Server keine (PDF-Ablage
    /// „nur Datenbank“).
    /// </summary>
    public string? ArchiveDirectory { get; init; }
    /// <summary>
    /// Nur SQL Server: Verbindungszeichenfolge, z. B. <c>Server=sql01;Database=Buchhaltung;Integrated Security=True</c>
    /// (Schema <c>ferdinand</c>, von der IT eingerichtet). Der Dialog zeigt sie als Felder (<see cref="SqlServerConnection"/>);
    /// weitere Angaben sind nur über eine Einstellungsdatei möglich.
    /// </summary>
    public string? SqlServerConnectionString { get; init; }

    /// <summary>SQL-Server-Verbindung als Felder; <c>null</c> bei SQLite oder fehlender/ungültiger Zeichenfolge.</summary>
    [JsonIgnore]
    public SqlServerConnection? SqlServer =>
        DatabaseKind == DatabaseKind.SqlServer ? SqlServerConnection.Parse(SqlServerConnectionString, out _) : null;

    /// <summary>Datenbank für Statuszeile, Info-Fenster und Meldungen: SQLite-Datenordner bzw. „SQL Server sql01 / Buchhaltung“.</summary>
    [JsonIgnore]
    public string DatabaseDisplay => DatabaseKind switch
    {
        DatabaseKind.SqlServer => SqlServer is { } s ? $"SQL Server {s.Display}" : "SQL Server (Verbindung ungültig)",
        _ => DataDirectory,
    };

    /// <summary>
    /// Demo-Modus (<c>Ferdinand.exe --demo</c>, <see cref="Demo.DemoSession"/>): temporärer Datenordner, Wasserzeichen
    /// „DEMO“, „Speicherorte“ gesperrt. Wird nie gespeichert.
    /// </summary>
    [JsonIgnore]
    public bool IsDemo { get; init; }

    /// <summary>SQLite-Datei im Datenordner.</summary>
    [JsonIgnore]
    public string DatabasePath => Path.Combine(DataDirectory, "ferdinand.db");

    /// <summary>
    /// Ablageordner; bei SQLite ersatzweise <c>&lt;Datenordner&gt;\Ablage</c>. Bei SQL Server nur die angegebene Ablage
    /// (ein noch gespeicherter Datenordner aus der SQLite-Zeit wirkt nicht); leer, wenn keine angegeben ist.
    /// </summary>
    [JsonIgnore]
    public string EffectiveArchiveDirectory =>
        !string.IsNullOrWhiteSpace(ArchiveDirectory) ? ArchiveDirectory
        : DatabaseKind == DatabaseKind.SqlServer || string.IsNullOrWhiteSpace(DataDirectory) ? ""
        : Path.Combine(DataDirectory, "Ablage");

    /// <summary>
    /// Vollständig: SQLite braucht den Datenordner, SQL Server die Verbindung. Die Ablage ist bei SQL Server optional –
    /// ob Dateien geschrieben werden, steht erst nach dem Verbinden fest (PDF-Ablage in der Datenbank); ohne Ablage
    /// meldet das Finalisieren bei „Datenbank und Datei“ einen Fehler.
    /// </summary>
    [JsonIgnore]
    public bool IsConfigured => DatabaseKind switch
    {
        DatabaseKind.SqlServer => !string.IsNullOrWhiteSpace(SqlServerConnectionString),
        _ => !string.IsNullOrWhiteSpace(DataDirectory),
    };

    /// <summary>
    /// Sitzungssperre (<see cref="SessionLock"/>), Datenordner und Notfall-Datei <c>pin-reset</c> nur bei SQLite: dort
    /// arbeitet immer nur eine Sitzung. Bei SQL Server arbeiten mehrere Sitzungen gleichzeitig (Konfliktprüfung beim
    /// Speichern).
    /// </summary>
    [JsonIgnore]
    public bool UsesSessionLock => DatabaseKind == DatabaseKind.Sqlite;

    /// <summary>Datenbank dieser Einstellungen (noch nicht geöffnet, keine Verbindung).</summary>
    public Database CreateDatabase() => DatabaseKind switch
    {
        DatabaseKind.SqlServer => new SqlServerDatabase(SqlServerConnectionString ?? ""),
        _ => new SqliteDatabase(DatabasePath),
    };

    /// <summary>
    /// Öffnet die Datenbank für eine Sitzung: Schema prüfen bzw. anlegen (<see cref="Database.EnsureCreated"/>), dann
    /// den Datenstand dieses Programms eintragen (<see cref="DataLevel.Ensure"/>).
    /// </summary>
    /// <exception cref="IncompatibleDatabaseException">
    /// Das Schema passt nicht, oder eine neuere Programmversion hat die Datenbank schon genutzt („Bitte Ferdinand
    /// aktualisieren“).
    /// </exception>
    public Database OpenDatabase()
    {
        var db = CreateDatabase();
        db.EnsureCreated();
        DataLevel.Ensure(db);
        return db;
    }
}

/// <summary>
/// Lädt/speichert <see cref="AppSettings"/>. Reihenfolge beim Laden (die erste vollständige Datei gilt):
/// 1. <c>ferdinand.settings.json</c> neben der EXE (Vorgabe für alle, die dieses Programmverzeichnis nutzen),
/// 2. <c>%ProgramData%\Ferdinand\ferdinand.settings.json</c> (Vorgabe für alle Benutzer des Rechners – bei der
///    Installation pro Benutzer, z. B. auf dem Terminal Server),
/// 3. <c>%APPDATA%\Ferdinand\settings.json</c> (pro Benutzer).
/// Gespeichert wird immer pro Benutzer.
/// </summary>
/// <param name="commonFileProblem">
/// Prüfung der Vorgabedatei unter ProgramData (<see cref="ProtectedFile.Problem"/>): Grund, warum sie nicht verwendet
/// wird, oder <c>null</c>. Ohne Angabe gilt sie für den echten Ordner <c>%ProgramData%\Ferdinand</c>, für einen
/// angegebenen <paramref name="commonDirectory"/> (Tests) nicht.
/// </param>
public sealed class SettingsStore(string? appDirectory = null, string? userDirectory = null, string? commonDirectory = null,
    Func<string, string?>? commonFileProblem = null)
{
    private readonly Func<string, string?> _commonFileProblem =
        commonFileProblem ?? (commonDirectory is null ? ProtectedFile.Problem : _ => null);

    /// <summary>Name der Vorgabedatei im Programmordner bzw. unter %ProgramData%\Ferdinand.</summary>
    public const string OverrideFileName = "ferdinand.settings.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _machineFile = Path.Combine(appDirectory ?? AppContext.BaseDirectory, OverrideFileName);
    private readonly string _commonFile = Path.Combine(
        commonDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Ferdinand"),
        OverrideFileName);
    private readonly string _userFile = Path.Combine(
        userDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ferdinand"), "settings.json");

    public string UserFile => _userFile;

    /// <summary>
    /// Erste vorhandene Vorgabedatei (Programmordner vor ProgramData; diese nur, wenn sie geschützt ist) oder
    /// <c>null</c>. Ist eine vorhanden, wirken gespeicherte Benutzereinstellungen erst, wenn die Vorgabe keine gültigen
    /// Speicherorte enthält.
    /// </summary>
    public string? FindOverride() =>
        File.Exists(_machineFile) ? _machineFile
        : File.Exists(_commonFile) && _commonFileProblem(_commonFile) is null ? _commonFile
        : null;

    public AppSettings Load() => Load(out _);

    /// <summary>
    /// Wie <see cref="Load()"/>; eine unlesbare oder defekte Datei verhindert den Start nicht, sie wird übersprungen
    /// (dann gilt die nächste Datei). Ist keine Datei vollständig, liefert es die erste lesbare, damit der
    /// Einstellungsdialog z. B. eine angefangene SQL-Server-Vorgabe zeigt statt der Grundeinstellung (SQLite).
    /// </summary>
    /// <param name="error">Meldung mit Dateipfad für die Oberfläche, wenn eine Datei übersprungen wurde; sonst <c>null</c>.</param>
    public AppSettings Load(out string? error)
    {
        var errors = new List<string>();
        AppSettings? result = null;
        AppSettings? incomplete = null;
        foreach (var file in new[] { _machineFile, _commonFile, _userFile })
        {
            if (!File.Exists(file)) continue;
            if (file == _commonFile && _commonFileProblem(file) is { } problem)
            {
                errors.Add($"Die Vorgabedatei {file} wird nicht verwendet: {problem}. Eine Vorgabe für alle Benutzer muss von " +
                           "einem Administrator angelegt sein und darf von Benutzern nicht geändert werden können – bitte die " +
                           "IT informieren. Bis dahin gelten die eigenen Einstellungen.");
                continue;
            }
            try
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Json);
                if (settings is { IsConfigured: true }) { result = settings; break; }
                incomplete ??= settings;
            }
            catch (JsonException ex)
            {
                errors.Add($"Die Einstellungsdatei {file} ist fehlerhaft und wird nicht verwendet ({ex.Message}).");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"Die Einstellungsdatei {file} kann nicht gelesen werden und wird nicht verwendet ({ex.Message}).");
            }
        }
        error = errors.Count == 0 ? null : string.Join(Environment.NewLine, errors);
        return result ?? incomplete ?? new AppSettings();
    }

    /// <summary>
    /// Speichert die Benutzereinstellungen atomar: erst in eine Temp-Datei im selben Ordner, dann per Umbenennen an die
    /// Stelle der alten Datei. Ein Abbruch hinterlässt so nie eine halb geschriebene Einstellungsdatei; die Temp-Datei
    /// wird bei einem Fehler entfernt.
    /// </summary>
    public void Save(AppSettings settings)
    {
        var dir = Path.GetDirectoryName(_userFile)!;
        Directory.CreateDirectory(dir);
        // eindeutiger Name: mehrere Sitzungen desselben Benutzers (Terminal Server) kommen sich nicht in die Quere
        var temp = Path.Combine(dir, $"{Path.GetFileName(_userFile)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, settings, Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, _userFile, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // ursprünglichen Fehler melden
            throw;
        }
    }
}
