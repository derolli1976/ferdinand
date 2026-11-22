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

    /// <summary>
    /// Versucht die Sperre zu erhalten. Bei Erfolg <c>true</c>; ist sie von einer anderen Sitzung belegt, <c>false</c>
    /// und <paramref name="holder"/> liefert den aktuellen Inhaber (falls bekannt).
    /// <para>
    /// Nur eine Freigabeverletzung (Datei von anderer Sitzung geöffnet) gilt als „belegt“. Andere Fehler (Netzlaufwerk
    /// nicht erreichbar, keine Rechte) werden als <see cref="IOException"/> bzw. <see cref="UnauthorizedAccessException"/>
    /// weitergereicht und dürfen nicht als „belegt“ gemeldet werden.
    /// </para>
    /// </summary>
    public static bool TryAcquire(string dataDirectory, out SessionLock? sessionLock, out SessionInfo? holder)
    {
        Directory.CreateDirectory(dataDirectory);
        var lockPath = Path.Combine(dataDirectory, "erechnung.lock");
        var infoPath = Path.Combine(dataDirectory, "erechnung.lock.info");
        FileStream handle;
        try
        {
            handle = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            sessionLock = null;
            holder = ReadInfo(infoPath);
            return false;
        }

        // Die Info-Datei dient nur der Anzeige: Ein Fehler hier darf die Sperre weder verhindern noch das Handle offen lassen
        try
        {
            var info = new SessionInfo(Environment.UserName, Environment.MachineName, DateTimeOffset.Now);
            File.WriteAllText(infoPath, JsonSerializer.Serialize(info));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        sessionLock = new SessionLock(handle, infoPath);
        holder = null;
        return true;
    }

    /// <summary>ERROR_SHARING_VIOLATION (32) bzw. ERROR_LOCK_VIOLATION (33).</summary>
    internal static bool IsSharingViolation(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33;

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
