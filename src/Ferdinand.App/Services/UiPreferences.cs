using System.Text.Json;

namespace Ferdinand.App.Services;

/// <summary>
/// Persönliche Anzeige-Einstellungen (z. B. ausgeblendete Spalten) in <c>%APPDATA%\Ferdinand\ui.json</c> – getrennt von
/// den Einstellungen zu Datenbank und Speicherorten, die eine Vorgabedatei für alle überdecken kann. Fehler beim Lesen
/// oder Schreiben werden ignoriert (Standardwerte), die Anzeige ist nie wichtig genug für eine Meldung.
/// </summary>
public sealed class UiPreferences
{
    private sealed record Data(bool ShowLastEditedColumn = true);

    private readonly string _file;
    private Data _data;

    public UiPreferences(string? file = null)
    {
        _file = file ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ferdinand", "ui.json");
        try { _data = File.Exists(_file) ? JsonSerializer.Deserialize<Data>(File.ReadAllText(_file)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { _data = new(); }
    }

    /// <summary>Spalte „Zuletzt bearbeitet“ in der Rechnungsliste anzeigen (Standard: ja).</summary>
    public bool ShowLastEditedColumn
    {
        get => _data.ShowLastEditedColumn;
        set { _data = _data with { ShowLastEditedColumn = value }; Save(); }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
