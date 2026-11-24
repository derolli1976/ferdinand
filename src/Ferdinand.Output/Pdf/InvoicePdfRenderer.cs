using System.Globalization;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Output.Layout;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Ferdinand.Output.Pdf;

/// <param name="Demo">Demo-Modus: Wasserzeichen „DEMO“ unter dem Inhalt (auch auf finalisierten Rechnungen).</param>
public sealed record RenderRequest(
    Invoice Invoice, SenderCompany Sender, InvoiceCalculation Calculation,
    byte[]? TemplatePdf, LayoutConfig Layout, bool Draft, bool Demo = false);

/// <summary>Tatsächliche Unterkanten der gezeichneten Blöcke in mm (für den Layout-Editor und Überlappungsprüfung).</summary>
public sealed record BlockExtents(double SenderLineBottom, double AddressBottom, double InfoBottom, double ContentBottom);

/// <param name="Overflow">Inhalt überschreitet <see cref="LayoutConfig.BodyBottom"/> – darf nicht finalisiert werden.</param>
/// <param name="Extents">Gemessene Unterkanten der Blöcke.</param>
public sealed record RenderResult(byte[] Pdf, IReadOnlyList<string> Warnings, bool Overflow, BlockExtents Extents)
{
    /// <summary>
    /// Layoutprobleme, die das Finalisieren verhindern (Überlappung, Überlauf) – Teilmenge von <see cref="Warnings"/>.
    /// </summary>
    public IReadOnlyList<string> Blocking { get; init; } = [];

    /// <summary>Blöcke überlappen sich – darf nicht finalisiert werden.</summary>
    public bool Overlap { get; init; }

    /// <summary>Meldungen zu überlappenden Blöcken (Teilmenge von <see cref="Blocking"/>, ohne Überlauf).</summary>
    public IReadOnlyList<string> Overlaps { get; init; } = [];

    /// <summary>Unterkante des Inhalts in mm.</summary>
    public double ContentBottomMm => Extents.ContentBottom;
}

