using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
            CommitFocusedInput(window);
            return confirmClose();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (report is not null) report(ex);
            else MessageBox.Show(window, FailureMessage(ex), AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    /// <summary>
    /// Übernimmt die Eingabe im fokussierten Feld, bevor die Rückfrage <c>IsDirty</c> prüft bzw. speichert: Textfelder
    /// binden meist erst beim Verlassen, und Esc, X oder Alt+F4 verlassen das Feld nicht (Befund 11). Ein DatePicker
    /// übernimmt getippten Text sonst erst beim Verlassen – hier wird er wie dort gelesen (Sprache des Feldes); nicht
    /// lesbarer Text bleibt unberücksichtigt, wie beim Verlassen auch.
    /// </summary>
    internal static void CommitFocusedInput(Window window)
    {
        if (FocusManager.GetFocusedElement(window) is not DependencyObject focused) return;
        if (Ancestor<DatePicker>(focused) is { } picker && focused is TextBox dateBox)
        {
            var text = dateBox.Text.Trim();
            if (text.Length == 0)
            {
                if (picker.SelectedDate is not null) picker.SetCurrentValue(DatePicker.SelectedDateProperty, null);
            }
            else if (DateTime.TryParse(text, picker.Language.GetSpecificCulture(), DateTimeStyles.None, out var date)
                     && picker.SelectedDate != date.Date)
                picker.SetCurrentValue(DatePicker.SelectedDateProperty, date.Date);
            return;
        }
        if (focused is TextBox box) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        if (focused is ComboBox { IsEditable: true } combo) combo.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
    }

    private static T? Ancestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null and not T)
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        return element as T;
    }

    internal static string FailureMessage(Exception ex) =>
        (App.DatabaseUnavailable(ex) ?? $"Beim Schließen ist ein Fehler aufgetreten:\n\n{ex.Message}") +
        "\n\nDas Fenster bleibt geöffnet. Die Eingaben sind noch vorhanden, aber nicht gespeichert.";
}
