// Erzeugt Mock-up-Briefbögen für fiktive Firmen der "Muster Gruppe".
// Enthält bewusst Elemente, die bei der PDF/A-Konvertierung kritisch sein können:
// PNG mit Alphakanal, halbtransparente Flächen, Farbverlauf, mehrere eingebettete Schriften.
using System.IO.Compression;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

GlobalFontSettings.FontResolver = new WinFontResolver();

var outDir = args.Length > 0 ? args[0] : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../assets/vorlagen"));
Directory.CreateDirectory(outDir);

var companies = new[]
{
    new Company("briefbogen-muster-etiketten.pdf", "Muster Etiketten GmbH", "Etiketten · Verpackung · Druck",
        "Industriestraße 12", "12345 Musterstadt", "+49 1234 5678-0", "info@muster-etiketten.example", "www.muster-etiketten.example",
        "Geschäftsführung: Erika Muster", "Amtsgericht Musterstadt HRB 12345", "USt-IdNr. DE999999999",
        "Musterbank", "IBAN DE02 1203 0000 0000 2020 51", "BIC BYLADEM1001",
        XColor.FromArgb(0, 70, 140), XColor.FromArgb(0, 150, 214)),
    new Company("briefbogen-muster-service.pdf", "Muster Service GmbH", "Montage · Wartung · Beratung",
        "Am Werkhof 3", "12347 Musterstadt", "+49 1234 9876-0", "service@muster-service.example", "www.muster-service.example",
        "Geschäftsführung: Max Muster", "Amtsgericht Musterstadt HRB 67890", "USt-IdNr. DE888888888",
        "Beispielsparkasse", "IBAN DE89 3704 0044 0532 0130 00", "BIC COBADEFFXXX",
        XColor.FromArgb(20, 110, 70), XColor.FromArgb(140, 200, 60)),
};

foreach (var c in companies)
{
    var path = Path.Combine(outDir, c.File);
    Render(c, path);
    Console.WriteLine(path);
}

static void Render(Company c, string path)
{
    var doc = new PdfDocument();
    doc.Info.Title = $"Briefbogen {c.Name} (Mock-up)";
    doc.Info.Author = "Muster Gruppe";
    var page = doc.AddPage();
    page.Size = PdfSharp.PageSize.A4;
    using var g = XGraphics.FromPdfPage(page);
    double mm(double v) => XUnit.FromMillimeter(v).Point;

    // Kopfband mit Farbverlauf
    var band = new XRect(0, 0, page.Width.Point, mm(6));
    g.DrawRectangle(new XLinearGradientBrush(band, c.Primary, c.Accent, XLinearGradientMode.Horizontal), band);

    // Logo: PNG mit Alphakanal (Kreis mit weichem Rand) + Wortmarke
    using var logoStream = new MemoryStream(LogoPng(c.Primary, c.Accent));
    var logo = XImage.FromStream(logoStream);
    g.DrawImage(logo, mm(150), mm(14), mm(16), mm(16));
    g.DrawString("MUSTER", new XFont("Georgia", 15, XFontStyleEx.Bold), new XSolidBrush(c.Primary), mm(168), mm(21.5));
    g.DrawString("GRUPPE", new XFont("Segoe UI", 8), new XSolidBrush(c.Accent), mm(168.3), mm(26.5));
    g.DrawString(c.Tagline, new XFont("Segoe UI", 7), XBrushes.Gray, mm(150), mm(35));

    // Dekorative, halbtransparente Fläche am rechten Rand
    g.DrawEllipse(new XSolidBrush(XColor.FromArgb(28, c.Accent.R, c.Accent.G, c.Accent.B)), mm(185), mm(120), mm(60), mm(60));

    // Falz- und Lochmarken (DIN 5008)
    var markPen = new XPen(XColors.Gray, 0.4);
    g.DrawLine(markPen, mm(3), mm(105), mm(8), mm(105));
    g.DrawLine(markPen, mm(3), mm(148.5), mm(9), mm(148.5));
    g.DrawLine(markPen, mm(3), mm(210), mm(8), mm(210));

    // Fußzeile mit Pflichtangaben in drei Spalten
    g.DrawLine(new XPen(c.Primary, 0.6), mm(20), mm(268), mm(190), mm(268));
    var f = new XFont("Segoe UI", 6.5);
    var fb = new XFont("Segoe UI", 6.5, XFontStyleEx.Bold);
    string[][] cols =
    [
        [c.Name, c.Street, c.City, c.Phone],
        [c.Email, c.Web, c.Management, c.Register],
        [c.VatId, c.Bank, c.Iban, c.Bic],
    ];
    double[] x = [mm(20), mm(80), mm(140)];
    for (int col = 0; col < cols.Length; col++)
        for (int row = 0; row < cols[col].Length; row++)
            g.DrawString(cols[col][row], col == 0 && row == 0 ? fb : f, XBrushes.DimGray, x[col], mm(273 + row * 3.3));

    doc.Save(path);
}

