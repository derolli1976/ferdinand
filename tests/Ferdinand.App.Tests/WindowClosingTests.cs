using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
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

    /// <summary>Eingaben, deren Bindung erst beim Verlassen des Feldes übernimmt (Stammdaten, Datumsfelder).</summary>
    private sealed class Model : INotifyPropertyChanged
    {
        public string Name { get; set => (field, _) = (value, Changed()); } = "alt";
        public DateTime? Date { get; set => (field, _) = (value, Changed()); }
        public int Changes { get; private set; }
        private bool Changed() { Changes++; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null)); return true; }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>
    /// Befund 11: Steht der Cursor beim Schließen (Esc, X, Alt+F4) noch im geänderten Feld, muss die Eingabe vor der
    /// Rückfrage übernommen werden – sonst gilt das Fenster als unverändert bzw. es wird ohne das Feld gespeichert.
    /// </summary>
    [Theory]
    [InlineData("text")]
    [InlineData("date")]
    public void MayClose_TakesOverTheFocusedInput_BeforeAsking(string field)
    {
        var model = new Model();
        var changesWhenAsked = -1;
        RunOnStaThread(() =>
        {
            var name = new TextBox();
            name.SetBinding(TextBox.TextProperty, new Binding(nameof(Model.Name)));
            var date = new DatePicker();
            date.SetBinding(DatePicker.SelectedDateProperty, new Binding(nameof(Model.Date)));
            var window = new Window
            {
                Width = 300, Height = 200, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual,
                WindowStyle = WindowStyle.None, ShowInTaskbar = false, DataContext = model,
                Language = System.Windows.Markup.XmlLanguage.GetLanguage("de-DE"), // wie im Programm (App.OnStartup)
                Content = new StackPanel { Children = { name, date } },
            };
            window.Show();
            window.Activate();
            if (field == "text")
            {
                name.Focus();
                name.Text = "neu";
            }
            else
            {
                date.ApplyTemplate();
                var box = (TextBox)date.Template.FindName("PART_TextBox", date);
                box.Focus();
                box.Text = "24.12.2026";
            }
            Assert.Equal(0, model.Changes); // noch nicht übernommen
            window.MayClose(() => { changesWhenAsked = model.Changes; return true; });
            window.Close();
        });

        Assert.True(changesWhenAsked > 0, "Die Eingabe war bei der Rückfrage noch nicht übernommen.");
        if (field == "text") Assert.Equal("neu", model.Name);
        else Assert.Equal(new DateTime(2026, 12, 24), model.Date);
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
