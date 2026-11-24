namespace Ferdinand.Core.Model;

/// <summary>
/// Datei- und Ordnernamen der Ablage (&lt;Firma&gt;\&lt;Jahr&gt;\&lt;Rechnungsnr&gt;.pdf). Einzige Umsetzung der Namensbildung –
/// wird vom Ablauf (Ablagepfad) und von den Stammdaten (eindeutiges Kürzel) verwendet.
/// </summary>
public static class ArchiveNames
{
    /// <summary>Höchstlänge eines Namensteils (Ordner bzw. Dateiname ohne Endung).</summary>
    public const int MaxSegmentLength = 60;

    /// <summary>Unter Windows reservierte Gerätenamen – auch mit Endung („NUL.pdf“) nicht als Datei verwendbar.</summary>
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>
    /// Macht aus einem Text einen sicheren Namensteil: ungültige Zeichen → „_“, höchstens
    /// <see cref="MaxSegmentLength"/> Zeichen, ohne Punkt/Leerzeichen am Ende; reservierte Gerätenamen
    /// (<c>CON</c>, <c>NUL</c>, <c>COM1</c> … auch „nul.x“ oder „Con “) erhalten ein „_“ davor.
    /// </summary>
    public static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        if (cleaned.Length > MaxSegmentLength)
        {
            // Ein Zeichen außerhalb der BMP (z. B. Emoji) besteht aus zwei UTF-16-Einheiten – nie mittendrin trennen
            var cut = char.IsHighSurrogate(cleaned[MaxSegmentLength - 1]) ? MaxSegmentLength - 1 : MaxSegmentLength;
            cleaned = cleaned[..cut];
        }
        cleaned = cleaned.TrimEnd('.', ' ');
        if (cleaned.Length == 0) return "_";

        // Windows wertet nur den Teil vor dem ersten Punkt (ohne Leerzeichen am Ende) als Gerätename
        var dot = cleaned.IndexOf('.');
        var stem = (dot < 0 ? cleaned : cleaned[..dot]).TrimEnd(' ');
        return ReservedNames.Contains(stem) ? "_" + cleaned : cleaned;
    }

    /// <summary>Ordnername der Absendefirma in der Ablage: Kürzel, ersatzweise Firmenname.</summary>
    public static string SenderFolder(SenderCompany sender) =>
        SafeName(string.IsNullOrWhiteSpace(sender.ShortName) ? sender.Address.Name : sender.ShortName);
}

/// <summary>Regeln für die Stammdaten der Absendefirma.</summary>
public static class SenderRules
{
    /// <summary>Höchstlänge des Kürzels (Ordnername in der Ablage, Auswahllisten).</summary>
    public const int MaxShortNameLength = 20;
}
