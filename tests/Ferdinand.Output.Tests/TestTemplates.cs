using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;

namespace Ferdinand.Output.Tests;

/// <summary>
/// Künstliche Briefbögen mit je genau einem Merkmal, das PDF/A-3 verletzt (bzw. unkritisch sein soll).
/// Grundlage für die Prüfregeln des <c>TemplateInspector</c> und ihre Gegenprobe mit Mustang.
/// </summary>
public static class TestTemplates
{
    /// <summary>Name → (PDF, erwartete Ablehnung).</summary>
    public static IEnumerable<(string Name, bool Rejected)> Cases()
    {
        yield return ("cmyk_fuellung", true);
        yield return ("cmyk_bild", true);
        yield return ("sonderfarbe_cmyk", true);
        yield return ("schrift_nicht_eingebettet", true);
        yield return ("lzw_grafik", true);
        yield return ("lzw_seiteninhalt", false); // PDFsharp kodiert den Seiteninhalt beim Übernehmen neu
        yield return ("javascript_links", false);
        // Erwartung für die folgenden Fälle per Mustang ermittelt (siehe PLAN.md Abschnitt 14)
        yield return ("transparenzgruppe_cmyk_seite", TransparencyGroupPageRejected);
        yield return ("transparenzgruppe_cmyk_grafik", TransparencyGroupFormRejected);
        yield return ("ebenen", false);
        yield return ("verlauf_cmyk", true);
        yield return ("weiche_maske_cmyk", false);        // veraPDF: CMYK-Gruppe einer Maske ist unkritisch
        yield return ("weiche_maske_cmyk_inhalt", false); // veraPDF: Masken werden nicht gedruckt → unkritisch
        yield return ("rgb_sauber", false);
    }

    public static byte[] Create(string name) => name switch
    {
        "cmyk_fuellung" => Raw("0 0.6 1 0 k 20 760 170 60 re f"),
        "cmyk_bild" => CmykImage(),
        "sonderfarbe_cmyk" => Separation(),
        "schrift_nicht_eingebettet" => UnembeddedFont(),
        "lzw_seiteninhalt" => Raw("0.1 0.3 0.6 rg 20 760 170 60 re f", lzw: true),
        "lzw_grafik" => LzwForm(),
        "javascript_links" => JavaScriptAndLinks(),
        "rgb_sauber" => Raw("0.1 0.3 0.6 rg 20 760 170 60 re f"),
        "kennwort" => Encrypted(),
        "transparenzgruppe_cmyk_seite" => CmykGroupOnPage(),
        "transparenzgruppe_cmyk_grafik" => CmykGroupOnForm(),
        "ebenen" => OptionalContent(),
        "verlauf_cmyk" => CmykShading(),
        "weiche_maske_cmyk" => CmykSoftMask(cmykGroup: true, maskContent: "0.5 g 20 760 170 60 re f"),
        "weiche_maske_cmyk_inhalt" => CmykSoftMask(cmykGroup: false, maskContent: "0 0 0 0.5 k 20 760 170 60 re f"),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    // ------------------------------------------------------------------ Bausteine

    private static (PdfDocument Doc, PdfPage Page) NewPage()
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        return (doc, page);
    }

