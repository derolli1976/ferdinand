using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ERechnung.Data;

namespace ERechnung.Application;

/// <summary>
/// Sperre für Firmenstammdaten, Briefbogen und Layout per Admin-PIN. Die PIN liegt nur als PBKDF2-Hash in der
/// Datenbank (gilt für alle Benutzer); ohne PIN ist nichts gesperrt. Eine Entsperrung gilt bis zum Programmende.
/// <para>
/// Kein Schutz gegen Benutzer, die die Datenbankdatei direkt bearbeiten (Schreibrechte auf dem Netzlaufwerk) –
/// nur gegen versehentliche oder beiläufige Änderungen.
/// </para>
/// </summary>
public sealed class AdminLock(SettingsRepository settings)
{
    public const string SettingKey = "admin_pin";
    public const int MinLength = 4;
    public const int MaxLength = 64;

    /// <summary>Notfall-Freigabe: Datei im Datenordner entfernt die PIN beim nächsten Start (auch mit Endung .txt).</summary>
    public static readonly string[] ResetFileNames = ["pin-reset", "pin-reset.txt"];

    private const string Scheme = "pbkdf2-sha256";
    private const int Iterations = 310_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    private bool _verified;

    /// <summary>Eine Admin-PIN ist festgelegt.</summary>
    public bool IsPinSet => settings.Get(SettingKey) is not null;

    /// <summary>Änderungen sind erlaubt: keine PIN festgelegt oder in dieser Sitzung entsperrt.</summary>
    public bool IsUnlocked => _verified || !IsPinSet;

    /// <summary>Prüft die PIN; bei Erfolg ist die Sitzung entsperrt.</summary>
    public bool TryUnlock(string? pin)
    {
        if (!IsPinSet) return true;
        if (!Verify(pin)) return false;
        _verified = true;
        return true;
    }

    /// <summary>Prüft die PIN gegen den gespeicherten Hash (ohne die Sitzung zu entsperren).</summary>
    public bool Verify(string? pin)
    {
        var stored = settings.Get(SettingKey);
        return stored is not null && pin is not null && Matches(stored, pin);
    }

    /// <summary>Fehlermeldung zu einer neuen PIN oder <c>null</c>, wenn sie zulässig ist.</summary>
    public static string? Problem(string? pin) =>
        string.IsNullOrEmpty(pin) || pin.Length < MinLength ? $"Die PIN muss mindestens {MinLength} Zeichen haben."
        : pin.Length > MaxLength ? $"Die PIN darf höchstens {MaxLength} Zeichen haben."
        : null;

    /// <summary>Legt die PIN fest (bzw. ändert sie); die Sitzung bleibt entsperrt.</summary>
    /// <exception cref="ArgumentException">Die PIN ist unzulässig (<see cref="Problem"/>).</exception>
    public void SetPin(string pin)
    {
        if (Problem(pin) is { } problem) throw new ArgumentException(problem, nameof(pin));
        settings.Set(SettingKey, Hash(pin));
        _verified = true;
    }

    /// <summary>Entfernt die PIN – danach ist nichts mehr gesperrt.</summary>
    public void RemovePin()
    {
        settings.Set(SettingKey, null);
        _verified = false;
    }

    /// <summary>
    /// Notfall-Freigabe: Liegt im Datenordner eine Datei <c>pin-reset</c> (oder <c>pin-reset.txt</c>), wird die PIN
    /// entfernt und die Datei gelöscht.
    /// </summary>
    /// <returns><c>null</c>, wenn keine Datei vorhanden war; sonst die Meldung für die Oberfläche.</returns>
    public string? ApplyResetFile(string dataDirectory)
    {
        var files = ResetFileNames.Select(n => Path.Combine(dataDirectory, n)).Where(File.Exists).ToList();
        if (files.Count == 0) return null;

        var hadPin = IsPinSet;
        RemovePin();
        var notDeleted = new List<string>();
        foreach (var file in files)
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { notDeleted.Add(file); }
        }

        var message = hadPin
            ? "Die Admin-PIN wurde über die Datei „pin-reset“ im Datenordner entfernt. Firmenstammdaten und Layout sind nicht mehr gesperrt – bitte unter „Stammdaten → Admin-PIN…“ eine neue PIN festlegen."
            : "Im Datenordner lag eine Datei „pin-reset“, es war aber keine Admin-PIN festgelegt.";
        if (notDeleted.Count > 0)
            message += "\n\nDie Datei konnte nicht gelöscht werden – bitte von Hand entfernen, sonst wird bei jedem Start eine neue PIN wieder entfernt:\n" +
                       string.Join("\n", notDeleted);
        return message;
    }

    // ------------------------------------------------------------------ Hash

    private static string Hash(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
        return string.Join('$', Scheme, Iterations.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    private static bool Matches(string stored, string pin)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations) || iterations is < 1 or > 10_000_000)
            return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            if (expected.Length == 0) return false;
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }
}
