using System.Windows;
using Ferdinand.App.ViewModels;

namespace Ferdinand.App.Views;

/// <summary>Empfänger (aus dem Menü „Stammdaten“); fragt beim Schließen nach ungespeicherten Änderungen.</summary>
public partial class RecipientsWindow : Window
{
    public RecipientsWindow(RecipientsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        this.ConfirmWith(vm.ConfirmClose);
    }
}
