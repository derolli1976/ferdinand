using Ferdinand.Output.Pdf;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Ferdinand.Output.Lists;

/// <summary>
/// Rechnungsliste als PDF (A4 quer, mehrseitig): Titel, Filter und Stand, Spaltenköpfe auf jeder Seite, Summe am
/// Ende, „Seite x von y“. Zu lange Texte werden mit „…“ gekürzt (eine Zeile je Rechnung).
/// </summary>
public static class InvoiceListPdf
{
    private const double PtPerMm = 72.0 / 25.4;
    private const double PageWidth = 297, PageHeight = 210, Margin = 12;
    private const double RowHeight = 5.2;
    private const string Family = "Arial";

    // Spaltenbreiten in mm (Summe = 273 = Seitenbreite − Ränder); rechtsbündig: Beträge
    private static readonly double[] Widths = [24, 38, 16, 17, 17, 42, 19, 16, 19, 17, 26, 22];
    private static readonly bool[] Right = [false, false, false, false, false, false, true, true, true, false, false, false];

    public static byte[] Create(IReadOnlyList<InvoiceListEntry> entries, InvoiceListInfo info)
    {
        FontSetup.Ensure();
        var regular = new XFont(Family, 8);
        var bold = new XFont(Family, 8, XFontStyleEx.Bold);
        var title = new XFont(Family, 13, XFontStyleEx.Bold);
        var small = new XFont(Family, 7.5);

        const double headTop = Margin, tableTop = Margin + 17, footerY = PageHeight - Margin + 2;
        var rowsPerPage = (int)((footerY - 4 - tableTop - RowHeight) / RowHeight);
        // letzte Seite braucht Platz für die Summenzeile
        var pages = Math.Max(1, (int)Math.Ceiling((entries.Count + 2) / (double)rowsPerPage));

        using var doc = new PdfDocument();
        doc.Info.Title = info.Heading;
        doc.Info.Creator = "Ferdinand";

        var index = 0;
        for (var p = 1; p <= pages; p++)
        {
            var page = doc.AddPage();
            page.Size = PageSize.A4;
            page.Orientation = PageOrientation.Landscape;
            using var g = XGraphics.FromPdfPage(page);
            if (info.Demo) DrawDemoWatermark(g, page);

            Draw(g, info.Heading, title, Margin, headTop, 200);
            Draw(g, info.Filter + " · " + info.Stand, small, Margin, headTop + 7, 273);

            var y = tableTop;
            g.DrawRectangle(new XSolidBrush(XColor.FromArgb(0xDC, 0xE8, 0xF5)), Mm(Margin), Mm(y - 1), Mm(273), Mm(RowHeight));
            DrawRow(g, InvoiceListFormat.Headers, bold, y);
            y += RowHeight;

            for (var n = 0; n < rowsPerPage && index < entries.Count; n++, index++)
            {
                var e = entries[index];
                DrawRow(g,
                [
                    e.Number, e.Kind, InvoiceListFormat.Date(e.InvoiceDate), e.Sender, e.CustomerNumber ?? "", e.Recipient,
                    InvoiceListFormat.Euro(e.Net), InvoiceListFormat.Euro(e.Tax), InvoiceListFormat.Euro(e.Gross),
                    e.Status, e.Correction, InvoiceListFormat.Date(e.SentAt),
                ], regular, y);
                g.DrawLine(new XPen(XColor.FromArgb(0xE3, 0xE7, 0xEC), 0.3), Mm(Margin), Mm(y + RowHeight - 1), Mm(Margin + 273), Mm(y + RowHeight - 1));
                y += RowHeight;
            }

            if (p == pages)
            {
                y += 1;
                g.DrawLine(new XPen(XColors.Black, 0.6), Mm(Margin), Mm(y - 1), Mm(Margin + 273), Mm(y - 1));
                DrawRow(g,
                [
                    "", "", "", "", "", $"Summe ({entries.Count} Rechnungen)",
                    InvoiceListFormat.Euro(entries.Sum(e => e.Net)), InvoiceListFormat.Euro(entries.Sum(e => e.Tax)),
                    InvoiceListFormat.Euro(entries.Sum(e => e.Gross)), "", "", "",
                ], bold, y);
            }

            Draw(g, "Korrekturen und Stornos mit negativem Betrag.", small, Margin, footerY, 150);
            Draw(g, $"Seite {p} von {pages}", small, Margin + 273 - 40, footerY, 40, XStringAlignment.Far);
        }

        using var stream = new MemoryStream();
        doc.Save(stream, closeStream: false);
        return stream.ToArray();
    }

    private static double Mm(double mm) => mm * PtPerMm;

    private static void DrawRow(XGraphics g, IReadOnlyList<string> cells, XFont font, double y)
    {
        var x = Margin;
        for (var i = 0; i < cells.Count; i++)
        {
            Draw(g, cells[i], font, x, y, Widths[i] - (Right[i] ? 3 : 1.5), Right[i] ? XStringAlignment.Far : XStringAlignment.Near);
            x += Widths[i];
        }
    }

    /// <summary>Einzeiliger Text ab Oberkante y, auf die Breite gekürzt.</summary>
    private static void Draw(XGraphics g, string text, XFont font, double x, double y, double width, XStringAlignment align = XStringAlignment.Near)
    {
        var fitted = Fit(g, text, font, Mm(width));
        var format = new XStringFormat { Alignment = align, LineAlignment = XLineAlignment.Near };
        g.DrawString(fitted, font, XBrushes.Black, new XRect(Mm(x), Mm(y), Mm(width), font.GetHeight()), format);
    }

    private static string Fit(XGraphics g, string text, XFont font, double widthPt)
    {
        text = text.Replace('\n', ' ').Replace('\r', ' ');
        if (g.MeasureString(text, font).Width <= widthPt) return text;
        var cut = text.Length;
        while (cut > 0 && g.MeasureString(text[..cut] + "…", font).Width > widthPt) cut--;
        return text[..cut] + "…";
    }

    /// <summary>Demo-Modus: großes, helles „DEMO“ unter der Tabelle.</summary>
    private static void DrawDemoWatermark(XGraphics g, PdfPage page)
    {
        var state = g.Save();
        var center = new XPoint(page.Width.Point / 2, page.Height.Point / 2);
        g.RotateAtTransform(-25, center);
        g.DrawString("DEMO", new XFont(Family, 160, XFontStyleEx.Bold), new XSolidBrush(XColor.FromArgb(255, 252, 226, 205)),
            new XRect(center.X - 400, center.Y - 100, 800, 200), XStringFormats.Center);
        g.Restore(state);
    }
}
