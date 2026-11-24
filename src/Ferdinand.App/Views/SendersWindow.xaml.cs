using System.Windows;
using Ferdinand.App.ViewModels;

namespace Ferdinand.App.Views;

/// <summary>Absendefirmen (aus dem Menü „Stammdaten“); fragt beim Schließen nach ungespeicherten Änderungen.</summary>
public partial class SendersWindow : Window
{
    public SendersWindow(SendersViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        this.ConfirmWith(vm.ConfirmClose);
    }
}
