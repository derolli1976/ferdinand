using System.Windows;
using Ferdinand.App.ViewModels;

namespace Ferdinand.App.Views;

/// <summary>Dialog „Spalten auswählen“ der Rechnungsliste (Logik in <see cref="ColumnsViewModel"/>).</summary>
public partial class ColumnsWindow : Window
{
    public ColumnsWindow(ColumnsViewModel columns)
    {
        InitializeComponent();
        DataContext = columns;
    }

    private void Accept(object sender, RoutedEventArgs e) => DialogResult = true;

    // Nicht als erledigt markieren: Der Haken soll weiterhin umschalten
    private void ItemPressed(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        ((System.Windows.Controls.ListBoxItem)sender).IsSelected = true;
}
