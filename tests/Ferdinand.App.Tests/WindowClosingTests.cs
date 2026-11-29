using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using Ferdinand.App.Views;

namespace Ferdinand.App.Tests;

/// <summary>Rückfrage beim Schließen (<see cref="WindowClosing"/>) an einem echten Fenster.</summary>
public class WindowClosingTests
{
    /// <summary>
    /// WPF schließt ein Fenster zu Ende, wenn die Behandlung von <c>Closing</c> eine Ausnahme wirft. Scheitert das
    /// Speichern in der Rückfrage (Datenbank nicht erreichbar), muss das Fenster deshalb offen bleiben.
    /// </summary>
    [Fact]
    public void ConfirmWith_ExceptionWhileSaving_KeepsWindowOpen_AndReports()
    {
        var reported = new List<Exception>();
        var closedAfterFailure = true;
        var visibleAfterFailure = false;
        var closedAfterSuccess = false;

        RunOnStaThread(() =>
        {
            var window = new Window
            {
                Width = 100, Height = 100, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual,
                WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false,
            };
            var closed = false;
            var databaseDown = true;
            window.Closed += (_, _) => closed = true;
            window.ConfirmWith(() => databaseDown ? throw new InvalidOperationException("Datenbank nicht erreichbar") : true, reported.Add);
            window.Show();

            window.Close();
            closedAfterFailure = closed;
            visibleAfterFailure = window.IsVisible;

            databaseDown = false;
            window.Close();
            closedAfterSuccess = closed;
        });

        Assert.False(closedAfterFailure);
        Assert.True(visibleAfterFailure);
        Assert.Equal("Datenbank nicht erreichbar", Assert.Single(reported).Message);
        Assert.True(closedAfterSuccess);
    }

    /// <summary>WPF-Fenster brauchen einen STA-Thread; Ausnahmen (auch fehlgeschlagene Prüfungen) reicht der Aufrufer weiter.</summary>
    private static void RunOnStaThread(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
