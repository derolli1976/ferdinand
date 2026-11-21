using System.Text.Json;

namespace ERechnung.Application;

/// <summary>Wer arbeitet gerade mit dem Datenbestand?</summary>
public sealed record SessionInfo(string User, string Machine, DateTimeOffset Since);

/// <summary>
/// Verhindert, dass zwei Sitzungen gleichzeitig mit demselben Datenordner arbeiten (Netzlaufwerk, Terminal Server).
/// <para>
/// Die Sperrdatei wird exklusiv offen gehalten. Endet der Prozess – auch durch Absturz –, gibt das Betriebssystem
/// die Sperre automatisch frei; es bleibt keine „hängende“ Sperre zurück. Eine zweite Datei enthält lesbar,
/// wer die Sperre hält.
/// </para>
/// </summary>
public sealed class SessionLock : IDisposable
{
    private readonly FileStream _handle;
    private readonly string _infoPath;

    private SessionLock(FileStream handle, string infoPath)
    {
        _handle = handle;
        _infoPath = infoPath;
    }

    /// <summary>Versucht die Sperre zu erhalten. Bei Erfolg <c>true</c>; sonst liefert <paramref name="holder"/> den aktuellen Inhaber (falls bekannt).</summary>
    public static bool TryAcquire(string dataDirectory, out SessionLock? sessionLock, out SessionInfo? holder)
    {
        Directory.CreateDirectory(dataDirectory);
        var lockPath = Path.Combine(dataDirectory, "erechnung.lock");
        var infoPath = Path.Combine(dataDirectory, "erechnung.lock.info");
        try
        {
            var handle = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var info = new SessionInfo(Environment.UserName, Environment.MachineName, DateTimeOffset.Now);
            File.WriteAllText(infoPath, JsonSerializer.Serialize(info));
            sessionLock = new SessionLock(handle, infoPath);
            holder = null;
            return true;
        }
        catch (IOException)
        {
            sessionLock = null;
            holder = ReadInfo(infoPath);
            return false;
        }
    }

    private static SessionInfo? ReadInfo(string infoPath)
    {
        try { return JsonSerializer.Deserialize<SessionInfo>(File.ReadAllText(infoPath)); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose()
    {
        try { File.Delete(_infoPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        _handle.Dispose();
    }
}
