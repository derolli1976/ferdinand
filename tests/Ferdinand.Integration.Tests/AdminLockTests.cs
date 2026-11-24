using Ferdinand.Application;
using Ferdinand.Data;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Integration.Tests;

/// <summary>Admin-PIN: Hash in der Datenbank, Entsperrung pro Sitzung, Notfall-Freigabe per Datei.</summary>
public sealed class AdminLockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-it", Guid.NewGuid().ToString("N"));
    private readonly SqliteDatabase _db;

    public AdminLockTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new SqliteDatabase(Path.Combine(_dir, "ferdinand.db"));
        _db.EnsureCreated();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private AdminLock NewSession() => new(new SettingsRepository(_db));

    [Fact]
    public void WithoutPin_EverythingIsUnlocked()
    {
        var session = NewSession();
        Assert.False(session.IsPinSet);
        Assert.True(session.IsUnlocked);
        Assert.True(session.TryUnlock("egal"));
    }

    [Fact]
    public void Pin_LocksOtherSessions_UntilCorrectPinIsEntered()
    {
        NewSession().SetPin("4711");

        var other = NewSession();   // z. B. ein anderer Benutzer oder der nächste Start
        Assert.True(other.IsPinSet);
        Assert.False(other.IsUnlocked);
        Assert.False(other.TryUnlock("4712"));
        Assert.False(other.TryUnlock(null));
        Assert.False(other.IsUnlocked);
        Assert.True(other.TryUnlock("4711"));
        Assert.True(other.IsUnlocked);

        Assert.False(NewSession().IsUnlocked); // Entsperrung gilt nur für diese Sitzung
    }

    [Fact]
    public void PinIsStoredOnlyAsSaltedHash()
    {
        NewSession().SetPin("4711");
        var first = new SettingsRepository(_db).Get(AdminLock.SettingKey)!;
        Assert.StartsWith("pbkdf2-sha256$", first);
        Assert.DoesNotContain("4711", first);

        NewSession().SetPin("4711");
        Assert.NotEqual(first, new SettingsRepository(_db).Get(AdminLock.SettingKey)); // anderes Salz
    }

    [Fact]
    public void DamagedHash_NeverUnlocks()
    {
        new SettingsRepository(_db).Set(AdminLock.SettingKey, "pbkdf2-sha256$abc$$");
        Assert.False(NewSession().TryUnlock("4711"));
        new SettingsRepository(_db).Set(AdminLock.SettingKey, "irgendwas");
        Assert.False(NewSession().TryUnlock("irgendwas"));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("123", false)]
    [InlineData("1234", true)]
    [InlineData("geheim!", true)]
    public void Problem_RequiresMinimumLength(string pin, bool ok)
    {
        Assert.Equal(ok, AdminLock.Problem(pin) is null);
        if (!ok) Assert.Throws<ArgumentException>(() => NewSession().SetPin(pin));
    }

    [Fact]
    public void RemovePin_UnlocksForEveryone()
    {
        var session = NewSession();
        session.SetPin("4711");
        session.RemovePin();
        Assert.False(NewSession().IsPinSet);
        Assert.True(NewSession().IsUnlocked);
    }

    [Theory]
    [InlineData("pin-reset")]
    [InlineData("pin-reset.txt")]
    public void ResetFile_RemovesPin_AndIsDeleted(string fileName)
    {
        NewSession().SetPin("4711");
        var file = Path.Combine(_dir, fileName);
        File.WriteAllText(file, "");

        var message = NewSession().ApplyResetFile(_dir);

        Assert.Contains("entfernt", message);
        Assert.False(File.Exists(file));
        Assert.False(NewSession().IsPinSet);
        Assert.Null(NewSession().ApplyResetFile(_dir)); // keine Datei mehr → nichts zu tun
    }

    [Fact]
    public void ResetFile_WithoutPin_IsReportedAndDeleted()
    {
        var file = Path.Combine(_dir, "pin-reset");
        File.WriteAllText(file, "");
        Assert.Contains("keine Admin-PIN", NewSession().ApplyResetFile(_dir));
        Assert.False(File.Exists(file));
    }
}
