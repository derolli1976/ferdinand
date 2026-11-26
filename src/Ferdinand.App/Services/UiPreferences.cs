using System.Data.Common;
using System.Text.Json;
using Ferdinand.App.ViewModels;
using Ferdinand.Data;

namespace Ferdinand.App.Services;

/// <summary>
/// Persönliche Anzeige-Einstellungen (Spalten der Rechnungsliste) – je Benutzer in der Datenbank (ab Schema 7), damit
/// sie an jedem Arbeitsplatz gelten. Ohne gespeicherte Spalten wird die frühere Einstellung aus
/// <c>%APPDATA%\Ferdinand\ui.json</c> übernommen (Spalte „Zuletzt bearbeitet“ ausgeblendet). Fehler beim Lesen oder
/// Schreiben werden ignoriert (Standard), die Anzeige ist nie wichtig genug für eine Meldung.
/// </summary>
public sealed class UiPreferences
{
    private sealed record LegacyData(bool ShowLastEditedColumn = true);

    private readonly UserSettingsRepository? _store;
    private readonly string _legacyFile;

    /// <param name="store">Einstellungen des Benutzers; <c>null</c> = nur Standard (nichts wird gespeichert).</param>
    /// <param name="legacyFile">Frühere Datei <c>ui.json</c> (Tests: eigene Datei).</param>
    public UiPreferences(UserSettingsRepository? store, string? legacyFile = null)
    {
        _store = store;
        _legacyFile = legacyFile ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ferdinand", "ui.json");
    }

    /// <summary>Spalten der Rechnungsliste: Reihenfolge, Sichtbarkeit, Breite (immer vollständig und gültig).</summary>
    public IReadOnlyList<ColumnSetting> ListColumns
    {
        get
        {
            string? text = null;
            try { text = _store?.Get(InvoiceListColumns.SettingKey); }
            catch (Exception ex) when (ex is DbException or InvalidOperationException or IOException or TimeoutException) { }
            return InvoiceListColumns.Normalize(InvoiceListColumns.Deserialize(text) ?? FromLegacyFile());
        }
        set
        {
            try { _store?.Set(InvoiceListColumns.SettingKey, InvoiceListColumns.Serialize(InvoiceListColumns.Normalize(value))); }
            catch (Exception ex) when (ex is DbException or InvalidOperationException or IOException or TimeoutException) { }
        }
    }

    /// <summary>Standardspalten, „Zuletzt bearbeitet“ ausgeblendet, wenn die frühere Datei das festhält.</summary>
    private IReadOnlyList<ColumnSetting> FromLegacyFile()
    {
        var showLastEdited = true;
        try
        {
            if (File.Exists(_legacyFile))
                showLastEdited = JsonSerializer.Deserialize<LegacyData>(File.ReadAllText(_legacyFile))?.ShowLastEditedColumn ?? true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return InvoiceListColumns.Default.Select(c => c.Key == "last_edited" ? c with { Visible = showLastEdited } : c).ToList();
    }
}
