using System.Text.Json;

namespace ERechnung.Application;

/// <summary>
/// Speicherorte. Empfohlen: Netzlaufwerk (zentrale Datensicherung), z. B. \\server\buchhaltung\e-rechnung.
/// </summary>
public sealed record AppSettings
{
    /// <summary>Ordner der Datenbank (erechnung.db) und der Sitzungssperre.</summary>
    public string DataDirectory { get; init; } = "";
    /// <summary>Ablage der finalisierten Rechnungen; leer = &lt;DataDirectory&gt;\Ablage.</summary>
    public string? ArchiveDirectory { get; init; }

    public string DatabasePath => Path.Combine(DataDirectory, "erechnung.db");
    public string EffectiveArchiveDirectory => string.IsNullOrWhiteSpace(ArchiveDirectory) ? Path.Combine(DataDirectory, "Ablage") : ArchiveDirectory;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(DataDirectory);
}

/// <summary>
/// Lädt/speichert <see cref="AppSettings"/>. Reihenfolge beim Laden:
/// 1. <c>erechnung.settings.json</c> neben der EXE (vom Administrator für alle Benutzer vorgegeben),
/// 2. <c>%APPDATA%\ERechnung\settings.json</c> (pro Benutzer).
/// Gespeichert wird immer pro Benutzer.
/// </summary>
public sealed class SettingsStore(string? appDirectory = null, string? userDirectory = null)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _machineFile = Path.Combine(appDirectory ?? AppContext.BaseDirectory, "erechnung.settings.json");
    private readonly string _userFile = Path.Combine(
        userDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ERechnung"), "settings.json");

    public string UserFile => _userFile;

    public AppSettings Load()
    {
        foreach (var file in new[] { _machineFile, _userFile })
        {
            if (!File.Exists(file)) continue;
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Json);
            if (settings is { IsConfigured: true }) return settings;
        }
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_userFile)!);
        File.WriteAllText(_userFile, JsonSerializer.Serialize(settings, Json));
    }
}
