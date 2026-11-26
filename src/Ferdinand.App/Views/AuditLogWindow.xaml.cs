using System.Windows;
using Ferdinand.App.ViewModels;

namespace Ferdinand.App.Views;

/// <summary>Fenster „Protokoll“ (<see cref="AuditLogViewModel"/>).</summary>
public partial class AuditLogWindow : Window
{
    public AuditLogWindow(AuditLogViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
