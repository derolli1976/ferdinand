using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Application;
using Ferdinand.Data;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Dialog „Datenbank und Speicherorte“: SQLite (Datenordner) oder SQL Server (Server, Datenbank, Verschlüsselung,
/// Verbindungstest) und die Ablage. Beim Übernehmen wird die SQL-Server-Verbindung geprüft; schlägt das fehl, kann
/// trotzdem gespeichert werden (die IT richtet die Datenbank evtl. erst später ein). Wirksam nach einem Neustart.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    /// <summary>Zeitlimit des Verbindungsaufbaus beim Test – kurz, damit der Dialog nicht lange hängt.</summary>
    public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(10);

    private readonly AppSettings _original;
    private readonly IUiService _ui;
    private readonly Func<string, ConnectionCheck> _check;
    /// <summary>Zerlegte Verbindung beim Öffnen; unverändert → die ursprüngliche Zeichenfolge bleibt byte-gleich.</summary>
    private readonly SqlServerConnection? _originalConnection;

    public SettingsViewModel(AppSettings current, IUiService ui, Func<string, ConnectionCheck>? check = null)
    {
        _original = current;
        _ui = ui;
        _check = check ?? (cs => SqlServerErrors.Check(cs, CheckTimeout));
        Result = current;

        _isSqlServer = current.DatabaseKind == DatabaseKind.SqlServer;
        _dataDirectory = current.DataDirectory;
        _archiveDirectory = current.ArchiveDirectory ?? "";
        _originalConnection = SqlServerConnection.Parse(current.SqlServerConnectionString, out var representable);
        _server = _originalConnection?.Server ?? "";
        _databaseName = _originalConnection?.Database ?? "";
        _encryption = EncryptionOptions.First(o => o.Value == (_originalConnection?.Encryption ?? SqlServerEncryption.Unverified));
        if (!string.IsNullOrWhiteSpace(current.SqlServerConnectionString))
        {
            ConnectionHint = _originalConnection is null
                ? "Die gespeicherte Verbindungszeichenfolge ist ungültig. Bitte Server und Datenbank neu angeben."
                : representable ? ""
                : "Die gespeicherte Verbindung enthält weitere Angaben (z. B. aus einer Vorgabedatei). Sie bleiben erhalten; " +
                  "solange Server, Datenbank und Verschlüsselung unverändert sind, wird die Verbindung nicht verändert.";
        }
    }

    public IReadOnlyList<Option<SqlServerEncryption>> EncryptionOptions { get; } =
        Enum.GetValues<SqlServerEncryption>().Select(e => new Option<SqlServerEncryption>(e, SqlServerConnection.Describe(e))).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSqlite), nameof(ArchiveLabel))]
    private bool _isSqlServer;

    public bool IsSqlite
    {
        get => !IsSqlServer;
        set => IsSqlServer = !value;
    }

    [ObservableProperty] private string _dataDirectory;
    [ObservableProperty] private string _archiveDirectory;
    [ObservableProperty] private string _server;
    [ObservableProperty] private string _databaseName;
    [ObservableProperty] private Option<SqlServerEncryption> _encryption;

    /// <summary>Hinweis zu einer gespeicherten Verbindung, die die Felder nicht vollständig abbilden; sonst leer.</summary>
    public string ConnectionHint { get; } = "";

    [ObservableProperty] private string _errorText = "";

    /// <summary>Verbindungstest oder Prüfung beim Übernehmen läuft (Wartezeiger, Schaltflächen gesperrt).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestConnectionCommand))]
    private bool _isBusy;

    public string ArchiveLabel => IsSqlServer
        ? "Ablage der Rechnungsdateien (für alle Benutzer derselbe Ordner; leer bei PDF-Ablage „nur Datenbank“)"
        : "Ablage der Rechnungen (leer = Unterordner „Ablage“ im Datenordner)";

    /// <summary>Ergebnis nach erfolgreichem <see cref="AcceptAsync"/>; sonst die bisherigen Einstellungen.</summary>
    public AppSettings Result { get; private set; }

    /// <summary>Prüft, ob ein Ordner beschreibbar ist (Tests ersetzen das); <c>null</c> = in Ordnung, sonst die Ursache.</summary>
    public Func<string, string?> FolderProblem { get; init; } = DefaultFolderProblem;

    private bool CanTest() => !IsBusy;

    /// <summary>Verbindungstest mit den eingetragenen Angaben.</summary>
    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task TestConnection()
    {
        if (ConnectionProblem() is { } problem) { ErrorText = problem; return; }
        ErrorText = "";
        var result = await RunCheck(BuildConnectionString());
        if (result.Success) _ui.Info(result.Message);
        else _ui.Error("Der Verbindungstest ist fehlgeschlagen:\n\n" + result.Message);
    }

    /// <summary>
    /// Prüft die Eingaben; <c>true</c>, wenn <see cref="Result"/> übernommen werden soll. Fragt bei einem Wechsel der
    /// Datenbankart und bei fehlgeschlagenem Verbindungstest nach.
    /// </summary>
    public async Task<bool> AcceptAsync()
    {
        if (IsBusy) return false;
        ErrorText = "";
        var archive = ArchiveDirectory.Trim();
        var data = DataDirectory.Trim();
        AppSettings result;
        if (IsSqlServer)
        {
            if (ConnectionProblem() is { } problem) { ErrorText = problem; return false; }
            // Ablage optional (PDF-Ablage „nur Datenbank“); leer heißt hier wirklich keine – nicht „unter dem Datenordner“
            if (archive.Length > 0 && FolderProblem(archive) is { } folder) { ErrorText = $"Ordner „{archive}“ ist nicht beschreibbar: {folder}"; return false; }
            // Datenordner bleibt gespeichert (für einen späteren Wechsel zurück), wirkt bei SQL Server aber nicht
            result = _original with
            {
                DatabaseKind = DatabaseKind.SqlServer, SqlServerConnectionString = BuildConnectionString(),
                ArchiveDirectory = archive.Length == 0 ? null : archive,
            };
        }
        else
        {
            if (data.Length == 0) { ErrorText = "Bitte einen Datenordner angeben."; return false; }
            foreach (var dir in new[] { data, archive }.Where(d => d.Length > 0))
            {
                if (FolderProblem(dir) is { } folder) { ErrorText = $"Ordner „{dir}“ ist nicht beschreibbar: {folder}"; return false; }
            }
            result = _original with
            {
                DatabaseKind = DatabaseKind.Sqlite, DataDirectory = data, ArchiveDirectory = archive.Length == 0 ? null : archive,
            };
        }

        if (_original.IsConfigured && result.DatabaseKind != _original.DatabaseKind && !_ui.Confirm(SwitchWarning(result.DatabaseKind)))
            return false;

        if (IsSqlServer)
        {
            var check = await RunCheck(result.SqlServerConnectionString!);
            if (!check.Success && !_ui.Confirm($"Der Verbindungstest ist fehlgeschlagen:\n\n{check.Message}\n\nTrotzdem speichern?"))
                return false;
        }
        Result = result;
        return true;
    }

    private static string SwitchWarning(DatabaseKind target) => target == DatabaseKind.SqlServer
        ? "Sie wechseln von der SQLite-Datenbank im Datenordner zu SQL Server.\n\nDie bisherigen Rechnungen, Firmen und " +
          "Empfänger werden nicht übernommen – nach dem Neustart arbeitet Ferdinand mit dem Bestand in SQL Server (bei " +
          "einer neu eingerichteten Datenbank: leer). Die SQLite-Datenbank bleibt unverändert im Datenordner.\n\nWechseln?"
        : "Sie wechseln von SQL Server zur SQLite-Datenbank im Datenordner (Einzelplatz).\n\nDie Daten in SQL Server werden " +
          "nicht übernommen – nach dem Neustart arbeitet Ferdinand mit dem Bestand im Datenordner. Die Daten in SQL Server " +
          "bleiben unverändert.\n\nWechseln?";

    private string? ConnectionProblem() =>
        string.IsNullOrWhiteSpace(Server) ? "Bitte den Server angeben (z. B. sql01 oder sql01\\SQLEXPRESS)."
        : string.IsNullOrWhiteSpace(DatabaseName) ? "Bitte die Datenbank angeben."
        : null;

    /// <summary>
    /// Verbindungszeichenfolge aus den Feldern. Sind sie unverändert, bleibt die gespeicherte Zeichenfolge byte-gleich
    /// (auch mit Angaben, die die Felder nicht abbilden); sonst bleiben deren übrige Angaben erhalten.
    /// </summary>
    private string BuildConnectionString()
    {
        var fields = new SqlServerConnection(Server.Trim(), DatabaseName.Trim(), Encryption.Value);
        return fields == _originalConnection
            ? _original.SqlServerConnectionString!
            : fields.ToConnectionString(_originalConnection is null ? null : _original.SqlServerConnectionString);
    }

    private async Task<ConnectionCheck> RunCheck(string connectionString)
    {
        IsBusy = true;
        try
        {
            return await Task.Run(() => _check(connectionString));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string? DefaultFolderProblem(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".schreibtest-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return ex.Message;
        }
    }
}
