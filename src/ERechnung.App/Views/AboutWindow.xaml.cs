using System.Windows;
using ERechnung.App.ViewModels;

namespace ERechnung.App.Views;

/// <summary>Fenster „Über Ferdinand“.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow(AboutViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }
}
