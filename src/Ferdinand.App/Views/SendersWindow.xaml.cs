using System.ComponentModel;
using System.Windows;
using Ferdinand.App.ViewModels;

namespace Ferdinand.App.Views;

/// <summary>Absendefirmen (aus dem Menü „Stammdaten“).</summary>
public partial class SendersWindow : Window
{
    private readonly SendersViewModel _vm;

    public SendersWindow(SendersViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && !_vm.ConfirmClose()) e.Cancel = true;
    }
}
