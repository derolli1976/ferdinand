using System.Windows;

namespace Ferdinand.App.Views;

/// <summary>Rückfrage beim Schließen von Fenstern mit ungespeicherten Änderungen.</summary>
internal static class WindowClosing
{
    /// <summary>
    /// Schließen nur, wenn <paramref name="confirmClose"/> zustimmt (z. B. Rückfrage „Jetzt speichern?“); sonst bleibt
    /// das Fenster offen. Ein schon abgebrochenes Schließen fragt nicht.
    /// </summary>
    public static void ConfirmWith(this Window window, Func<bool> confirmClose) =>
        window.Closing += (_, e) =>
        {
            if (!e.Cancel && !confirmClose()) e.Cancel = true;
        };
}
