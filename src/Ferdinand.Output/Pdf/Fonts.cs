using Ferdinand.Output.Layout;
using PdfSharp.Fonts;

namespace Ferdinand.Output.Pdf;

/// <summary>
/// Liefert Windows-Schriften an PDFsharp. Schriften werden eingebettet (Pflicht für PDF/A).
/// Fehlt ein Schnitt (Tahoma hat keine Kursive), wird er aus dem normalen bzw. fetten Schnitt simuliert; fehlt die
/// Familie oder ist sie unbekannt, wird auf Arial und danach auf eine andere vorhandene Familie ausgewichen.
/// </summary>
public sealed class WindowsFontResolver : IFontResolver
{
    private readonly string _fontDir;

    public WindowsFontResolver() : this(Environment.GetFolderPath(Environment.SpecialFolder.Fonts)) { }

    /// <summary>Für Tests: anderer Schriftenordner.</summary>
    internal WindowsFontResolver(string fontDir) => _fontDir = fontDir;

    private const string Fallback = LayoutConfig.DefaultFontFamily;

    // Familie → (normal, fett, kursiv, fett-kursiv); null = Schnitt gibt es nicht (wird simuliert)
    private static readonly Dictionary<string, string?[]> Families = new(StringComparer.OrdinalIgnoreCase)
    {
        [Fallback] = ["arial", "arialbd", "ariali", "arialbi"],
        ["Calibri"] = ["calibri", "calibrib", "calibrii", "calibriz"],
        ["Segoe UI"] = ["segoeui", "segoeuib", "segoeuii", "segoeuiz"],
        ["Georgia"] = ["georgia", "georgiab", "georgiai", "georgiaz"],
        ["Verdana"] = ["verdana", "verdanab", "verdanai", "verdanaz"],
        ["Tahoma"] = ["tahoma", "tahomabd", null, null],
    };

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
    {
        // gewünschte Familie, dann Arial, dann jede andere unterstützte (z. B. wenn Arial im Schriftenordner fehlt)
        var candidates = new[] { familyName, Fallback }.Concat(Families.Keys).Where(Families.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var family in candidates)
        {
            var faces = Families[family];
            if (Present(faces[(bold ? 1 : 0) + (italic ? 2 : 0)]) is { } exact) return new FontResolverInfo(exact);
            // Schnitt fehlt: Kursive (und ggf. Fettung) von PDFsharp simulieren lassen
            if (bold && Present(faces[1]) is { } boldFace) return new FontResolverInfo(boldFace, false, italic);
            if (Present(faces[0]) is { } regular) return new FontResolverInfo(regular, bold, italic);
        }
        throw new FileNotFoundException(
            $"Keine passende Schrift gefunden: Im Schriftenordner {_fontDir} fehlen alle unterstützten Schriften ({string.Join(", ", Families.Keys)}).");
    }

    /// <summary>
    /// Familie, die statt <paramref name="familyName"/> verwendet wird (Schrift fehlt auf diesem Rechner oder wird nicht
    /// unterstützt), oder <c>null</c>, wenn die gewünschte vorhanden ist.
    /// </summary>
    public string? SubstituteFor(string familyName)
    {
        if (Families.TryGetValue(familyName, out var faces) && Present(faces[0]) is not null) return null;
        return new[] { Fallback }.Concat(Families.Keys).FirstOrDefault(f => Present(Families[f][0]) is not null);
    }

    private string? Present(string? face) => face is not null && File.Exists(PathOf(face)) ? face : null;

    private string PathOf(string face) => Path.Combine(_fontDir, face + ".ttf");

    public byte[]? GetFont(string faceName)
    {
        var path = PathOf(faceName);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Schriftdatei nicht gefunden: {path}", path);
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
