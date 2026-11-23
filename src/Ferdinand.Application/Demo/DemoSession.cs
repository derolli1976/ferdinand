namespace Ferdinand.Application.Demo;

/// <summary>
/// Eine Demo-Sitzung (<c>Ferdinand.exe --demo</c>, Plan Abschnitt 25): frischer Datenordner
/// <c>%TEMP%\Ferdinand\Demo-&lt;zufällig&gt;</c> mit den Demodaten (<see cref="DemoSeeder"/>). Echte Einstellungen, echter
/// Datenordner und deren Sitzungssperre bleiben unberührt. <see cref="Dispose"/> löscht den Ordner; Reste abgestürzter
/// Sitzungen räumt der nächste Start weg (<see cref="CleanupStale"/>).
/// </summary>
public sealed class DemoSession : IDisposable
{
    /// <summary>Präfix der Demo-Ordner unterhalb von <see cref="DefaultRoot"/>.</summary>
    public const string FolderPrefix = "Demo-";

    /// <summary>Standardort: <c>%TEMP%\Ferdinand</c>.</summary>
    public static string DefaultRoot => Path.Combine(Path.GetTempPath(), "Ferdinand");

    private SessionLock? _lock;

    private DemoSession(string directory, SessionLock sessionLock, DemoSeeder.Result data)
    {
        Directory = directory;
        _lock = sessionLock;
        Data = data;
        Settings = new AppSettings { DataDirectory = directory, IsDemo = true };
    }

    /// <summary>Datenordner dieser Sitzung (Datenbank und Ablage).</summary>
    public string Directory { get; }
    public AppSettings Settings { get; }
    public DemoSeeder.Result Data { get; }

    /// <summary>Räumt alte Demo-Ordner weg, legt einen neuen an, sperrt und befüllt ihn.</summary>
    /// <param name="root">Übergeordneter Ordner (Tests); Standard <see cref="DefaultRoot"/>.</param>
    public static DemoSession Start(DateOnly today, string? root = null)
    {
        root ??= DefaultRoot;
        CleanupStale(root);
        var directory = Path.Combine(root, FolderPrefix + Guid.NewGuid().ToString("N")[..12]);
        if (!SessionLock.TryAcquire(directory, out var sessionLock, out _) || sessionLock is null)
            throw new IOException($"Der Demo-Ordner {directory} ist belegt.");
        try
        {
            var settings = new AppSettings { DataDirectory = directory, IsDemo = true };
            var data = DemoSeeder.Seed(settings, today);
            return new DemoSession(directory, sessionLock, data);
        }
        catch
        {
            sessionLock.Dispose();
            TryDelete(directory);
            throw;
        }
    }

    /// <summary>
    /// Löscht Demo-Ordner, deren Sitzung nicht mehr läuft (Sperrdatei nicht geöffnet). Ordner einer laufenden
    /// Demo – z. B. in einer zweiten Sitzung desselben Benutzers – bleiben stehen. Fehler werden ignoriert.
    /// </summary>
    public static void CleanupStale(string? root = null)
    {
        root ??= DefaultRoot;
        if (!System.IO.Directory.Exists(root)) return;
        foreach (var dir in System.IO.Directory.EnumerateDirectories(root, FolderPrefix + "*"))
        {
            try
            {
                if (!SessionLock.TryAcquire(dir, out var probe, out _) || probe is null) continue; // läuft noch
                probe.Dispose();
                TryDelete(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Gibt die Sperre frei und löscht den Demo-Ordner (auch schreibgeschützte Ablagedateien).</summary>
    public void Dispose()
    {
        _lock?.Dispose();
        _lock = null;
        TryDelete(Directory);
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (!System.IO.Directory.Exists(directory)) return;
            // Die Ablage legt finalisierte Rechnungen schreibgeschützt ab
            foreach (var file in System.IO.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            System.IO.Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
