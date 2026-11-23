using System.Text.Json;

namespace Ferdinand.Application;

/// <summary>
/// Speicherorte. Empfohlen: Netzlaufwerk (zentrale Datensicherung), z. B. \\server\buchhaltung\e-rechnung.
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
/// Lädt/speichert <see cref="AppSettings"/>. Reihenfolge beim Laden:
/// 1. <c>ferdinand.settings.json</c> neben der EXE (Vorgabe für alle, die dieses Programmverzeichnis nutzen),
/// 2. <c>%ProgramData%\Ferdinand\ferdinand.settings.json</c> (Vorgabe für alle Benutzer des Rechners – bei der
///    Installation pro Benutzer, z. B. auf dem Terminal Server),
/// 3. <c>%APPDATA%\Ferdinand\settings.json</c> (pro Benutzer).
/// Auf jeder Stufe wird danach der alte Ort bis Version 0.2.0 gelesen (<see cref="LegacyNames"/>:
/// <c>erechnung.settings.json</c>, <c>%ProgramData%\ERechnung</c>, <c>%APPDATA%\ERechnung</c>). Gespeichert wird immer
/// pro Benutzer am neuen Ort; Benutzereinstellungen vom alten Ort werden beim Laden dorthin übernommen.
/// </summary>
/// <param name="legacyUserDirectory">Alter Benutzerordner; Standard nur ohne <paramref name="userDirectory"/>.</param>
/// <param name="legacyCommonDirectory">Alter ProgramData-Ordner; Standard nur ohne <paramref name="commonDirectory"/>.</param>
public sealed class SettingsStore(string? appDirectory = null, string? userDirectory = null, string? commonDirectory = null,
    string? legacyUserDirectory = null, string? legacyCommonDirectory = null)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _machineFile = Path.Combine(appDirectory ?? AppContext.BaseDirectory, "ferdinand.settings.json");
    private readonly string _commonFile = Path.Combine(
        commonDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Ferdinand"),
        "ferdinand.settings.json");
    private readonly string _userFile = Path.Combine(
        userDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ferdinand"), "settings.json");

    private readonly string _legacyMachineFile = Path.Combine(appDirectory ?? AppContext.BaseDirectory, LegacyNames.SettingsFile);
    private readonly string? _legacyCommonFile = (legacyCommonDirectory ?? (commonDirectory is null
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), LegacyNames.Folder) : null))
        is { } dir ? Path.Combine(dir, LegacyNames.SettingsFile) : null;
    private readonly string? _legacyUserFile = (legacyUserDirectory ?? (userDirectory is null
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), LegacyNames.Folder) : null))
        is { } dir ? Path.Combine(dir, "settings.json") : null;

    public string UserFile => _userFile;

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
        string? source = null;
        foreach (var file in new[] { _machineFile, _legacyMachineFile, _commonFile, _legacyCommonFile, _userFile, _legacyUserFile })
        {
            if (file is null || !File.Exists(file)) continue;
            try
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Json);
                if (settings is { IsConfigured: true }) { result = settings; source = file; break; }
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
        // Benutzereinstellungen vom alten Ort an den neuen übernehmen (der alte bleibt als Rückfall liegen)
        if (result is not null && source == _legacyUserFile && !File.Exists(_userFile))
        {
            try { Save(result); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        error = errors.Count == 0 ? null : string.Join(Environment.NewLine, errors);
        return result ?? new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_userFile)!);
        File.WriteAllText(_userFile, JsonSerializer.Serialize(settings, Json));
    }
}
