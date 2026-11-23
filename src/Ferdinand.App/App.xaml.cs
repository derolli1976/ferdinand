using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Threading;
using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.App.Views;
using Ferdinand.Application;

namespace Ferdinand.App;

public partial class App : System.Windows.Application
{
    private SessionLock? _sessionLock;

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

        // Startbild mit Version sofort zeichnen – das Öffnen der Datenbank (Netzlaufwerk) kann dauern
        var splash = new SplashWindow();
        splash.Show();
        splash.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);

        // Vorschau-PDFs (Kundendaten) aus früheren Sitzungen entfernen – auch extern geöffnete; Fehler ignorieren
        PreviewFiles.DeleteOld(PreviewFiles.MaxAge);
        // Arbeitsordner der Versionen bis 0.2.0 (Vorschau, WebView2-Profil) entfernen
        LegacyNames.TryDeleteFolder(Path.Combine(Path.GetTempPath(), LegacyNames.Folder));
        LegacyNames.TryDeleteFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LegacyNames.Folder));

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show($"Unerwarteter Fehler:\n\n{args.Exception.Message}", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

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
                if (!SessionLock.TryAcquire(settings.DataDirectory, out _sessionLock, out var holder))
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
            catch (Exception ex) when (ex is Ferdinand.Data.NewerDatabaseVersionException or Ferdinand.Data.DatabaseMigrationException)
            {
                // kein Problem der Speicherorte – nicht auf „Speicherorte ändern“ umleiten
                _sessionLock?.Dispose();
                _sessionLock = null;
                splash.CloseNow();
                MessageBox.Show(ex.Message, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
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

        if (services.Database.JournalModeWasReset)
        {
            splash.CloseNow();
            MessageBox.Show(
                "Die Datenbank war im WAL-Modus. Auf einem Netzlaufwerk kann das die Datenbank beschädigen; " +
                "sie wurde deshalb auf den Standardmodus (DELETE) zurückgestellt.",
                AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        if (services.AdminLock.ApplyResetFile(settings.DataDirectory) is { } resetMessage)
        {
            splash.CloseNow();
            MessageBox.Show(resetMessage, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        var ui = new UiService();
        var window = new MainWindow { DataContext = new MainViewModel(services, ui, store), Title = AppInfo.Title };
        splash.CloseAfter(window);
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _sessionLock?.Dispose();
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