    private static byte[] Save(PdfDocument doc)
    {
        using var ms = new MemoryStream();
        doc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Setzt den Inhaltsstrom direkt (ohne PDFsharp-Nachbearbeitung wie automatische Kompression).</summary>
    private static void SetContent(PdfPage page, string content, bool lzw = false)
    {
        var bytes = Encoding.ASCII.GetBytes(content);
        var stream = new PdfDictionary(page.Owner);
        page.Owner.Internals.AddObject(stream);
        if (lzw)
        {
            stream.CreateStream(LzwLiteral(bytes));
            stream.Elements["/Filter"] = new PdfName("/LZWDecode");
        }
        else
        {
            stream.CreateStream(bytes);
        }
        page.Elements["/Contents"] = stream.Reference;
    }

    private static PdfDictionary Resource(PdfPage page, string kind)
    {
        var res = page.Elements.GetDictionary("/Resources") ?? page.Resources;
        if (res.Elements.GetDictionary(kind) is { } existing) return existing;
        var d = new PdfDictionary(page.Owner);
        res.Elements[kind] = d;
        return d;
    }

    private static byte[] Raw(string content, bool lzw = false)
    {
        var (doc, page) = NewPage();
        SetContent(page, content, lzw);
        return Save(doc);
    }

    private static byte[] CmykImage()
    {
        var (doc, page) = NewPage();
        var img = new PdfDictionary(doc);
        doc.Internals.AddObject(img);
        img.Elements["/Type"] = new PdfName("/XObject");
        img.Elements["/Subtype"] = new PdfName("/Image");
        img.Elements["/Width"] = new PdfInteger(2);
        img.Elements["/Height"] = new PdfInteger(2);
        img.Elements["/ColorSpace"] = new PdfName("/DeviceCMYK");
        img.Elements["/BitsPerComponent"] = new PdfInteger(8);
        img.CreateStream([255, 0, 0, 0, 0, 255, 0, 0, 0, 0, 255, 0, 0, 0, 0, 255]);
        Resource(page, "/XObject").Elements["/Im1"] = img.Reference;
        SetContent(page, "q 40 0 0 40 20 760 cm /Im1 Do Q");
        return Save(doc);
    }

    public const bool TransparencyGroupPageRejected = false; // veraPDF: gültig (Seitengruppe unkritisch)
    public const bool TransparencyGroupFormRejected = true;

    private static PdfDictionary CmykGroup(PdfDocument doc)
    {
        var group = new PdfDictionary(doc);
        group.Elements["/Type"] = new PdfName("/Group");
        group.Elements["/S"] = new PdfName("/Transparency");
        group.Elements["/CS"] = new PdfName("/DeviceCMYK");
        return group;
    }

    /// <summary>Typischer PDF/X-4-Export: Seite mit Transparenzgruppe im CMYK-Farbraum, Inhalt selbst RGB.</summary>
    private static byte[] CmykGroupOnPage()
    {
        var (doc, page) = NewPage();
        page.Elements["/Group"] = CmykGroup(doc);
        SetContent(page, "0.1 0.3 0.6 rg 20 760 170 60 re f");
        return Save(doc);
    }

    private static byte[] CmykGroupOnForm()
    {
        var (doc, page) = NewPage();
        var form = new PdfDictionary(doc);
        doc.Internals.AddObject(form);
        form.Elements["/Type"] = new PdfName("/XObject");
        form.Elements["/Subtype"] = new PdfName("/Form");
        form.Elements["/BBox"] = new PdfLiteral("[0 0 170 60]");
        form.Elements["/Group"] = CmykGroup(doc);
        form.CreateStream(Encoding.ASCII.GetBytes("0.1 0.3 0.6 rg 0 0 170 60 re f"));
        Resource(page, "/XObject").Elements["/Fm1"] = form.Reference;
        SetContent(page, "q 1 0 0 1 20 760 cm /Fm1 Do Q");
        return Save(doc);
    }

    /// <summary>Weiche Maske (Verlauf/Schlagschatten aus Illustrator) mit Gruppe im CMYK-Farbraum.</summary>
    private static byte[] CmykSoftMask(bool cmykGroup, string maskContent)
    {
        var (doc, page) = NewPage();
        var form = new PdfDictionary(doc);
        doc.Internals.AddObject(form);
        form.Elements["/Type"] = new PdfName("/XObject");
        form.Elements["/Subtype"] = new PdfName("/Form");
        form.Elements["/BBox"] = new PdfLiteral("[0 0 595 842]");
        var group = CmykGroup(doc);
        if (!cmykGroup) group.Elements["/CS"] = new PdfName("/DeviceGray");
        form.Elements["/Group"] = group;
        form.CreateStream(Encoding.ASCII.GetBytes(maskContent));
        var smask = new PdfDictionary(doc);
        smask.Elements["/Type"] = new PdfName("/Mask");
        smask.Elements["/S"] = new PdfName("/Luminosity");
        smask.Elements["/G"] = form.Reference;
        var gs = new PdfDictionary(doc);
        gs.Elements["/Type"] = new PdfName("/ExtGState");
        gs.Elements["/SMask"] = smask;
        Resource(page, "/ExtGState").Elements["/GS0"] = gs;
        SetContent(page, "q /GS0 gs 0.1 0.3 0.6 rg 20 760 170 60 re f Q");
        return Save(doc);
    }

    /// <summary>Farbverlauf (Shading) im CMYK-Farbraum.</summary>
    private static byte[] CmykShading()
    {
        var (doc, page) = NewPage();
        var fn = new PdfDictionary(doc);
        fn.Elements["/FunctionType"] = new PdfInteger(2);
        fn.Elements["/Domain"] = new PdfLiteral("[0 1]");
        fn.Elements["/C0"] = new PdfLiteral("[0 0 0 0]");
        fn.Elements["/C1"] = new PdfLiteral("[1 0.5 0 0]");
        fn.Elements["/N"] = new PdfInteger(1);
        var sh = new PdfDictionary(doc);
        sh.Elements["/ShadingType"] = new PdfInteger(2);
        sh.Elements["/ColorSpace"] = new PdfName("/DeviceCMYK");
        sh.Elements["/Coords"] = new PdfLiteral("[20 760 190 760]");
        sh.Elements["/Function"] = fn;
        Resource(page, "/Shading").Elements["/Sh0"] = sh;
        SetContent(page, "q 20 760 170 60 re W n /Sh0 sh Q");
        return Save(doc);
    }

    /// <summary>Ebenen (Optional Content), wie sie Illustrator/InDesign exportieren.</summary>
    private static byte[] OptionalContent()
    {
        var (doc, page) = NewPage();
        var ocg = new PdfDictionary(doc);
        doc.Internals.AddObject(ocg);
        ocg.Elements["/Type"] = new PdfName("/OCG");
        ocg.Elements["/Name"] = new PdfString("Logo");
        var props = Resource(page, "/Properties");
        props.Elements["/MC0"] = ocg.Reference;
        var ocgs = new PdfArray(doc);
        ocgs.Elements.Add(ocg.Reference!);
        var d = new PdfDictionary(doc);
        d.Elements["/Name"] = new PdfString("Standard");
        d.Elements["/Order"] = new PdfArray(doc, ocg.Reference!);
        var ocProps = new PdfDictionary(doc);
        ocProps.Elements["/OCGs"] = ocgs;
        ocProps.Elements["/D"] = d;
        doc.Internals.Catalog.Elements["/OCProperties"] = ocProps;
        SetContent(page, "/OC /MC0 BDC 0.1 0.3 0.6 rg 20 760 170 60 re f EMC");
        return Save(doc);
    }

    /// <summary>Logo als Formular-XObject mit LZW-komprimiertem Inhalt (wird unverändert übernommen).</summary>
    private static byte[] LzwForm()
    {
        var (doc, page) = NewPage();
        var form = new PdfDictionary(doc);
        doc.Internals.AddObject(form);
        form.Elements["/Type"] = new PdfName("/XObject");
        form.Elements["/Subtype"] = new PdfName("/Form");
        form.Elements["/BBox"] = new PdfLiteral("[0 0 170 60]");
        form.CreateStream(LzwLiteral(Encoding.ASCII.GetBytes("0.1 0.3 0.6 rg 0 0 170 60 re f")));
        form.Elements["/Filter"] = new PdfName("/LZWDecode");
        Resource(page, "/XObject").Elements["/Fm1"] = form.Reference;
        SetContent(page, "q 1 0 0 1 20 760 cm /Fm1 Do Q");
        return Save(doc);
    }

    private static byte[] Separation()
    {
        var (doc, page) = NewPage();
        var fn = new PdfDictionary(doc);
        fn.Elements["/FunctionType"] = new PdfInteger(2);
        fn.Elements["/Domain"] = new PdfLiteral("[0 1]");
        fn.Elements["/C0"] = new PdfLiteral("[0 0 0 0]");
        fn.Elements["/C1"] = new PdfLiteral("[1 0.5 0 0]");
        fn.Elements["/N"] = new PdfInteger(1);
        var cs = new PdfArray(doc);
        cs.Elements.Add(new PdfName("/Separation"));
        cs.Elements.Add(new PdfName("/HKS44"));
        cs.Elements.Add(new PdfName("/DeviceCMYK"));
        cs.Elements.Add(fn);
        Resource(page, "/ColorSpace").Elements["/CS0"] = cs;
        SetContent(page, "/CS0 cs 1 scn 20 760 170 60 re f");
        return Save(doc);
    }

    private static byte[] UnembeddedFont()
    {
        var (doc, page) = NewPage();
        var font = new PdfDictionary(doc);
        font.Elements["/Type"] = new PdfName("/Font");
        font.Elements["/Subtype"] = new PdfName("/Type1");
        font.Elements["/BaseFont"] = new PdfName("/Helvetica");
        font.Elements["/Encoding"] = new PdfName("/WinAnsiEncoding");
        Resource(page, "/Font").Elements["/F1"] = font;
        SetContent(page, "BT /F1 14 Tf 20 800 Td (Muster GmbH) Tj ET");
        return Save(doc);
    }

    private static byte[] JavaScriptAndLinks()
    {
        var (doc, page) = NewPage();
        using (var g = XGraphics.FromPdfPage(page))
            g.DrawRectangle(new XSolidBrush(XColor.FromArgb(20, 80, 160)), 57, 30, 480, 40);
        page.AddWebLink(new PdfSharp.Pdf.PdfRectangle(new XRect(57, 30, 480, 40)), "https://www.muster.example");

        var js = new PdfDictionary(doc);
        js.Elements["/S"] = new PdfName("/JavaScript");
        js.Elements["/JS"] = new PdfString("app.alert('Hallo');");
        doc.Internals.AddObject(js);
        doc.Internals.Catalog.Elements["/OpenAction"] = js.Reference;
        var aa = new PdfDictionary(doc);
        aa.Elements["/O"] = js.Reference;
        page.Elements["/AA"] = aa;
        return Save(doc);
    }

    private static byte[] Encrypted()
    {
        var (doc, page) = NewPage();
        using (var g = XGraphics.FromPdfPage(page))
            g.DrawRectangle(XBrushes.SteelBlue, 57, 30, 480, 40);
        doc.SecuritySettings.UserPassword = "geheim";
        doc.SecuritySettings.OwnerPassword = "geheim";
        return Save(doc);
    }

    /// <summary>LZW ohne echte Kompression: nur Einzelbyte-Codes (9 Bit), Tabelle regelmäßig zurückgesetzt.</summary>
    private static byte[] LzwLiteral(byte[] data)
    {
        var output = new List<byte>();
        int buffer = 0, bits = 0;
        void Emit(int code)
        {
            buffer = (buffer << 9) | code;
            bits += 9;
            while (bits >= 8) { output.Add((byte)(buffer >> (bits - 8))); bits -= 8; buffer &= (1 << bits) - 1; }
        }
        Emit(256);
        for (int i = 0; i < data.Length; i++)
        {
            if (i > 0 && i % 250 == 0) Emit(256);
            Emit(data[i]);
        }
        Emit(257);
        if (bits > 0) output.Add((byte)(buffer << (8 - bits)));
        return output.ToArray();
    }
}
