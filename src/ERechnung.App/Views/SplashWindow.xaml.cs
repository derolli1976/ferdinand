using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using ERechnung.App.Services;

namespace ERechnung.App.Views;

/// <summary>
/// Startbild mit Versionsnummer. Wird vor jedem Dialog beim Start ausgeblendet (<see cref="CloseNow"/>) und
/// schließt, sobald das Hauptfenster gezeichnet ist – frühestens nach <see cref="MinVisible"/>.
/// </summary>
public partial class SplashWindow : Window
{
    public static readonly TimeSpan MinVisible = TimeSpan.FromSeconds(1);
    private readonly Stopwatch _shown = Stopwatch.StartNew();

    public SplashWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {AppInfo.Version}";
    }

    /// <summary>Sofort schließen (z. B. bevor ein Dialog erscheint).</summary>
    public void CloseNow()
    {
        if (IsVisible) Close();
    }

    /// <summary>Schließt, sobald <paramref name="main"/> gezeichnet ist, frühestens nach <see cref="MinVisible"/>.</summary>
    public void CloseAfter(Window main)
    {
        main.ContentRendered += (_, _) =>
        {
            var rest = MinVisible - _shown.Elapsed;
            if (rest <= TimeSpan.Zero) { CloseNow(); return; }
            var timer = new DispatcherTimer { Interval = rest };
            timer.Tick += (_, _) => { timer.Stop(); CloseNow(); };
            timer.Start();
        };
    }
}
