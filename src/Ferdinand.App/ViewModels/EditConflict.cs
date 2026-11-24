using Ferdinand.App.Services;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Mehrbenutzerbetrieb: Meldungen, wenn ein Stammsatz beim Speichern inzwischen in einer anderen Sitzung geändert
/// (<see cref="Ferdinand.Data.ConcurrencyConflictException"/>) oder gelöscht wurde
/// (<see cref="Ferdinand.Data.RecordDeletedException"/>). Überschrieben wird nie; wer geändert hat, ist nicht bekannt.
/// </summary>
internal static class EditConflict
{
    /// <summary>
    /// Fragt nach einem Konflikt, wie es weitergeht: <c>true</c> = neu laden (eigene Änderungen verwerfen),
    /// <c>false</c> = weiter bearbeiten (Eingaben bleiben, nichts gespeichert).
    /// </summary>
    /// <param name="subject">Datensatz mit Artikel, z. B. „Der Empfänger „Kunde AG““.</param>
    public static bool AskReload(IUiService ui, string subject) => ui.Confirm(
        $"{subject} wurde inzwischen in einer anderen Sitzung geändert. Es wurde nichts gespeichert.\n\n" +
        "Ja = neu laden: Ihre Änderungen werden verworfen, der aktuelle Stand wird angezeigt.\n" +
        "Nein = weiter bearbeiten: Ihre Eingaben bleiben stehen (z. B. zum Übertragen), gespeichert wird nichts.");

    /// <summary>Hinweis: Der Datensatz wurde in einer anderen Sitzung gelöscht.</summary>
    public static void ReportDeleted(IUiService ui, string subject) =>
        ui.Error($"{subject} wurde inzwischen in einer anderen Sitzung gelöscht. Es wurde nichts gespeichert.");
}
