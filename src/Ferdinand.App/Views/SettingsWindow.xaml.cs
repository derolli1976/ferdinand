using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Ferdinand.App.ViewModels;
using Microsoft.Win32;

namespace Ferdinand.App.Views;

/// <summary>Dialog „Datenbank und Speicherorte“ (<see cref="SettingsViewModel"/>).</summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm;

    public SettingsWindow(SettingsViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        vm.PropertyChanged += OnBusyChanged;
        Closed += (_, _) => vm.PropertyChanged -= OnBusyChanged;
    }

    public SettingsViewModel Vm => _vm;

    private void OnBusyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.IsBusy)) Cursor = _vm.IsBusy ? Cursors.Wait : null;
    }

    private void BrowseData(object sender, RoutedEventArgs e) => _vm.DataDirectory = Browse(_vm.DataDirectory);

    private void BrowseArchive(object sender, RoutedEventArgs e) => _vm.ArchiveDirectory = Browse(_vm.ArchiveDirectory);

    private string Browse(string current)
    {
        var dialog = new OpenFolderDialog { Title = "Ordner auswählen" };
        if (Directory.Exists(current)) dialog.InitialDirectory = current;
        return dialog.ShowDialog(this) == true ? dialog.FolderName : current;
    }

    private async void Accept(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await _vm.AcceptAsync()) DialogResult = true;
        }
        catch (InvalidOperationException)
        {
            // Fenster wurde während der Prüfung geschlossen – DialogResult nicht mehr setzbar
        }
    }
}
