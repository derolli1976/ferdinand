using Ferdinand.Application;

namespace Ferdinand.Integration.Tests;

/// <summary>Phase 5b (B4): Sitzungssperre – nur „belegt“, wenn wirklich eine andere Sitzung die Sperre hält.</summary>
public sealed class SessionLockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-it", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void SecondSession_IsReportedAsLocked_WithHolder_AndCanAcquireAfterRelease()
    {
        Assert.True(SessionLock.TryAcquire(_dir, out var first, out _));
        Assert.False(SessionLock.TryAcquire(_dir, out var second, out var holder));
        Assert.Null(second);
        Assert.Equal(Environment.UserName, holder?.User);

        first!.Dispose();
        Assert.True(SessionLock.TryAcquire(_dir, out var third, out _));
        third!.Dispose();
    }

    [Fact]
    public void InfoFileNotWritable_LockIsStillAcquired_AndHeld()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "ferdinand.lock.info")); // Info-Datei kann nicht geschrieben werden

        Assert.True(SessionLock.TryAcquire(_dir, out var sessionLock, out _));
        Assert.False(SessionLock.TryAcquire(_dir, out _, out var holder)); // Sperre wird gehalten, nicht verloren
        Assert.Null(holder);
        sessionLock!.Dispose();
        Assert.True(SessionLock.TryAcquire(_dir, out var again, out _)); // Handle wurde freigegeben
        again!.Dispose();
    }

    [Fact]
    public void OtherIoError_IsNotReportedAsLocked()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "ferdinand.lock")); // keine Freigabeverletzung, sondern Zugriffsfehler

        var ex = Record.Exception(() => SessionLock.TryAcquire(_dir, out _, out _));
        Assert.True(ex is IOException or UnauthorizedAccessException, ex?.GetType().Name ?? "keine Ausnahme");
    }
}
