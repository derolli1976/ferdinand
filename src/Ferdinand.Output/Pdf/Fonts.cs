using PdfSharp.Fonts;

namespace Ferdinand.Output.Pdf;

/// <summary>
/// Liefert Windows-Schriften an PDFsharp. Schriften werden eingebettet (Pflicht für PDF/A).
/// Unbekannte Familien fallen auf Arial zurück.
/// </summary>
public sealed class WindowsFontResolver : IFontResolver
{
    private static readonly string FontDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

    // Familie → (normal, fett, kursiv, fett-kursiv)
    private static readonly Dictionary<string, string[]> Families = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Arial"] = ["arial", "arialbd", "ariali", "arialbi"],
        ["Calibri"] = ["calibri", "calibrib", "calibrii", "calibriz"],
        ["Segoe UI"] = ["segoeui", "segoeuib", "segoeuii", "segoeuiz"],
        ["Georgia"] = ["georgia", "georgiab", "georgiai", "georgiaz"],
        ["Verdana"] = ["verdana", "verdanab", "verdanai", "verdanaz"],
        ["Tahoma"] = ["tahoma", "tahomabd", "tahoma", "tahomabd"],
    };

    public static IReadOnlyCollection<string> SupportedFamilies => Families.Keys;

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
    {
        var files = Families.TryGetValue(familyName, out var f) && File.Exists(Path.Combine(FontDir, f[0] + ".ttf"))
            ? f : Families["Arial"];
        var index = (bold ? 1 : 0) + (italic ? 2 : 0);
        return new FontResolverInfo(files[index]);
    }

    public byte[]? GetFont(string faceName)
    {
        var path = Path.Combine(FontDir, faceName + ".ttf");
        if (!File.Exists(path))
            throw new FileNotFoundException($"Schriftdatei nicht gefunden: {path}");
        return File.ReadAllBytes(path);
    }
}

internal static class FontSetup
{
    private static readonly Lock Gate = new();
    private static bool _done;

    /// <summary>Registriert den Resolver einmalig pro Prozess.</summary>
    public static void Ensure()
    {
        lock (Gate)
        {
            if (_done) return;
            GlobalFontSettings.FontResolver ??= new WindowsFontResolver();
            _done = true;
        }
    }
}