/// <summary>Zeichnet die Rechnung auf die erste Seite des Briefbogens (einseitig).</summary>
public static class InvoicePdfRenderer
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public static RenderResult Render(RenderRequest request)
    {
        FontSetup.Ensure();
        var warnings = new List<string>();
        var inv = request.Invoice;

        var doc = new PdfDocument();
        doc.Info.Title = $"{Title(inv)} {inv.Number}".Trim();
        doc.Info.Author = request.Sender.Address.Name;
        doc.Info.Creator = "Ferdinand";

        PdfPage page;
        if (request.TemplatePdf is { Length: > 0 } template)
        {
            using var ms = new MemoryStream(template);
            var src = PdfReader.Open(ms, PdfDocumentOpenMode.Import);
            if (src.PageCount == 0) throw new InvalidOperationException("Der Briefbogen enthält keine Seite.");
            if (src.PageCount > 1) warnings.Add("Der Briefbogen hat mehrere Seiten – verwendet wird nur die erste.");
            page = doc.AddPage(src.Pages[0]);
        }
        else
        {
            page = doc.AddPage();
            page.Size = PdfSharp.PageSize.A4;
        }

        if (Math.Abs(page.Width.Millimeter - LayoutConfig.PageWidth) > 2 || Math.Abs(page.Height.Millimeter - LayoutConfig.PageHeight) > 2)
            warnings.Add($"Der Briefbogen ist nicht im Format A4 ({page.Width.Millimeter:0} × {page.Height.Millimeter:0} mm).");

        BlockExtents extents;
        using (var g = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append))
        {
            // unter dem Inhalt und deckend (ohne Transparenz) – bleibt PDF/A-tauglich und verdeckt keinen Text
            if (request.Demo) DrawDemoWatermark(g, page);
            var w = new PageWriter(g, request.Layout);
            var (senderBottom, addressBottom, infoBottom) = DrawHeader(w, request);
            var bottom = DrawBody(w, request);
            extents = new BlockExtents(senderBottom, addressBottom, infoBottom, bottom);
            if (request.Draft) DrawWatermark(g, page);
        }
        var overlaps = CheckOverlaps(request.Layout, extents).ToList();
        var blocking = new List<string>(overlaps);
        var overlap = overlaps.Count > 0;

        var bottomMm = extents.ContentBottom;
        var overflow = bottomMm > request.Layout.BodyBottom;
        if (overflow)
            blocking.Add($"Der Inhalt reicht bis {bottomMm:0} mm und überschreitet den unteren Rand ({request.Layout.BodyBottom:0} mm). " +
                         "Bitte Texte kürzen oder das Layout anpassen.");
        warnings.AddRange(blocking);

        using var output = new MemoryStream();
        doc.Save(output);
        return new RenderResult(output.ToArray(), warnings, overflow, extents) { Blocking = blocking, Overlap = overlap, Overlaps = overlaps };
    }

    /// <summary>Hinweise, wenn sich Blöcke mit ihrer tatsächlichen Höhe überlappen.</summary>
    internal static IEnumerable<string> CheckOverlaps(LayoutConfig l, BlockExtents e)
    {
        static bool Overlap(Block a, double aBottom, Block b, double bBottom) =>
            a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < bBottom && b.Y < aBottom;

        var body = l.Body;
        if (l.PrintSenderLine && Overlap(l.SenderLine, e.SenderLineBottom, l.Address, e.AddressBottom))
            yield return "Die Absenderzeile überlappt das Anschriftfeld.";
        if (l.PrintSenderLine && Overlap(l.SenderLine, e.SenderLineBottom, l.Info, e.InfoBottom))
            yield return "Die Absenderzeile überlappt den Informationsblock.";
        if (Overlap(l.Address, e.AddressBottom, l.Info, e.InfoBottom))
            yield return "Anschriftfeld und Informationsblock überlappen sich.";
        if (Overlap(l.Address, e.AddressBottom, body, e.ContentBottom))
            yield return $"Das Anschriftfeld reicht bis {e.AddressBottom:0} mm und überlappt den Rechnungsinhalt (ab {body.Y:0} mm).";
        if (Overlap(l.Info, e.InfoBottom, body, e.ContentBottom))
            yield return $"Der Informationsblock reicht bis {e.InfoBottom:0} mm und überlappt den Rechnungsinhalt (ab {body.Y:0} mm).";
    }

    // ------------------------------------------------------------------ Kopf: Absenderzeile, Anschrift, Infoblock

    private static (double SenderLineBottom, double AddressBottom, double InfoBottom) DrawHeader(PageWriter w, RenderRequest r)
    {
        var l = r.Layout;
        var inv = r.Invoice;
        var s = r.Sender.Address;

        var senderBottom = l.SenderLine.Y;
        if (l.PrintSenderLine)
            senderBottom += w.Text($"{s.Name} · {s.Street} · {s.Postcode} {s.City}", w.Small, l.SenderLine.X, l.SenderLine.Y, l.SenderLine.Width);

        // Anschriftfeld
        var a = inv.Recipient.Address;
        var contact = inv.ContactPerson ?? inv.Recipient.DefaultContact;
        var lines = new List<string> { a.Name };
        if (!string.IsNullOrWhiteSpace(a.Line2)) lines.Add(a.Line2);
        if (!string.IsNullOrWhiteSpace(contact)) lines.Add($"z. Hd. {contact}");
        lines.Add(a.Street);
        lines.Add($"{a.Postcode} {a.City}");
        if (a.CountryCode != s.CountryCode) lines.Add(Countries.GermanName(a.CountryCode).ToUpper(De));
        var y = l.Address.Y;
        foreach (var line in lines) y += w.Text(line, w.Regular, l.Address.X, y, l.Address.Width);
        var addressBottom = y;

        // Informationsblock
        var rows = new List<(string Label, string Value)>
        {
            (CorrectionTexts.NumberLabel(inv), inv.Number ?? "(Entwurf)"),
            ("Rechnungsdatum", Date(inv.InvoiceDate)),
        };
        if (!string.IsNullOrWhiteSpace(inv.Recipient.CustomerNumber)) rows.Add(("Kundennummer", inv.Recipient.CustomerNumber));
        if (inv.ServiceDate is { } sd) rows.Add(("Leistungsdatum", Date(sd)));
        else if (inv.ServicePeriodStart is { } ps && inv.ServicePeriodEnd is { } pe) rows.Add(("Leistungszeitraum", $"{Date(ps)} – {Date(pe)}"));
        if (inv.DueDate is { } due) rows.Add(("Fällig am", Date(due)));
        if (!string.IsNullOrWhiteSpace(inv.OrderNumber)) rows.Add(("Ihre Bestellung", inv.OrderNumber));
        if (!string.IsNullOrWhiteSpace(inv.BuyerReference)) rows.Add(("Ihre Referenz", inv.BuyerReference));
        if (!string.IsNullOrWhiteSpace(inv.Recipient.VatId)) rows.Add(("Ihre USt-IdNr.", inv.Recipient.VatId));
        if (l.PrintSellerTaxId)
        {
            bool notTaxable = inv.Lines.Any(x => x.TaxCategory == TaxCategory.O);
            if (!notTaxable && !string.IsNullOrWhiteSpace(r.Sender.VatId)) rows.Add(("Unsere USt-IdNr.", r.Sender.VatId));
            else if (!string.IsNullOrWhiteSpace(r.Sender.TaxNumber)) rows.Add(("Unsere Steuernr.", r.Sender.TaxNumber));
        }

        var labelWidth = l.Info.Width * 0.42;
        y = l.Info.Y;
        foreach (var (label, value) in rows)
        {
            w.Text(label, w.Small, l.Info.X, y, labelWidth);
            y += Math.Max(w.LineHeight(w.Small), w.Text(value, w.SmallBold, l.Info.X + labelWidth, y, l.Info.Width - labelWidth));
        }
        return (senderBottom, addressBottom, y);
    }

    // ------------------------------------------------------------------ Inhalt: Titel, Tabelle, Summen, Texte

    private static double DrawBody(PageWriter w, RenderRequest r)
    {
        var inv = r.Invoice;
        var calc = r.Calculation;
        var b = r.Layout.Body;
        double x = b.X, width = b.Width, y = b.Y;

        y += w.Text(Title(inv), w.Title, x, y, width);
        if (inv.Kind == InvoiceKind.Correction && !string.IsNullOrWhiteSpace(inv.CorrectedInvoiceNumber))
        {
            var refDate = inv.CorrectedInvoiceDate is { } d ? $" vom {Date(d)}" : "";
            y += w.Text($"zu Rechnung Nr. {inv.CorrectedInvoiceNumber}{refDate}", w.Regular, x, y, width);
        }
        y += 4;
        if (inv.Lines.Any(l => l.TaxCategory == TaxCategory.S))
        {
            y += w.Text(PriceTexts.TableNote(inv.PriceMode), w.Small, x, y, width);
            y += 1;
        }

        // Spalten (mm): Pos | Bezeichnung | Menge+Einheit | USt | Einzelpreis | Gesamt
        double cPos = 8, cQty = 26, cTax = 11, cPrice = 22, cTotal = 24;
        double cDesc = width - cPos - cQty - cTax - cPrice - cTotal;
        double xPos = x, xDesc = x + cPos, xQty = xDesc + cDesc, xTax = xQty + cQty, xPrice = xTax + cTax, xTotal = xPrice + cPrice;

        // Zeilenhöhe = höchste Zelle (bei großer Schrift können auch die Zahlenspalten umbrechen)
        var headerHeight = Max(
            w.LineHeight(w.Bold),
            w.Text("Pos.", w.Bold, xPos, y, cPos),
            w.Text("Bezeichnung", w.Bold, xDesc, y, cDesc),
            w.Text("Menge", w.Bold, xQty, y, cQty - 2, XStringAlignment.Far),
            w.Text("USt", w.Bold, xTax, y, cTax, XStringAlignment.Far),
            w.Text(PriceTexts.UnitPriceHeader(inv.PriceMode), w.Bold, xPrice, y, cPrice, XStringAlignment.Far),
            w.Text("Gesamt", w.Bold, xTotal, y, cTotal, XStringAlignment.Far));
        y += headerHeight + 1;
        w.Line(x, y, x + width, y, 0.6);
        y += 1.5;

        for (int i = 0; i < inv.Lines.Count; i++)
        {
            var line = inv.Lines[i];
            var lc = calc.Lines[i];
            var rowTop = y;

            var cells = Max(
                w.LineHeight(w.Regular),
                w.Text($"{i + 1}", w.Regular, xPos, y, cPos),
                w.Text(QuantityText(line), w.Regular, xQty, y, cQty - 2, XStringAlignment.Far),
                w.Text(line.TaxCategory == TaxCategory.S ? $"{line.TaxRate.ToString("0.##", De)} %" : "0 %", w.Regular, xTax, y, cTax, XStringAlignment.Far),
                w.Text(Price(line.UnitPrice), w.Regular, xPrice, y, cPrice, XStringAlignment.Far),
                w.Text(Euro(lc.Amount), w.Regular, xTotal, y, cTotal, XStringAlignment.Far));

            var descY = rowTop + w.Text(line.Name, w.Bold, xDesc, rowTop, cDesc - 2);
            if (!string.IsNullOrWhiteSpace(line.Description))
                descY += w.Text(line.Description.Trim(), w.Regular, xDesc, descY, cDesc - 2);

            y = Math.Max(descY, rowTop + cells) + 1.5;
            w.Line(x, y, x + width, y, 0.25);
            y += 1.5;
        }

        // Abweichende Lieferanschrift direkt unter den Positionen (Entscheidung 2)
        if (DeliveryLine(inv, r.Sender) is { } delivery)
        {
            y += 1;
            y += w.Text(delivery, w.Regular, x, y, width);
        }

        // Summenblock (rechtsbündig)
        y += 2;
        double totalsWidth = Math.Min(90, width);
        double tx = x + width - totalsWidth, labelW = totalsWidth - cTotal;
        var sGroups = calc.TaxBreakdowns.Where(t => t.Category == TaxCategory.S).ToList();

        void Row(string label, decimal amount, bool bold = false, bool lineAbove = false)
        {
            if (lineAbove) { w.Line(tx, y, x + width, y, 0.4); y += 1; }
            var f = bold ? w.Bold : w.Regular;
            y += Max(w.Text(label, f, tx, y, labelW), w.Text(Euro(amount), f, tx + labelW, y, cTotal, XStringAlignment.Far)) + 0.5;
        }

        if (inv.PriceMode == PriceMode.Net)
        {
            // Nettopreise: vom Netto zum Gesamtbetrag (Plan Abschnitt 24)
            if (sGroups.Count > 0)
            {
                Row("Nettobetrag", calc.NetTotal);
                foreach (var t in sGroups) Row($"zzgl. {t.Rate.ToString("0.##", De)} % USt", t.Tax);
            }
            Row(CorrectionTexts.TotalLabel(inv, withRounding: false), calc.DuePayable, bold: true, lineAbove: sGroups.Count > 0);
        }
        else if (calc.RoundingAmount == 0m)
        {
            Row(CorrectionTexts.TotalLabel(inv, withRounding: false), calc.DuePayable, bold: true);
            foreach (var t in sGroups) Row($"darin enthalten {t.Rate.ToString("0.##", De)} % USt", t.Tax);
            if (sGroups.Count > 0) Row("Nettobetrag", calc.NetTotal);
        }
        else
        {
            // Vom Netto aufbauen, damit die Zeilen rechnerisch aufgehen (Plan Abschnitt 6)
            Row("Nettobetrag", calc.NetTotal);
            foreach (var t in sGroups) Row($"zzgl. {t.Rate.ToString("0.##", De)} % USt", t.Tax);
            Row("Summe", calc.GrandTotal, lineAbove: true);
            Row("Rundungsdifferenz", calc.RoundingAmount);
            Row(CorrectionTexts.TotalLabel(inv, withRounding: true), calc.DuePayable, bold: true, lineAbove: true);
        }

        // Hinweise zu Steuerbefreiungen (Pflichtangabe, BT-120)
        y += 3;
        foreach (var t in calc.TaxBreakdowns.Where(t => t.Category != TaxCategory.S && !string.IsNullOrWhiteSpace(t.ExemptionReason)))
            y += w.Text($"Hinweis: {t.ExemptionReason}", w.Regular, x, y, width) + 1;

        if (!string.IsNullOrWhiteSpace(inv.PaymentTerms))
        {
            y += 2;
            y += w.Text(inv.PaymentTerms.Trim(), w.Regular, x, y, width);
        }
        if (!string.IsNullOrWhiteSpace(inv.FreeText))
        {
            y += 3;
            y += w.Text(inv.FreeText.Trim(), w.Regular, x, y, width);
        }
        return y;
    }

    /// <summary>Text des Demo-Wasserzeichens.</summary>
    public const string DemoWatermark = "DEMO";

    private static void DrawDemoWatermark(XGraphics g, PdfPage page)
    {
        var state = g.Save();
        var center = new XPoint(page.Width.Point / 2, page.Height.Point * 0.62);
        g.RotateAtTransform(-40, center);
        var font = new XFont("Arial", 150, XFontStyleEx.Bold);
        g.DrawString(DemoWatermark, font, new XSolidBrush(XColor.FromArgb(255, 252, 226, 205)),
            new XRect(center.X - 400, center.Y - 90, 800, 180), XStringFormats.Center);
        var small = new XFont("Arial", 16, XFontStyleEx.Bold);
        g.DrawString("Demo-Modus – keine gültige Rechnung", small, new XSolidBrush(XColor.FromArgb(255, 240, 190, 160)),
            new XRect(center.X - 400, center.Y + 70, 800, 30), XStringFormats.Center);
        g.Restore(state);
    }

    private static void DrawWatermark(XGraphics g, PdfPage page)
    {
        var state = g.Save();
        var center = new XPoint(page.Width.Point / 2, page.Height.Point / 2);
        g.RotateAtTransform(-40, center);
        var font = new XFont("Arial", 96, XFontStyleEx.Bold);
        g.DrawString("ENTWURF", font, new XSolidBrush(XColor.FromArgb(70, 200, 0, 0)),
            new XRect(center.X - 400, center.Y - 60, 800, 120), XStringFormats.Center);
        g.Restore(state);
    }

    /// <summary>
    /// „Lieferanschrift: Name, Straße, PLZ Ort[, Land]“, wenn eine Lieferanschrift angegeben ist und von der
    /// Rechnungsanschrift abweicht; sonst <c>null</c>. Das Land steht wie im Anschriftfeld nur bei Abweichung vom
    /// Land der Absendefirma.
    /// </summary>
    internal static string? DeliveryLine(Invoice inv, SenderCompany sender)
    {
        if (inv.DeliveryAddress is not { } d) return null;
        var a = inv.Recipient.Address;
        static bool Same(string? x, string? y) => string.Equals((x ?? "").Trim(), (y ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        if (Same(d.Name, a.Name) && Same(d.Street, a.Street) && Same(d.Postcode, a.Postcode) && Same(d.City, a.City)
            && Same(d.CountryCode, a.CountryCode)) return null;

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(d.Name)) parts.Add(d.Name.Trim());
        if (!string.IsNullOrWhiteSpace(d.Street)) parts.Add(d.Street.Trim());
        var place = $"{d.Postcode} {d.City}".Trim();
        if (place.Length > 0) parts.Add(place);
        if (!string.IsNullOrWhiteSpace(d.CountryCode) && !Same(d.CountryCode, sender.Address.CountryCode))
            parts.Add(Countries.GermanName(d.CountryCode.Trim().ToUpperInvariant()));
        return parts.Count == 0 ? null : "Lieferanschrift: " + string.Join(", ", parts);
    }

    private static double Max(params double[] values) => values.Max();

    // ------------------------------------------------------------------ Formatierung

    internal static string Title(Invoice inv) => CorrectionTexts.Title(inv);
    private static string Date(DateOnly d) => d.ToString("dd.MM.yyyy", De);
    private static string Euro(decimal v) => v.ToString("N2", De) + " €";
    private static string Price(decimal v) => v.ToString("#,##0.00##", De) + " €";
    private static string Qty(decimal v) => v.ToString("#,##0.####", De);

    /// <summary>Menge mit Einheit, z. B. „25 Tsd. Stk“; unbekannte Einheit → ihr Schlüssel (statt leer).</summary>
    internal static string QuantityText(InvoiceLine line) =>
        $"{Qty(line.Quantity)} {Units.Find(line.UnitKey)?.Label ?? line.UnitKey}".TrimEnd();
}

/// <summary>Zeichnen in Millimetern mit Zeilenumbruch.</summary>
internal sealed class PageWriter
{
    private const double PtPerMm = 72.0 / 25.4;
    private readonly XGraphics _g;

    public PageWriter(XGraphics g, LayoutConfig layout)
    {
        _g = g;
        var size = layout.FontSize;
        Regular = new XFont(layout.FontFamily, size);
        Bold = new XFont(layout.FontFamily, size, XFontStyleEx.Bold);
        Small = new XFont(layout.FontFamily, size - 1.5);
        SmallBold = new XFont(layout.FontFamily, size - 1.5, XFontStyleEx.Bold);
        Title = new XFont(layout.FontFamily, size + 5, XFontStyleEx.Bold);
    }

    public XFont Regular { get; }
    public XFont Bold { get; }
    public XFont Small { get; }
    public XFont SmallBold { get; }
    public XFont Title { get; }

    public double LineHeight(XFont f) => f.GetHeight() / PtPerMm;

    /// <summary>Schreibt (umbrechenden) Text ab Oberkante y; liefert die verbrauchte Höhe in mm.</summary>
    public double Text(string text, XFont font, double xMm, double yMm, double widthMm, XStringAlignment align = XStringAlignment.Near)
    {
        var lines = Wrap(text, font, widthMm);
        var lh = LineHeight(font);
        var format = new XStringFormat { Alignment = align, LineAlignment = XLineAlignment.Near };
        for (int i = 0; i < lines.Count; i++)
        {
            var rect = new XRect(xMm * PtPerMm, (yMm + i * lh) * PtPerMm, widthMm * PtPerMm, lh * PtPerMm);
            _g.DrawString(lines[i], font, XBrushes.Black, rect, format);
        }
        return lines.Count * lh;
    }

    public void Line(double x1, double y1, double x2, double y2, double widthPt) =>
        _g.DrawLine(new XPen(XColors.Gray, widthPt), x1 * PtPerMm, y1 * PtPerMm, x2 * PtPerMm, y2 * PtPerMm);

    public List<string> Wrap(string text, XFont font, double widthMm)
    {
        var maxPt = widthMm * PtPerMm;
        var result = new List<string>();
        foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
            var words = paragraph.Split(' ');
            var current = "";
            foreach (var word in words)
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (_g.MeasureString(candidate, font).Width <= maxPt || current.Length == 0 && !TooWide(word))
                {
                    current = candidate;
                    continue;
                }
                if (current.Length > 0) result.Add(current);
                current = word;
                // Überlange Wörter hart umbrechen
                while (TooWide(current))
                {
                    int n = current.Length - 1;
                    while (n > 1 && _g.MeasureString(current[..n], font).Width > maxPt) n--;
                    result.Add(current[..n]);
                    current = current[n..];
                }
            }
            result.Add(current);
        }
        return result;

        bool TooWide(string s) => _g.MeasureString(s, font).Width > maxPt;
    }
}

internal static class Countries
{
    private static readonly Dictionary<string, string> Names = new()
    {
        ["AT"] = "Österreich", ["BE"] = "Belgien", ["BG"] = "Bulgarien", ["CH"] = "Schweiz", ["CY"] = "Zypern",
        ["CZ"] = "Tschechien", ["DE"] = "Deutschland", ["DK"] = "Dänemark", ["EE"] = "Estland", ["ES"] = "Spanien",
        ["FI"] = "Finnland", ["FR"] = "Frankreich", ["GB"] = "Vereinigtes Königreich", ["GR"] = "Griechenland",
        ["HR"] = "Kroatien", ["HU"] = "Ungarn", ["IE"] = "Irland", ["IT"] = "Italien", ["LI"] = "Liechtenstein",
        ["LT"] = "Litauen", ["LU"] = "Luxemburg", ["LV"] = "Lettland", ["MT"] = "Malta", ["NL"] = "Niederlande",
        ["NO"] = "Norwegen", ["PL"] = "Polen", ["PT"] = "Portugal", ["RO"] = "Rumänien", ["SE"] = "Schweden",
        ["SI"] = "Slowenien", ["SK"] = "Slowakei", ["US"] = "Vereinigte Staaten",
    };

    public static string GermanName(string code) => Names.TryGetValue(code, out var n) ? n : code;
}
