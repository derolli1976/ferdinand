using System.Windows;
using System.Windows.Input;
using ERechnung.App.ViewModels;

namespace ERechnung.App;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private void InvoiceDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.OpenCommand.CanExecute(null)) vm.OpenCommand.Execute(null);
    }
}
