using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Threading;
using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.App.Views;
using Ferdinand.Application;
using Ferdinand.Application.Demo;

namespace Ferdinand.App;

public partial class App : System.Windows.Application
{
    private SessionLock? _sessionLock;
    private DemoSession? _demo;
    private SplashWindow? _splash;

    /// <summary>Startparameter des Demo-Modus.</summary>
    public const string DemoArgument = "--demo";

    public const string DemoStartMessage =
        "Ferdinand läuft im Demo-Modus mit fiktiven Beispieldaten.\n\n" +
        "Sie können alles ausprobieren – Rechnungen schreiben, finalisieren, stornieren, korrigieren und exportieren. " +
        "Ihre echten Daten und Einstellungen werden dabei nicht verwendet.\n\n" +
        "Alle Änderungen werden beim Beenden verworfen. Erzeugte PDFs tragen das Wasserzeichen „DEMO“.";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // Deutsche Datums-/Zahlenformate in allen Bindungen
        var de = CultureInfo.GetCultureInfo("de-DE");
        CultureInfo.DefaultThreadCurrentCulture = de;
        CultureInfo.DefaultThreadCurrentUICulture = de;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(de.IetfLanguageTag)));

        DispatcherUnhandledException += (_, args) =>
        {
            // Fehler in Ereignissen (auch in Dialogen während des Starts): melden und weiterarbeiten. Ausnahmen aus dem
            // Startablauf selbst erreichen diesen Handler nicht – sie beenden die Anwendung (FailStartup).
            MessageBox.Show($"Unerwarteter Fehler:\n\n{args.Exception.Message}", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        try
        {
            Start(e);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // z. B. defekte Einstellungen oder Datenbank (InvalidOperationException, JsonException …)
            FailStartup(ex);
        }
    }

    /// <summary>
    /// Unerwarteter Fehler beim Start: Startbild schließen, Sitzungssperre bzw. Demodaten freigeben, Meldung zeigen und
    /// beenden – sonst liefe der Prozess wegen <see cref="ShutdownMode.OnExplicitShutdown"/> unsichtbar weiter.
    /// </summary>
    private void FailStartup(Exception ex)
    {
        _splash?.CloseNow();
        _sessionLock?.Dispose();
        _sessionLock = null;
        _demo?.Dispose();
        _demo = null;
        MessageBox.Show($"{AppInfo.Name} konnte nicht gestartet werden:\n\n{ex.Message}", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown();
    }

    private void Start(StartupEventArgs e)
    {
        // Startbild mit Version sofort zeichnen – das Öffnen der Datenbank (Netzlaufwerk) kann dauern
        var splash = _splash = new SplashWindow();
        splash.Show();
        splash.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);

        // Vorschau-PDFs (Kundendaten) aus früheren Sitzungen entfernen – auch extern geöffnete; Fehler ignorieren
        PreviewFiles.DeleteOld(PreviewFiles.MaxAge);

        if (e.Args.Any(a => string.Equals(a, DemoArgument, StringComparison.OrdinalIgnoreCase)))
        {
            StartDemo(splash);
            return;
        }

        var store = new SettingsStore();
        var settings = store.Load(out var settingsError);
        if (settingsError is not null)
        {
            splash.CloseNow();
            MessageBox.Show(settingsError + "\n\nBitte die Speicherorte prüfen.", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        AppServices services;
        while (true)
        {
            if (!settings.IsConfigured)
            {
                splash.CloseNow();
                var dialog = new SettingsWindow(settings);
                if (dialog.ShowDialog() != true) { Shutdown(); return; }
                settings = dialog.Result;
                store.Save(settings);
            }

            try
            {
                // Sitzungssperre nur bei SQLite; mit SQL Server arbeiten mehrere Sitzungen gleichzeitig
                if (settings.UsesSessionLock && !SessionLock.TryAcquire(settings.DataDirectory, out _sessionLock, out var holder))
                {
                    var who = holder is null
                        ? "von einer anderen Sitzung"
                        : $"von {holder.User} auf {holder.Machine} (seit {holder.Since.ToLocalTime():dd.MM.yyyy HH:mm} Uhr)";
                    splash.CloseNow();
                    var answer = MessageBox.Show(
                        $"Der Datenbestand wird gerade {who} verwendet.\n\nEs kann immer nur eine Person gleichzeitig arbeiten.\n\nErneut versuchen?",
                        AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Information);
                    if (answer != MessageBoxResult.Yes) { Shutdown(); return; }
                    continue;
                }
                services = new AppServices(settings);
                break;
            }
            catch (Ferdinand.Data.IncompatibleDatabaseException ex)
            {
                // kein Problem der Speicherorte – nicht auf „Speicherorte ändern“ umleiten
                _sessionLock?.Dispose();
                _sessionLock = null;
                splash.CloseNow();
                MessageBox.Show(ex.Message, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Data.Common.DbException)
            {
                _sessionLock?.Dispose();
                _sessionLock = null;
                splash.CloseNow();
                if (!settings.UsesSessionLock)
                {
                    // SQL Server: kein Datenordner; die Verbindung wird erst in Phase M4 in der Oberfläche einstellbar
                    var retry = MessageBox.Show(
                        $"Die Datenbank ist nicht erreichbar:\n{settings.CreateDatabase().Location}\n\n{ex.Message}\n\nErneut versuchen?",
                        AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (retry != MessageBoxResult.Yes) { Shutdown(); return; }
                    continue;
                }
                var answer = MessageBox.Show(
                    $"Der Datenordner ist nicht erreichbar:\n{settings.DataDirectory}\n\n{ex.Message}\n\nSpeicherorte jetzt ändern?",
                    AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes) { Shutdown(); return; }
                settings = settings with { DataDirectory = "" };
            }
        }

        // Notfall-Datei „pin-reset“ nur im Datenordner (SQLite); bei SQL Server entfernt die IT die PIN per SQL
        if (settings.UsesSessionLock && services.AdminLock.ApplyResetFile(settings.DataDirectory) is { } resetMessage)
        {
            splash.CloseNow();
            MessageBox.Show(resetMessage, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        ShowMainWindow(services, store, splash);
    }

    private MainWindow ShowMainWindow(AppServices services, SettingsStore store, SplashWindow splash)
    {
        var ui = new UiService();
        var window = new MainWindow { DataContext = new MainViewModel(services, ui, store), Title = AppInfo.Title };
        splash.CloseAfter(window);
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        window.Show();
        return window;
    }

    /// <summary>
    /// Demo-Modus: frischer temporärer Datenordner mit Demodaten; echte Einstellungen und Daten bleiben unberührt.
    /// Beim Beenden wird der Ordner gelöscht (<see cref="OnExit"/>).
    /// </summary>
    private void StartDemo(SplashWindow splash)
    {
        AppServices services;
        try
        {
            _demo = DemoSession.Start(DateOnly.FromDateTime(DateTime.Today));
            services = new AppServices(_demo.Settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.Data.Common.DbException)
        {
            _demo?.Dispose();
            _demo = null;
            splash.CloseNow();
            MessageBox.Show("Der Demo-Modus konnte nicht gestartet werden:\n\n" + ex.Message, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        DemoTitles.Register();
        var window = ShowMainWindow(services, new SettingsStore(), splash);
        window.Dispatcher.BeginInvoke(() =>
                MessageBox.Show(window, DemoStartMessage, AppInfo.Name + DemoTitles.Suffix, MessageBoxButton.OK, MessageBoxImage.Information),
            DispatcherPriority.ApplicationIdle);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _sessionLock?.Dispose();
        _demo?.Dispose();
        base.OnExit(e);
    }
}

/// <summary>true → Collapsed, false → Visible.</summary>
public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility.Collapsed;
}

/// <summary>Kehrt einen Wahrheitswert um (z. B. für Radiobuttons).</summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}
