using System.Windows;

namespace Ferdinand.App.Views;

/// <summary>
/// Fragt einen Text ab (z. B. eine neue Rechnungsnummer). Die Prüfung übergibt der Aufrufer; bei einer Meldung bleibt
/// der Dialog offen.
/// </summary>
public partial class TextWindow : Window
{
    private readonly Func<string, string?> _validate;

    public TextWindow(string title, string message, string initial, Func<string, string?> validate)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        Input.Text = initial;
        _validate = validate;
        Loaded += (_, _) => { Input.Focus(); Input.SelectAll(); };
    }

    /// <summary>Eingabe ohne Leerraum außen (nach OK).</summary>
    public string Result { get; private set; } = "";

    private void Accept(object sender, RoutedEventArgs e)
    {
        var text = Input.Text.Trim();
        if (_validate(text) is { } problem)
        {
            ErrorText.Text = problem;
            Input.Focus();
            return;
        }
        Result = text;
        DialogResult = true;
    }
}