// Erzeugt ein 256x256-RGBA-PNG: Kreis mit Verlauf und weich auslaufendem Rand (echter Alphakanal)
static byte[] LogoPng(XColor a, XColor b)
{
    const int n = 256;
    var raw = new byte[n * (n * 4 + 1)];
    for (int y = 0; y < n; y++)
    {
        int row = y * (n * 4 + 1);
        raw[row] = 0; // Filter: none
        for (int x = 0; x < n; x++)
        {
            double dx = x - n / 2.0 + 0.5, dy = y - n / 2.0 + 0.5, d = Math.Sqrt(dx * dx + dy * dy) / (n / 2.0);
            double t = (double)x / n;
            double alpha = d < 0.85 ? 1 : d > 1 ? 0 : 1 - (d - 0.85) / 0.15;
            bool ring = d > 0.45 && d < 0.6;
            int i = row + 1 + x * 4;
            raw[i] = ring ? (byte)255 : (byte)(a.R + (b.R - a.R) * t);
            raw[i + 1] = ring ? (byte)255 : (byte)(a.G + (b.G - a.G) * t);
            raw[i + 2] = ring ? (byte)255 : (byte)(a.B + (b.B - a.B) * t);
            raw[i + 3] = (byte)(alpha * 255);
        }
    }
    using var ms = new MemoryStream();
    ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);
    var ihdr = new byte[13];
    BE(ihdr, 0, n); BE(ihdr, 4, n); ihdr[8] = 8; ihdr[9] = 6; // 8 bit, RGBA
    Chunk(ms, "IHDR", ihdr);
    using (var z = new MemoryStream())
    {
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, true)) zs.Write(raw);
        Chunk(ms, "IDAT", z.ToArray());
    }
    Chunk(ms, "IEND", []);
    return ms.ToArray();

    static void BE(byte[] buf, int o, int v) { buf[o] = (byte)(v >> 24); buf[o + 1] = (byte)(v >> 16); buf[o + 2] = (byte)(v >> 8); buf[o + 3] = (byte)v; }
    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
        var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(td);
        var crc = new byte[4]; BE(crc, 0, (int)Crc32(td)); s.Write(crc);
    }
    static uint Crc32(byte[] d)
    {
        uint c = 0xFFFFFFFF;
        foreach (var by in d) { c ^= by; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
        return c ^ 0xFFFFFFFF;
    }
}

record Company(string File, string Name, string Tagline, string Street, string City, string Phone, string Email, string Web,
    string Management, string Register, string VatId, string Bank, string Iban, string Bic, XColor Primary, XColor Accent);

class WinFontResolver : IFontResolver
{
    static readonly string Dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) => familyName switch
    {
        "Georgia" => new(bold ? "georgiab" : "georgia"),
        "Segoe UI" => new(bold ? "segoeuib" : "segoeui"),
        _ => new(bold ? "arialbd" : "arial"),
    };
    public byte[]? GetFont(string faceName) => File.ReadAllBytes(Path.Combine(Dir, faceName + ".ttf"));
}
