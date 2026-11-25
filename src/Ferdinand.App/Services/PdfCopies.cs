using Ferdinand.Core.Model;

namespace Ferdinand.App.Services;

/// <summary>
/// Temporäre, schreibgeschützte Kopien von Rechnungs-PDFs aus der Datenbank (Öffnen, Versand per Explorer) in
/// <c>%TEMP%\Ferdinand\Kopien\&lt;zufällig&gt;\&lt;Rechnungsnr&gt;.pdf</c> – je Kopie ein eigener Ordner, damit der Dateiname
/// der Rechnungsnummer entspricht (Anhang in Outlook). Beim Start werden Kopien älter als 12 h entfernt.
/// </summary>
public static class PdfCopies
{
    public static string Folder => Path.Combine(PreviewFiles.Folder, "Kopien");

    /// <summary>Schreibt <paramref name="pdf"/> als schreibgeschützte Kopie und liefert ihren Pfad.</summary>
    /// <param name="number">Rechnungsnummer (Dateiname, über <see cref="ArchiveNames.SafeName"/> bereinigt).</param>
    public static string Write(byte[] pdf, string? number, string? folder = null)
    {
        var dir = Path.Combine(folder ?? Folder, Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(dir);
        var name = string.IsNullOrWhiteSpace(number) ? "Rechnung" : ArchiveNames.SafeName(number);
        var path = Path.Combine(dir, name + ".pdf");
        File.WriteAllBytes(path, pdf);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        return path;
    }

    /// <summary>Entfernt Kopien, die älter als <paramref name="maxAge"/> sind; Fehler (Datei geöffnet) werden ignoriert.</summary>
    public static int DeleteOld(TimeSpan maxAge, DateTime? nowUtc = null, string? folder = null)
    {
        folder ??= Folder;
        var limit = (nowUtc ?? DateTime.UtcNow) - maxAge;
        var deleted = 0;
        try
        {
            if (!Directory.Exists(folder)) return 0;
            foreach (var dir in Directory.EnumerateDirectories(folder))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(dir) >= limit) continue;
                    foreach (var file in Directory.EnumerateFiles(dir)) File.SetAttributes(file, FileAttributes.Normal);
                    Directory.Delete(dir, recursive: true);
                    deleted++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return deleted;
    }
}
