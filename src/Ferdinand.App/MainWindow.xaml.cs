using System.Windows;
using System.Windows.Controls;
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
        DataContextChanged += OnDataContextChanged;
        _saveColumns = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _saveColumns.Tick += (_, _) => SaveColumns();
        // Breite per Maus geändert: verzögert speichern (beim Ziehen ändert sie sich laufend)
        var width = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(DataGridColumn.WidthProperty, typeof(DataGridColumn));
        foreach (var column in InvoiceGrid.Columns)
            width.AddValueChanged(column, (_, _) => { if (!_applying) { _saveColumns.Stop(); _saveColumns.Start(); } });
        Closing += (_, _) => { if (_saveColumns.IsEnabled) SaveColumns(); };
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private readonly DispatcherTimer _saveColumns;
    private bool _applying;

    /// <summary>Zuletzt angewendeter bzw. gespeicherter Stand – nur Änderungen dagegen werden gespeichert.</summary>
    private IReadOnlyList<ColumnSetting> _savedColumns = [];

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is MainViewModel old) old.ColumnsChanged -= OnColumnsChanged;
        if (e.NewValue is MainViewModel vm) vm.ColumnsChanged += OnColumnsChanged;
        ApplyColumns();
    }

    private void OnColumnsChanged(object? sender, EventArgs e) => ApplyColumns();

    private Dictionary<string, DataGridColumn> ColumnsByKey() =>
        InvoiceGrid.Columns.Where(c => ListColumn.GetKey(c) is not null).ToDictionary(c => ListColumn.GetKey(c)!, StringComparer.Ordinal);

    // Spalten sind nicht Teil des visuellen Baums (keine Bindung an das ViewModel) – Reihenfolge, Sichtbarkeit und
    // Breite hier setzen
    private void ApplyColumns()
    {
        if (ViewModel is not { } vm) return;
        var columns = ColumnsByKey();
        _applying = true;
        try
        {
            var index = 0;
            _savedColumns = vm.Preferences.ListColumns;
            foreach (var setting in _savedColumns)
            {
                if (!columns.TryGetValue(setting.Key, out var column)) continue;
                column.DisplayIndex = index++;
                column.Visibility = setting.Visible ? Visibility.Visible : Visibility.Collapsed;
                column.Width = setting.Width is { } w ? new DataGridLength(w) : DefaultWidths[setting.Key];
            }
        }
        finally
        {
            _applying = false;
        }
    }

    /// <summary>Breiten aus dem XAML (Auto, Stern oder fest) – für „Standard“ und Spalten ohne gespeicherte Breite.</summary>
    private Dictionary<string, DataGridLength> DefaultWidths =>
        _defaultWidths ??= InvoiceGrid.Columns.Where(c => ListColumn.GetKey(c) is not null).ToDictionary(c => ListColumn.GetKey(c)!, c => c.Width, StringComparer.Ordinal);

    private Dictionary<string, DataGridLength>? _defaultWidths;

    /// <summary>
    /// Aktuelle Spalten speichern: Reihenfolge wie angezeigt, Breite nur, wenn sie von Hand gesetzt wurde (feste Breite
    /// abweichend vom Standard) – sonst bleibt die Standardbreite (Auto/Stern) wirksam.
    /// </summary>
    private void SaveColumns()
    {
        _saveColumns.Stop();
        if (ViewModel is not { } vm) return;
        var defaults = DefaultWidths;
        var current = InvoiceGrid.Columns
            .Where(c => ListColumn.GetKey(c) is not null)
            .OrderBy(c => c.DisplayIndex)
            .Select(c =>
            {
                var key = ListColumn.GetKey(c)!;
                var manual = c.Width.IsAbsolute && c.Width != defaults[key];
                return new ColumnSetting(key, c.Visibility == Visibility.Visible, manual ? c.Width.Value : null);
            })
            .ToList();
        // Auto-Spalten melden beim Laden und Blättern laufend Breitenänderungen – nur Änderungen schreiben
        if (current.SequenceEqual(_savedColumns)) return;
        vm.Preferences.ListColumns = current;
        _savedColumns = current;
    }

    private void GridColumnReordered(object? sender, DataGridColumnEventArgs e) => SaveColumns();

    private void ChooseColumnsClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm) return;
        if (_saveColumns.IsEnabled) SaveColumns(); // eben geänderte Breiten nicht verlieren
        vm.ChooseColumnsCommand.Execute(null);
    }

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
