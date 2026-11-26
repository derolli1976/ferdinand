using System.Windows;

namespace Ferdinand.App;

/// <summary>
/// Schlüssel einer Spalte der Rechnungsliste (<c>local:ListColumn.Key="number"</c>) – verbindet die Spalten im XAML mit
/// <see cref="ViewModels.InvoiceListColumns"/> und den gespeicherten Einstellungen. <c>DataGridColumn</c> hat kein <c>Tag</c>.
/// </summary>
public static class ListColumn
{
    public static readonly DependencyProperty KeyProperty =
        DependencyProperty.RegisterAttached("Key", typeof(string), typeof(ListColumn));

    public static string? GetKey(DependencyObject element) => (string?)element.GetValue(KeyProperty);

    public static void SetKey(DependencyObject element, string? value) => element.SetValue(KeyProperty, value);
}
