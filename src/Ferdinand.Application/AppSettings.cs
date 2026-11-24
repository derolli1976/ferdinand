using System.Text.Json;

namespace Ferdinand.Application;

/// <summary>
/// Speicherorte. Empfohlen: Netzlaufwerk (zentrale Datensicherung), z. B. \\server\buchhaltung\ferdinand.
/// </summary>
public sealed record AppSettings
{
    /// <summary>Ordner der Datenbank (ferdinand.db) und der Sitzungssperre.</summary>
    public string DataDirectory { get; init; } = "";
    /// <summary>Ablage der finalisierten Rechnungen; leer = &lt;DataDirectory&gt;\Ablage.</summary>
    public string? ArchiveDirectory { get; init; }

    /// <summary>
    /// Demo-Modus (<c>Ferdinand.exe --demo</c>, <see cref="Demo.DemoSession"/>): temporärer Datenordner, Wasserzeichen
    /// „DEMO“, „Speicherorte“ gesperrt. Wird nie gespeichert.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDemo { get; init; }

    public string DatabasePath => Path.Combine(DataDirectory, "ferdinand.db");
    public string EffectiveArchiveDirectory => string.IsNullOrWhiteSpace(ArchiveDirectory) ? Path.Combine(DataDirectory, "Ablage") : ArchiveDirectory;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(DataDirectory);
}

/// <summary>
/// Lädt/speichert <see cref="AppSettings"/>. Reihenfolge beim Laden (die erste vollständige Datei gilt):
/// 1. <c>ferdinand.settings.json</c> neben der EXE (Vorgabe für alle, die dieses Programmverzeichnis nutzen),
/// 2. <c>%ProgramData%\Ferdinand\ferdinand.settings.json</c> (Vorgabe für alle Benutzer des Rechners – bei der
///    Installation pro Benutzer, z. B. auf dem Terminal Server),
/// 3. <c>%APPDATA%\Ferdinand\settings.json</c> (pro Benutzer).
/// Gespeichert wird immer pro Benutzer.
/// </summary>
public sealed class SettingsStore(string? appDirectory = null, string? userDirectory = null, string? commonDirectory = null)
{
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
    /// Erste vorhandene Vorgabedatei (Programmordner vor ProgramData) oder <c>null</c>. Ist eine vorhanden, wirken
    /// gespeicherte Benutzereinstellungen erst, wenn die Vorgabe keine gültigen Speicherorte enthält.
    /// </summary>
    public string? FindOverride() => new[] { _machineFile, _commonFile }.FirstOrDefault(File.Exists);

    public AppSettings Load() => Load(out _);

    /// <summary>
    /// Wie <see cref="Load()"/>; eine unlesbare oder defekte Datei verhindert den Start nicht, sie wird übersprungen
    /// (dann gilt die nächste Datei bzw. die Grundeinstellung → Einstellungsdialog).
    /// </summary>
    /// <param name="error">Meldung mit Dateipfad für die Oberfläche, wenn eine Datei übersprungen wurde; sonst <c>null</c>.</param>
    public AppSettings Load(out string? error)
    {
        var errors = new List<string>();
        AppSettings? result = null;
        foreach (var file in new[] { _machineFile, _commonFile, _userFile })
        {
            if (!File.Exists(file)) continue;
            try
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Json);
                if (settings is { IsConfigured: true }) { result = settings; break; }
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
        return result ?? new AppSettings();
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
