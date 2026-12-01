using System.Windows.Threading;

namespace Ferdinand.App.Services;

/// <summary>
/// Führt eine Benachrichtigung der Oberfläche aus, wenn WPF mit der laufenden Aktualisierung fertig ist – z. B. um eine
/// Auswahl nach einem gescheiterten Laden auf den bisherigen Wert zurückzusetzen. WPF übergeht Änderungen, die während
/// der eigenen Aktualisierung einer Bindung eintreffen; mit normaler Priorität kam die Benachrichtigung im laufenden
/// Programm noch zu früh (mit offline genommener Datenbank beobachtet), darum mit Leerlauf-Priorität.
/// Ohne WPF-Dispatcher (Tests) sofort.
/// </summary>
internal static class UiLater
{
    public static void Run(Action action)
    {
        if (SynchronizationContext.Current is DispatcherSynchronizationContext)
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, action);
        else action();
    }
}
