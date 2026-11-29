using System.Windows;
using Ferdinand.App.Services;

namespace Ferdinand.App.Views;

/// <summary>Rückfrage beim Schließen von Fenstern mit ungespeicherten Änderungen.</summary>
internal static class WindowClosing
{
    /// <summary>
    /// Schließen nur, wenn <paramref name="confirmClose"/> zustimmt (z. B. Rückfrage „Jetzt speichern?“); sonst bleibt
    /// das Fenster offen. Ein schon abgebrochenes Schließen fragt nicht.
    /// </summary>
    /// <param name="report">Meldet einen Fehler der Rückfrage (siehe <see cref="MayClose"/>).</param>
    public static void ConfirmWith(this Window window, Func<bool> confirmClose, Action<Exception>? report = null) =>
        window.Closing += (_, e) =>
        {
            if (!e.Cancel && !window.MayClose(confirmClose, report)) e.Cancel = true;
        };

    /// <summary>
    /// Führt die Rückfrage (samt Speichern) beim Schließen aus. Scheitert sie mit einer Ausnahme – z. B. weil die
    /// Datenbank beim Speichern nicht erreichbar ist –, bleibt das Fenster offen: WPF schließt ein Fenster sonst auch
    /// dann zu Ende, wenn die Behandlung von <c>Closing</c> eine Ausnahme wirft, und die Eingaben wären verloren.
    /// </summary>
    /// <param name="report">Meldet den Fehler; ohne Angabe ein Meldungsfenster über <paramref name="window"/>.</param>
    public static bool MayClose(this Window window, Func<bool> confirmClose, Action<Exception>? report = null)
    {
        try
        {
            return confirmClose();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (report is not null) report(ex);
            else MessageBox.Show(window, FailureMessage(ex), AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    internal static string FailureMessage(Exception ex) =>
        (App.DatabaseUnavailable(ex) ?? $"Beim Schließen ist ein Fehler aufgetreten:\n\n{ex.Message}") +
        "\n\nDas Fenster bleibt geöffnet. Die Eingaben sind noch vorhanden, aber nicht gespeichert.";
}
