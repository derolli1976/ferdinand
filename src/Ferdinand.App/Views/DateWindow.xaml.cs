using System.Windows;
using Ferdinand.App.Services;

namespace Ferdinand.App.Views;

/// <summary>Fragt ein Datum innerhalb eines Bereichs ab (z. B. Versanddatum).</summary>
public partial class DateWindow : Window
{
    private readonly DateOnly _min;
    private readonly DateOnly _max;

    public DateWindow(string title, string message, DateOnly initial, DateOnly min, DateOnly max)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        _min = min;
        _max = max;
        Picker.DisplayDateStart = min.ToDateTime(TimeOnly.MinValue);
        Picker.DisplayDateEnd = max.ToDateTime(TimeOnly.MinValue);
        Picker.SelectedDate = initial.ToDateTime(TimeOnly.MinValue);
        Loaded += (_, _) => Picker.Focus();
    }

    public DateOnly Result { get; private set; }

    private void Accept(object sender, RoutedEventArgs e)
    {
        if (De.ToDateOnly(Picker.SelectedDate) is not { } date) { ErrorText.Text = "Bitte ein Datum wählen."; return; }
        if (date < _min || date > _max)
        {
            ErrorText.Text = $"Das Datum muss zwischen {De.Date(_min)} und {De.Date(_max)} liegen.";
            return;
        }
        Result = date;
        DialogResult = true;
    }
}
