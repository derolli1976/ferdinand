namespace ERechnung.App.Services;

/// <summary>
/// Einstellungsdateien mit Vorrang vor den Benutzereinstellungen – gleiche Reihenfolge wie
/// <see cref="ERechnung.Application.SettingsStore"/> (Programmordner, dann ProgramData).
/// </summary>
internal static class SettingsLocations
{
    private const string FileName = "erechnung.settings.json";

    /// <summary>Erste vorhandene Vorgabedatei oder <c>null</c>.</summary>
    public static string? FindOverride() => FindOverride(
        AppContext.BaseDirectory,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ERechnung"));

    internal static string? FindOverride(string appDirectory, string commonDirectory) =>
        new[] { Path.Combine(appDirectory, FileName), Path.Combine(commonDirectory, FileName) }.FirstOrDefault(File.Exists);
}
