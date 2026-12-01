using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;

namespace Ferdinand.Output.Pdf;

/// <summary>Ergebnis der Briefbogen-Prüfung.</summary>
/// <param name="Errors">Gründe, die eine PDF/A-3-Rechnung verhindern – der Briefbogen wird abgelehnt.</param>
/// <param name="Notes">Hinweise (automatisch behoben oder unkritisch).</param>
public sealed record TemplateCheckResult(IReadOnlyList<string> Errors, IReadOnlyList<string> Notes)
{
    public bool Accepted => Errors.Count == 0;
}

/// <summary>
/// Prüft einen hochgeladenen Briefbogen auf Merkmale, mit denen die Rechnung kein gültiges PDF/A-3 wird.
/// Verwendet wird nur Seite 1 (Inhalt, Ressourcen) – Dokumentteile wie JavaScript, Anhänge oder
/// Verschlüsselung werden beim Übernehmen der Seite ohnehin nicht mitkopiert.
/// <para>Die Regeln sind mit Mustang/veraPDF gegengeprüft (Integrationstests): Jede abgelehnte Eigenschaft
/// führt ohne Prüfung tatsächlich zu einer ungültigen PDF/A-Datei.</para>
/// </summary>
public static class TemplateInspector
{
    private const string Hint = "Bitte den Briefbogen als PDF/A (bzw. „PDF/X-4 mit RGB-Farben, Schriften eingebettet“) " +
                                "neu exportieren oder bei der Agentur/Druckerei anfordern.";

    public static TemplateCheckResult Inspect(byte[] pdf)
    {
        var errors = new SortedSet<string>(StringComparer.Ordinal);
        var notes = new List<string>();

        PdfDocument doc;
        try
        {
            using var ms = new MemoryStream(pdf);
            doc = PdfReader.Open(ms, PdfDocumentOpenMode.Import);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var text = ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase)
                ? "Die Datei ist kennwortgeschützt und kann nicht verwendet werden."
                : $"Die Datei kann nicht als PDF gelesen werden ({ex.Message}).";
            return new TemplateCheckResult([text], []);
        }

