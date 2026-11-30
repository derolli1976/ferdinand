namespace Ferdinand.App.Services;

/// <summary>
/// Temporäre Vorschau-PDFs (enthalten Kundendaten) in <c>%TEMP%\Ferdinand</c>: anlegen, erkennen, aufräumen.
/// </summary>
public static class PreviewFiles
{
    public const string Prefix = "vorschau-";
    public const string Pattern = Prefix + "*.pdf";

    /// <summary>Höchstalter beim Aufräumen nach dem Start (extern geöffnete Vorschauen bleiben so lange liegen).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    public static string Folder => Path.Combine(Path.GetTempPath(), "Ferdinand");

    /// <summary>Neuer, eindeutiger Dateiname für eine Vorschau (Ordner wird angelegt).</summary>
    public static string NewPath()
    {
        Directory.CreateDirectory(Folder);
        return Path.Combine(Folder, $"{Prefix}{Guid.NewGuid():N}.pdf");
    }

    /// <summary>
    /// Kopiert eine Datei in den Vorschauordner (Druckkopie). Abgelegte Rechnungen sind schreibgeschützt, und
    /// <see cref="File.Copy(string, string, bool)"/> übernimmt das Attribut – die Kopie ließe sich nicht mehr löschen.
    /// </summary>
    public static void Copy(string source, string target)
    {
        File.Copy(source, target, overwrite: true);
        File.SetAttributes(target, FileAttributes.Normal);
    }

    /// <summary>
    /// Löscht eine temporäre Datei (Vorschau, Druckkopie). Reines Aufräumen: Ist die Datei noch geöffnet oder fehlen
    /// Rechte, bleibt sie liegen und wird beim nächsten Start mit <see cref="DeleteOld"/> entfernt.
    /// </summary>
    public static void TryDelete(string? path)
    {
        if (path is null) return;
        try { Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Löscht auch schreibgeschützte Dateien (Reste von Druckkopien früherer Versionen).</summary>
    private static void Delete(string path)
    {
        if (!File.Exists(path)) return;
        var attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        File.Delete(path);
    }

    /// <summary>
    /// Löscht Vorschauen, die älter als <paramref name="maxAge"/> sind; Fehler (Datei geöffnet, keine Rechte)
    /// werden ignoriert. Liefert die Anzahl gelöschter Dateien.
    /// </summary>
    public static int DeleteOld(TimeSpan maxAge, DateTime? nowUtc = null, string? folder = null)
    {
        folder ??= Folder;
        var limit = (nowUtc ?? DateTime.UtcNow) - maxAge;
        var deleted = 0;
        try
        {
            if (!Directory.Exists(folder)) return 0;
            foreach (var file in Directory.EnumerateFiles(folder, Pattern))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) >= limit) continue;
                    Delete(file);
                    deleted++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return deleted;
    }

    /// <summary>
    /// <c>true</c>, wenn <paramref name="uri"/> eine Vorschaudatei dieses Programms ist (für die Navigationssperre
    /// der WebView2); Sprungmarken wie <c>#toolbar=0</c> sind erlaubt.
    /// </summary>
    public static bool IsPreviewUri(Uri? uri, string? folder = null)
    {
        if (uri is null || !uri.IsFile) return false;
        try
        {
            var path = Path.GetFullPath(uri.LocalPath);
            var dir = Path.GetDirectoryName(path);
            var name = Path.GetFileName(path);
            return dir is not null
                   && string.Equals(Path.TrimEndingDirectorySeparator(dir), Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder ?? Folder)), StringComparison.OrdinalIgnoreCase)
                   && name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
                   && name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
