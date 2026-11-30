using Ferdinand.Output.Layout;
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
    private const double PageWidth = 297, PageHeight = 210, Margin = 12;
    private const double RowHeight = 5.2;
    private const string Family = LayoutConfig.DefaultFontFamily;

    /// <summary>Hintergrund der Kopfzeile (helles Blau).</summary>
    private static readonly XColor HeaderBackground = XColor.FromArgb(0xDC, 0xE8, 0xF5);
    /// <summary>Trennlinie zwischen den Zeilen (helles Grau).</summary>
    private static readonly XColor RowSeparator = XColor.FromArgb(0xE3, 0xE7, 0xEC);

    // Spaltenbreiten in mm (Summe = 273 = Seitenbreite − Ränder); rechtsbündig: Beträge
    private static readonly double[] Widths = [23, 15, 37, 16, 15, 17, 32, 18, 15, 19, 16, 28, 22];

    /// <summary>Spalte „Netto“: die Summenzeile beschriftet die leeren Spalten davor (rechtsbündig).</summary>
    private const int FirstAmountColumn = 7;
    private static readonly bool[] Right = [false, false, false, false, false, false, false, true, true, true, false, false, false];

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
        doc.Info.Creator = "FERDInAND";

        var index = 0;
        for (var p = 1; p <= pages; p++)
        {
            var page = doc.AddPage();
            page.Size = PageSize.A4;
            page.Orientation = PageOrientation.Landscape;
            using var g = XGraphics.FromPdfPage(page);
            // großes, helles „DEMO“ unter der Tabelle
            if (info.Demo) Watermarks.DrawDemo(g, page, angle: -25, centerHeight: 0.5, fontSize: 160, boxHeight: 200);

            Draw(g, info.Heading, title, Margin, headTop, 200);
            Draw(g, info.Filter + " · " + info.Stand, small, Margin, headTop + 7, 273);

            var y = tableTop;
            g.DrawRectangle(new XSolidBrush(HeaderBackground), Mm(Margin), Mm(y - 1), Mm(273), Mm(RowHeight));
            DrawRow(g, InvoiceListFormat.Headers, bold, y);
            y += RowHeight;

            for (var n = 0; n < rowsPerPage && index < entries.Count; n++, index++)
            {
                var e = entries[index];
                DrawRow(g,
                [
                    e.Number, e.DocumentType, e.Kind, InvoiceListFormat.Date(e.InvoiceDate), e.Sender, e.CustomerNumber ?? "", e.Recipient,
                    InvoiceListFormat.Euro(e.Net), InvoiceListFormat.Euro(e.Tax), InvoiceListFormat.Euro(e.Gross),
                    e.Status, e.Note, InvoiceListFormat.Date(e.SentAt),
                ], regular, y);
                g.DrawLine(new XPen(RowSeparator, 0.3), Mm(Margin), Mm(y + RowHeight - 1), Mm(Margin + 273), Mm(y + RowHeight - 1));
                y += RowHeight;
            }

            if (p == pages)
            {
                y += 1;
                g.DrawLine(new XPen(XColors.Black, 0.6), Mm(Margin), Mm(y - 1), Mm(Margin + 273), Mm(y - 1));
                var invoices = entries.Where(e => !e.IsOffer).ToList();
                Draw(g, InvoiceListFormat.SumLabel(entries), bold, Margin, y, Widths.Take(FirstAmountColumn).Sum() - 3, XStringAlignment.Far);
                DrawRow(g,
                [
                    "", "", "", "", "", "", "",
                    InvoiceListFormat.Euro(invoices.Sum(e => e.Net)), InvoiceListFormat.Euro(invoices.Sum(e => e.Tax)),
                    InvoiceListFormat.Euro(invoices.Sum(e => e.Gross)), "", "", "",
                ], bold, y);
            }

            Draw(g, "Korrekturen und Stornos mit negativem Betrag; Angebote zählen nicht zur Summe.", small, Margin, footerY, 150);
            Draw(g, $"Seite {p} von {pages}", small, Margin + 273 - 40, footerY, 40, XStringAlignment.Far);
        }

        using var stream = new MemoryStream();
        doc.Save(stream, closeStream: false);
        return stream.ToArray();
    }

    private static double Mm(double mm) => PdfUnits.Mm(mm);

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
}
