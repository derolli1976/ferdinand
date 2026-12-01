using System.ComponentModel;
using System.Windows;
using System.Windows.Data;

namespace Ferdinand.App.Services;

/// <summary>Demo-Modus: hängt an den Titel jedes Fensters „(Demo)“ an – auch an gebundene Titel (Rechnungsmaske).</summary>
internal static class DemoTitles
{
    public const string Suffix = " (Demo)";

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) => Attach((Window)sender)));
    }

    private static void Attach(Window window)
    {
        if (BindingOperations.GetBinding(window, Window.TitleProperty) is { } binding)
        {
            // Gebundener Titel: Bindung mit Zusatz neu setzen (ein fester Wert würde die Bindung ersetzen)
            if (binding.StringFormat is null)
                BindingOperations.SetBinding(window, Window.TitleProperty,
                    new Binding(binding.Path.Path) { Mode = BindingMode.OneWay, StringFormat = "{0}" + Suffix });
            return;
        }
        Apply(window);
        // Titel, die erst nach dem Laden gesetzt werden. AddValueChanged hält das Fenster fest (statischer
        // Descriptor) – darum beim Schließen wieder abmelden, sonst bliebe jedes Fenster im Speicher.
        var descriptor = DependencyPropertyDescriptor.FromProperty(Window.TitleProperty, typeof(Window));
        EventHandler changed = (_, _) => Apply(window);
        descriptor.AddValueChanged(window, changed);
        window.Closed += (_, _) => descriptor.RemoveValueChanged(window, changed);
    }

    private static void Apply(Window window)
    {
        if (!(window.Title ?? "").EndsWith(Suffix, StringComparison.Ordinal)) window.Title += Suffix;
    }
}
