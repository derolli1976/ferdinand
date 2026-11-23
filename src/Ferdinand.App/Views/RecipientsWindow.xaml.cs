using System.ComponentModel;
using System.Windows;
using Ferdinand.App.ViewModels;

namespace Ferdinand.App.Views;

/// <summary>Empfänger (aus dem Menü „Stammdaten“).</summary>
public partial class RecipientsWindow : Window
{
    private readonly RecipientsViewModel _vm;

    public RecipientsWindow(RecipientsViewModel vm)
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
