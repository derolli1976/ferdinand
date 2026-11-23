using Ferdinand.Application;

namespace Ferdinand.App.Services;

/// <summary>
/// Einstellungsdateien mit Vorrang vor den Benutzereinstellungen – gleiche Reihenfolge wie
/// <see cref="Ferdinand.Application.SettingsStore"/> (Programmordner, dann ProgramData).
/// </summary>
internal static class SettingsLocations
{
    private const string FileName = "ferdinand.settings.json";

    /// <summary>Erste vorhandene Vorgabedatei oder <c>null</c>.</summary>
    public static string? FindOverride()
    {
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return FindOverride(AppContext.BaseDirectory, Path.Combine(common, "Ferdinand"), Path.Combine(common, LegacyNames.Folder));
    }

    /// <summary>Wie <see cref="FindOverride()"/>; je Ort zuerst der neue, dann der alte Dateiname (bis 0.2.0).</summary>
    internal static string? FindOverride(string appDirectory, string commonDirectory, string? legacyCommonDirectory = null) =>
        new[]
        {
            Path.Combine(appDirectory, FileName), Path.Combine(appDirectory, LegacyNames.SettingsFile),
            Path.Combine(commonDirectory, FileName),
            legacyCommonDirectory is null ? null : Path.Combine(legacyCommonDirectory, LegacyNames.SettingsFile),
        }.OfType<string>().FirstOrDefault(File.Exists);
}
