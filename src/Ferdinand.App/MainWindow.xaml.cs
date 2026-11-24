using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Ferdinand.App.ViewModels;

namespace Ferdinand.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Activated += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, RefreshAfterActivation);
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    // Doppelklick nur auf Zeilen (nicht auf Spaltenköpfe – die sortieren)
    private void RowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || ViewModel is not { } vm) return;
        if (vm.OpenCommand.CanExecute(null)) vm.OpenCommand.Execute(null);
        e.Handled = true;
    }

    // Rechtsklick wählt die Zeile aus, damit das Kontextmenü für sie gilt
    private void RowRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.DataGridRow row) row.IsSelected = true;
    }

    // Eingabe öffnet, Entf löscht einen Entwurf (die Tabelle ist schreibgeschützt)
    private void GridPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm || Keyboard.Modifiers != ModifierKeys.None) return;
        var command = e.Key switch
        {
            Key.Enter => vm.OpenCommand,
            Key.Delete => vm.DeleteDraftCommand,
            _ => null,
        };
        if (command is null) return;
        e.Handled = true;
        if (command.CanExecute(null)) command.Execute(null);
    }

    // Wieder aktiv (z. B. nach Outlook): Liste neu laden – verzögert, damit ein laufender Befehl (dessen Rückfrage das
    // Fenster eben wieder aktiviert hat) erst fertig wird; nicht, solange ein Dialog offen ist
    private void RefreshAfterActivation()
    {
        if (!IsActive || ComponentDispatcher.IsThreadModal || OwnedWindows.Cast<Window>().Any(w => w.IsVisible)) return;
        ViewModel?.RefreshOnActivation();
    }

    private void ExitClick(object sender, RoutedEventArgs e) => Close();
}
