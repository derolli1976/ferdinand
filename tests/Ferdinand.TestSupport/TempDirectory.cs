using Microsoft.Data.Sqlite;

namespace Ferdinand.TestSupport;

/// <summary>
/// Eindeutiger temporärer Ordner je Test. Wird erst bei Bedarf angelegt (<see cref="Create"/>) und beim Aufräumen samt
/// Inhalt gelöscht – auch schreibgeschützte Dateien (finalisierte Rechnungen in der Ablage) und Dateien, die der
/// SQLite-Verbindungspool noch offen hält.
/// </summary>
public sealed class TempDirectory : IDisposable
{
    public TempDirectory(string group = "ferdinand-tests") =>
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), group, Guid.NewGuid().ToString("N"));

    public string Path { get; }

    /// <summary>Pfad unterhalb des Ordners (ohne ihn anzulegen).</summary>
    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    /// <summary>Legt den Ordner (bzw. einen Unterordner) an und liefert seinen Pfad.</summary>
    public string Create(params string[] parts) => Directory.CreateDirectory(Combine(parts)).FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (!Directory.Exists(Path)) return;
        foreach (var file in Directory.GetFiles(Path, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        try { Directory.Delete(Path, true); } catch (IOException) { }
    }
}