        try
        {
            return Analyze(doc, errors, notes);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // unerwarteter Aufbau (z. B. defekte Verweise): nicht prüfbar – ablehnen statt am Meldungsweg vorbei zu werfen
            return new TemplateCheckResult([$"Der Briefbogen kann nicht geprüft werden ({ex.Message}).", Hint], []);
        }
    }

    private static TemplateCheckResult Analyze(PdfDocument doc, SortedSet<string> errors, List<string> notes)
    {
        if (doc.PageCount == 0) return new TemplateCheckResult(["Die Datei enthält keine Seite."], []);
        if (doc.PageCount > 1) notes.Add($"Die Datei hat {doc.PageCount} Seiten – verwendet wird nur die erste.");

        var page = doc.Pages[0];
        double w = page.Width.Millimeter, h = page.Height.Millimeter;
        if (Math.Abs(w - 210) > 2 || Math.Abs(h - 297) > 2)
            notes.Add($"Die Seite ist nicht im Format A4 ({w:0} × {h:0} mm). Die Blockpositionen beziehen sich auf die linke obere Ecke.");
        if (page.Elements.GetInteger("/Rotate") % 360 != 0)
            notes.Add("Die Seite ist gedreht – bitte in der Vorschau prüfen, ob der Briefbogen richtig steht.");
        if (page.Elements.ContainsKey("/Annots"))
            notes.Add("Links/Kommentare im Briefbogen werden entfernt.");

        var visited = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        int interpolated = 0;

        // Hinweis: Die Kompression des Seiteninhalts selbst ist unkritisch – PDFsharp kodiert ihn beim Übernehmen
        // neu (mit Mustang geprüft). Grafiken und Bilder werden dagegen unverändert kopiert.
        CheckContent(PageContent(page), "der Seite", errors);
        CheckResources(page.Elements.GetDictionary("/Resources"), errors, visited, ref interpolated);

        if (interpolated > 0)
            notes.Add($"{interpolated} Bild(er) mit Glättung (/Interpolate) – wird automatisch entfernt.");
        if (errors.Count > 0) errors.Add(Hint);
        return new TemplateCheckResult(errors.ToList(), notes);
    }

    // ------------------------------------------------------------------ Ressourcen (rekursiv durch Formulare)

    private static void CheckResources(PdfDictionary? res, ISet<string> errors, HashSet<PdfObject> visited, ref int interpolated)
    {
        if (res is null || !visited.Add(res)) return;

        if (res.Elements.GetDictionary("/Font") is { } fonts)
            foreach (var key in fonts.Elements.Keys)
                if (Resolve(fonts.Elements[key]) is PdfDictionary font) CheckFont(font, errors);

        if (res.Elements.GetDictionary("/ColorSpace") is { } spaces)
            foreach (var key in spaces.Elements.Keys)
                CheckColorSpace(spaces.Elements[key], errors);

        if (res.Elements.GetDictionary("/Shading") is { } shadings)
            foreach (var key in shadings.Elements.Keys)
                if (Resolve(shadings.Elements[key]) is PdfDictionary sh) CheckColorSpace(sh.Elements["/ColorSpace"], errors);

        if (res.Elements.GetDictionary("/Pattern") is { } patterns)
            foreach (var key in patterns.Elements.Keys)
                if (Resolve(patterns.Elements[key]) is PdfDictionary pat && visited.Add(pat))
                {
                    if (pat.Elements.GetDictionary("/Shading") is { } psh) CheckColorSpace(psh.Elements["/ColorSpace"], errors);
                    if (pat.Stream is not null)
                    {
                        CheckStreamFilters([pat], "Muster", errors);
                        CheckContent(pat.Stream.UnfilteredValue, "eines Musters", errors);
                        CheckResources(pat.Elements.GetDictionary("/Resources"), errors, visited, ref interpolated);
                    }
                }

        if (res.Elements.GetDictionary("/XObject") is { } xobjects)
            foreach (var key in xobjects.Elements.Keys)
            {
                if (Resolve(xobjects.Elements[key]) is not PdfDictionary x || !visited.Add(x)) continue;
                var subtype = x.Elements.GetName("/Subtype");
                CheckStreamFilters([x], subtype == "/Image" ? "Bild" : "Grafik", errors);
                if (subtype == "/Image")
                {
                    if (x.Elements.GetBoolean("/Interpolate")) interpolated++;
                    if (!x.Elements.GetBoolean("/ImageMask")) CheckColorSpace(x.Elements["/ColorSpace"], errors);
                    if (Resolve(x.Elements["/SMask"]) is PdfDictionary smask) CheckStreamFilters([smask], "Bild", errors);
                }
                else if (subtype == "/Form")
                {
                    CheckForm(x, errors, visited, ref interpolated);
                }
            }

        // Weiche Masken (/ExtGState → /SMask) werden bewusst nicht geprüft: CMYK-Gruppen und -Farben darin sind laut
        // veraPDF unkritisch, da Masken nicht gedruckt werden (TemplateCheckTests).
    }

    /// <summary>
    /// Grafik (Form-XObject): Transparenzgruppe, Inhalt, Ressourcen. Laut veraPDF ist eine CMYK-Transparenzgruppe in einer
    /// Grafik ungültig, auf Seitenebene dagegen unkritisch (wird beim Übernehmen der Seite nicht mitkopiert).
    /// </summary>
    private static void CheckForm(PdfDictionary form, ISet<string> errors, HashSet<PdfObject> visited, ref int interpolated)
    {
        if (form.Elements.GetDictionary("/Group") is { } group) CheckColorSpace(group.Elements["/CS"], errors);
        if (form.Stream is not null) CheckContent(form.Stream.UnfilteredValue, "einer Grafik", errors);
        CheckResources(form.Elements.GetDictionary("/Resources"), errors, visited, ref interpolated);
    }

    private static void CheckFont(PdfDictionary font, ISet<string> errors)
    {
        var subtype = font.Elements.GetName("/Subtype");
        if (subtype == "/Type3") return; // Glyphen sind Teil des Dokuments
        var name = font.Elements.GetName("/BaseFont").TrimStart('/');
        var descriptorOwner = font;
        if (subtype == "/Type0" && Resolve(font.Elements["/DescendantFonts"]) is PdfArray { Elements.Count: > 0 } desc
            && Resolve(desc.Elements[0]) is PdfDictionary cid)
            descriptorOwner = cid;

        var fd = descriptorOwner.Elements.GetDictionary("/FontDescriptor");
        bool embedded = fd is not null && (fd.Elements.ContainsKey("/FontFile") || fd.Elements.ContainsKey("/FontFile2") || fd.Elements.ContainsKey("/FontFile3"));
        if (!embedded)
            errors.Add($"Schrift „{(name.Length > 0 ? name : "unbekannt")}“ ist nicht eingebettet.");
    }

    // ------------------------------------------------------------------ Farben

    private const string CmykError = "Der Briefbogen verwendet CMYK-Farben (Druckfarben). Eine Rechnung im Format PDF/A-3 " +
                                     "mit RGB-Farbprofil darf diese nicht enthalten.";

    private static void CheckColorSpace(PdfItem? item, ISet<string> errors)
    {
        switch (Resolve(item))
        {
            case PdfName n when n.Value is "/DeviceCMYK" or "/CMYK":
                errors.Add(CmykError);
                break;
            case PdfArray { Elements.Count: > 0 } a:
                var family = (Resolve(a.Elements[0]) as PdfName)?.Value;
                switch (family)
                {
                    case "/Separation" when a.Elements.Count > 2: CheckColorSpace(a.Elements[2], errors); break;
                    case "/DeviceN" when a.Elements.Count > 2: CheckColorSpace(a.Elements[2], errors); break;
                    case "/Indexed" when a.Elements.Count > 1: CheckColorSpace(a.Elements[1], errors); break;
                    case "/Pattern" when a.Elements.Count > 1: CheckColorSpace(a.Elements[1], errors); break;
                }
                break;
        }
    }

    /// <summary>
    /// Sucht im Inhaltsstrom nach Operatoren für Gerätefarben CMYK (k/K bzw. cs/CS /DeviceCMYK). Ein Inhalt, der sich
    /// nicht lesen lässt, kann nicht geprüft werden – der Briefbogen wird dann abgelehnt (Befund 9), statt ungeprüft eine
    /// eventuell ungültige PDF/A-Rechnung zu erzeugen.
    /// </summary>
    private static void CheckContent(byte[] content, string what, ISet<string> errors)
    {
        // PDFsharp läuft bei einer nicht geschlossenen Zeichenkette „(…“ endlos und bricht mit OutOfMemoryException ab
        if (HasUnterminatedString(content))
        {
            errors.Add($"Der Inhalt {what} ist beschädigt (nicht geschlossene Zeichenkette) und kann nicht geprüft werden.");
            return;
        }
        CSequence seq;
        try { seq = ContentReader.ReadContent(content); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            errors.Add($"Der Inhalt {what} kann nicht gelesen und deshalb nicht geprüft werden ({ex.Message}).");
            return;
        }
        Walk(seq);

        void Walk(CSequence s)
        {
            foreach (var obj in s)
            {
                if (obj is not COperator op) continue;
                var name = op.OpCode.Name;
                if (name is "k" or "K") errors.Add(CmykError);
                else if (name is "cs" or "CS" && op.Operands.Count > 0 && op.Operands[0] is CName { Name: "/DeviceCMYK" })
                    errors.Add(CmykError);
                else if (name == "BI" || name == "ID")
                    foreach (var operand in op.Operands)
                        if (operand is CName { Name: "/DeviceCMYK" or "/CMYK" }) errors.Add(CmykError);

                foreach (var operand in op.Operands)
                    if (operand is CSequence inner) Walk(inner);
            }
        }
    }

    /// <summary>Inhalt der Seite (ein Strom oder mehrere, wie beim Lesen durch PDFsharp aneinandergehängt).</summary>
    private static byte[] PageContent(PdfPage page)
    {
        var contents = page.Elements["/Contents"];
        IEnumerable<PdfItem?> items = Resolve(contents) is PdfArray array ? array.Elements : [contents];
        var result = new List<byte>();
        foreach (var item in items)
            if (Resolve(item) is PdfDictionary { Stream: { } stream })
            {
                result.AddRange(stream.UnfilteredValue);
                result.Add(Lf);
            }
        return [.. result];
    }

    /// <summary>
    /// Enthält der Inhaltsstrom eine nicht geschlossene Zeichenkette „(“? Klammern in Zeichenketten zählen paarweise,
    /// „\“ maskiert das nächste Zeichen; Kommentare und die Binärdaten von Inline-Bildern (ID … EI) werden übersprungen.
    /// </summary>
    internal static bool HasUnterminatedString(byte[] data)
    {
        var i = 0;
        while (i < data.Length)
        {
            var b = data[i];
            if (b == '%')
            {
                while (i < data.Length && data[i] is not (Lf or Cr)) i++;
            }
            else if (b == '(')
            {
                var depth = 1;
                i++;
                while (i < data.Length && depth > 0)
                {
                    if (data[i] == Backslash) { i += 2; continue; }
                    if (data[i] == '(') depth++;
                    else if (data[i] == ')') depth--;
                    i++;
                }
                if (depth > 0) return true;
            }
            else if (b == 'I' && i + 1 < data.Length && data[i + 1] == 'D' && (i == 0 || IsWhite(data[i - 1]))
                     && (i + 2 >= data.Length || IsWhite(data[i + 2])))
            {
                // Inline-Bild: Daten bis zum Operator EI (Leerraum davor und danach)
                i += 3;
                while (i + 1 < data.Length && !(IsWhite(data[i - 1]) && data[i] == 'E' && data[i + 1] == 'I'
                                                && (i + 2 >= data.Length || IsWhite(data[i + 2]))))
                    i++;
                i += 2;
            }
            else i++;
        }
        return false;

        // Leerraum nach PDF-Norm: Leerzeichen, LF, CR, Tab, Seitenvorschub, NUL
        static bool IsWhite(byte c) => c is (byte)' ' or Lf or Cr or 9 or 12 or 0;
    }

    private const byte Lf = 10, Cr = 13, Backslash = 92;

    // ------------------------------------------------------------------ Kompression

    private static void CheckStreamFilters(IEnumerable<PdfDictionary> streams, string what, ISet<string> errors)
    {
        foreach (var d in streams)
        {
            var filters = Resolve(d.Elements["/Filter"]) switch
            {
                PdfName n => [n.Value],
                PdfArray a => a.Elements.Select(Resolve).OfType<PdfName>().Select(n => n.Value).ToArray(),
                _ => Array.Empty<string>(),
            };
            if (filters.Contains("/LZWDecode"))
                errors.Add($"{what} ist mit LZW komprimiert (in PDF/A nicht zulässig).");
        }
    }

    private static PdfItem? Resolve(PdfItem? item) => item is PdfReference r ? r.Value : item;
}
