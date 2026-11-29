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
    /// <summary>Dienste der laufenden Sitzung (für die Meldung bei Datenbankausfall); <c>null</c> während des Starts.</summary>
    private AppServices? _services;

    /// <summary>
    /// Meldung, wenn <paramref name="ex"/> bedeutet, dass die Datenbank der laufenden Sitzung nicht erreichbar ist
    /// (<see cref="DatabaseMessages.Unavailable"/>); sonst <c>null</c>.
    /// </summary>
    internal static string? DatabaseUnavailable(Exception ex) =>
        Current is App { _services: { } services } ? DatabaseMessages.Unavailable(services.Settings, ex) : null;

    /// <summary>Startparameter des Demo-Modus.</summary>
    public const string DemoArgument = "--demo";

    public const string DemoStartMessage =
        "FERDInAND läuft im Demo-Modus mit fiktiven Beispieldaten.\n\n" +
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
            // Datenbank während der Arbeit nicht erreichbar (z. B. SQL Server neu gestartet): verständliche Meldung
            if (_services is { } services && DatabaseMessages.Unavailable(services.Settings, args.Exception) is { } unavailable)
                MessageBox.Show(unavailable, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            else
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
        PdfCopies.DeleteOld(PreviewFiles.MaxAge);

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
            MessageBox.Show(settingsError + "\n\nBitte die Einstellungen unter „Datenbank und Speicherorte“ prüfen.", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        AppServices services;
        while (true)
        {
            if (!settings.IsConfigured)
            {
                splash.CloseNow();
                if (EditSettings(settings, store) is not { } edited) { Shutdown(); return; }
                settings = edited;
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
            catch (Exception ex) when (settings.DatabaseKind == DatabaseKind.SqlServer && DatabaseMessages.IsSqlServerStartFailure(ex))
            {
                // SQL Server: ungültige Angaben, Server nicht erreichbar, Schema fehlt/passt nicht – auch eine falsch
                // gewählte Datenbank lässt sich so in der Oberfläche korrigieren
                splash.CloseNow();
                var choice = (DatabaseMessages.StartChoice)ChoiceWindow.Show(
                    AppInfo.Name, DatabaseMessages.SqlServerStartFailure(settings, ex), DatabaseMessages.StartChoices);
                if (choice == DatabaseMessages.StartChoice.Exit) { Shutdown(); return; }
                if (choice == DatabaseMessages.StartChoice.EditSettings)
                {
                    if (EditSettings(settings, store) is not { } edited) { Shutdown(); return; }
                    settings = edited;
                }
                continue;
            }
            catch (Ferdinand.Data.IncompatibleDatabaseException ex)
            {
                // SQLite: kein Problem der Speicherorte – nicht auf „Speicherorte ändern“ umleiten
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

    /// <summary>
    /// Dialog „Datenbank und Speicherorte“ beim Start; speichert das Ergebnis für den Benutzer. <c>null</c> bei Abbruch.
    /// Eine vorrangige Vorgabedatei gilt für diese Sitzung nicht – die eingegebenen Werte werden sofort verwendet.
    /// </summary>
    private static AppSettings? EditSettings(AppSettings current, SettingsStore store)
    {
        var dialog = new SettingsWindow(new SettingsViewModel(current, new UiService()));
        if (dialog.ShowDialog() != true) return null;
        store.Save(dialog.Vm.Result);
        return dialog.Vm.Result;
    }

    private MainWindow ShowMainWindow(AppServices services, SettingsStore store, SplashWindow splash)
    {
        _services = services;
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
