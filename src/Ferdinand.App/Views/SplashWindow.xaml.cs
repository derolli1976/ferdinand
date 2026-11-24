using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Ferdinand.App.Services;

namespace Ferdinand.App.Views;

/// <summary>
/// Startbild mit Versionsnummer. Wird vor jedem Dialog beim Start ausgeblendet (<see cref="CloseNow"/>) und
/// schließt, sobald das Hauptfenster gezeichnet ist – frühestens nach <see cref="MinVisible"/>.
/// </summary>
public partial class SplashWindow : Window
{
    public static readonly TimeSpan MinVisible = TimeSpan.FromSeconds(1);
    private readonly Stopwatch _shown = Stopwatch.StartNew();
    private bool _closing;

    public SplashWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {AppInfo.Version}";
        Closing += (_, _) => _closing = true;
    }

    /// <summary>Sofort schließen (z. B. bevor ein Dialog erscheint); mehrfacher Aufruf schadet nicht.</summary>
    public void CloseNow()
    {
        // Close() während des Schließens würde eine InvalidOperationException werfen
        if (!_closing && IsVisible) Close();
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
