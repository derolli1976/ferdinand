using System.Windows;

namespace Ferdinand.App.Views;

/// <summary>
/// Verdeckte Eingabe der Admin-PIN; optional mit Wiederholung (neue PIN festlegen). Die Prüfung der PIN selbst
/// übernimmt das ViewModel.
/// </summary>
public partial class PinWindow : Window
{
    private readonly bool _confirm;

    public PinWindow(string title, string message, bool confirm)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        _confirm = confirm;
        if (confirm)
        {
            PinLabel.Text = "Neue PIN";
            RepeatPanel.Visibility = Visibility.Visible;
        }
        Loaded += (_, _) => Pin.Focus();
    }

    /// <summary>Eingegebene PIN (nach OK).</summary>
    public string Result { get; private set; } = "";

    private void Accept(object sender, RoutedEventArgs e)
    {
        if (_confirm && Pin.Password != Repeat.Password)
        {
            ErrorText.Text = "Die beiden Eingaben stimmen nicht überein.";
            Repeat.Clear();
            Repeat.Focus();
            return;
        }
        Result = Pin.Password;
        DialogResult = true;
    }
}
