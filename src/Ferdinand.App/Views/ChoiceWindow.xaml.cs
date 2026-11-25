using System.Windows;
using System.Windows.Controls;

namespace Ferdinand.App.Views;

/// <summary>
/// Meldung mit frei beschrifteten Schaltflächen (z. B. „Erneut versuchen“, „Einstellungen ändern“, „Beenden“) – eine
/// MessageBox kennt nur Ja/Nein/Abbrechen. Die erste Schaltfläche ist die Vorgabe, die letzte gilt beim Schließen.
/// </summary>
public partial class ChoiceWindow : Window
{
    public ChoiceWindow(string title, string message, params string[] choices)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        Choice = choices.Length - 1;
        for (var i = 0; i < choices.Length; i++)
        {
            var index = i;
            var button = new Button { Content = choices[i], IsDefault = i == 0, IsCancel = i == choices.Length - 1, Margin = new Thickness(8, 2, 0, 2) };
            if (i == 0) button.Style = (Style)FindResource("Primary");
            button.Click += (_, _) => { Choice = index; DialogResult = true; };
            Buttons.Children.Add(button);
        }
    }

    /// <summary>Index der gewählten Schaltfläche; beim Schließen über das Fenster die letzte.</summary>
    public int Choice { get; private set; }

    /// <summary>Zeigt die Meldung modal und liefert den Index der gewählten Schaltfläche.</summary>
    public static int Show(string title, string message, params string[] choices)
    {
        var window = new ChoiceWindow(title, message, choices);
        window.ShowDialog();
        return window.Choice;
    }
}
