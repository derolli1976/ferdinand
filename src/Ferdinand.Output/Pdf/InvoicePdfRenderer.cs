using System.Globalization;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Output.Layout;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using static Ferdinand.Output.Pdf.PdfUnits;

namespace Ferdinand.Output.Pdf;

/// <param name="Demo">Demo-Modus: Wasserzeichen „DEMO“ unter dem Inhalt (auch auf finalisierten Rechnungen).</param>
public sealed record RenderRequest(
    Invoice Invoice, SenderCompany Sender, InvoiceCalculation Calculation,
    byte[]? TemplatePdf, LayoutConfig Layout, bool Draft, bool Demo = false);

/// <summary>Tatsächliche Unterkanten der gezeichneten Blöcke in mm (für den Layout-Editor und Überlappungsprüfung).</summary>
public sealed record BlockExtents(double SenderLineBottom, double AddressBottom, double InfoBottom, double ContentBottom);

/// <summary>Ergebnis des Zeichnens: PDF und Layoutbefunde.</summary>
/// <param name="Notes">Hinweise, die das Finalisieren nicht verhindern (z. B. Briefbogen nicht A4).</param>
/// <param name="Overlaps">Meldungen zu überlappenden Blöcken – verhindern das Finalisieren.</param>
/// <param name="OverflowMessage">Inhalt überschreitet <see cref="LayoutConfig.BodyBottom"/> – verhindert das Finalisieren.</param>
/// <param name="Extents">Gemessene Unterkanten der Blöcke.</param>
/// <param name="TooWideAmounts">Meldungen zu Beträgen, die nicht in ihre Spalte passen – verhindern das Finalisieren.</param>
public sealed record RenderResult(byte[] Pdf, IReadOnlyList<string> Notes, IReadOnlyList<string> Overlaps,
    string? OverflowMessage, BlockExtents Extents, IReadOnlyList<string>? TooWideAmounts = null)
{
    public bool Overflow => OverflowMessage is not null;

    /// <summary>Layoutprobleme, die das Finalisieren verhindern: Überlappungen, zu breite Beträge und Überlauf.</summary>
    public IReadOnlyList<string> Blocking { get; } =
        [.. Overlaps, .. TooWideAmounts ?? [], .. OverflowMessage is null ? [] : new[] { OverflowMessage }];

    /// <summary>Alle Befunde: Hinweise, dann die blockierenden Probleme.</summary>
    public IReadOnlyList<string> Warnings => [.. Notes, .. Blocking];
}

/// <summary>
/// Zeichnet die Rechnung auf die erste Seite des Briefbogens (einseitig). Zwei Aufbauten (<see cref="LayoutKind"/>):
/// Informationsblock rechts (bisher) und Bezugszeile unter dem Titel.
/// </summary>
public static class InvoicePdfRenderer
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public static RenderResult Render(RenderRequest request)
    {
        FontSetup.Ensure();
        var warnings = new List<string>();
        var inv = request.Invoice;
        // Fehlt die eingestellte Schrift auf diesem Rechner, nicht still ausweichen (Hinweis nach dem Finalisieren)
        if (PdfSharp.Fonts.GlobalFontSettings.FontResolver is WindowsFontResolver fonts
            && fonts.SubstituteFor(request.Layout.FontFamily) is { } substitute)
            warnings.Add($"Die Schrift „{request.Layout.FontFamily}“ ist auf diesem Rechner nicht vorhanden – verwendet wurde „{substitute}“.");

        var doc = new PdfDocument();
        doc.Info.Title = $"{Title(inv)} {inv.Number}".Trim();
        doc.Info.Author = request.Sender.Address.Name;
        doc.Info.Creator = "FERDInAND";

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
        double limit;
        List<string> tooWide;
        using (var g = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append))
        {
            // unter dem Inhalt und deckend (ohne Transparenz) – bleibt PDF/A-tauglich und verdeckt keinen Text
            if (request.Demo)
                Watermarks.DrawDemo(g, page, angle: -40, centerHeight: 0.62, fontSize: 150, boxHeight: 180,
                    caption: inv.DocumentType == DocumentType.Offer ? "Demo-Modus – kein gültiges Angebot" : "Demo-Modus – keine gültige Rechnung");
            var w = new PageWriter(g, request.Layout);
            var (senderBottom, addressBottom, infoBottom) = DrawHeader(w, request);
            double bottom;
            (bottom, limit) = DrawBody(w, request);
            tooWide = w.TooWideAmounts.Select(a =>
                $"Der Betrag „{a}“ passt nicht in seine Spalte. Bitte im Layout die Schrift (Grund- bzw. Endbetrag) verkleinern.").ToList();
            extents = new BlockExtents(senderBottom, addressBottom, infoBottom, bottom);
            if (request.Draft) Watermarks.DrawDraft(g, page);
        }
        var overlaps = CheckOverlaps(request.Layout, extents).ToList();
        var bottomMm = extents.ContentBottom;
        var overflow = bottomMm > limit
            ? $"Der Inhalt reicht bis {bottomMm:0} mm und überschreitet den unteren Rand ({limit:0} mm). " +
              "Bitte Texte kürzen oder das Layout anpassen."
            : null;

        using var output = new MemoryStream();
        doc.Save(output);
        return new RenderResult(output.ToArray(), warnings, overlaps, overflow, extents, tooWide);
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

    // ------------------------------------------------------------------ Angaben (Informationsblock bzw. Bezugszeile)

    /// <summary>Spalte einer Angabe in der Bezugszeile.</summary>
    private enum Slot { Left, Middle, Right }

    private sealed record Entry(string Label, string Value, Slot Slot);

    /// <summary>Angaben zur Rechnung in der Reihenfolge des Informationsblocks (ohne Rechnungsdatum).</summary>
    private static List<Entry> Entries(RenderRequest r)
    {
        var l = r.Layout;
        var labels = l.Labels;
        var inv = r.Invoice;
        var rows = new List<Entry>();
        var isOffer = inv.DocumentType == DocumentType.Offer;
        if (!l.NumberInTitle) rows.Add(new(CorrectionTexts.NumberLabel(inv), inv.Number ?? "(Entwurf)", Slot.Left));
        if (l.ShowCustomerNumber && !string.IsNullOrWhiteSpace(inv.Recipient.CustomerNumber))
            rows.Add(new("Kundennummer", inv.Recipient.CustomerNumber, Slot.Left));
        if (isOffer)
        {
            // Angebot: Gültigkeit statt Leistungsdatum und Fälligkeit
            if (inv.ValidUntil is { } validUntil) rows.Add(new("Gültig bis", Date(validUntil), Slot.Middle));
        }
        else
        {
            if (inv.ServiceDate is { } sd) rows.Add(new(labels.ServiceDate ?? LayoutLabels.DefaultServiceDate, Date(sd), Slot.Middle));
            else if (inv.ServicePeriodStart is { } ps && inv.ServicePeriodEnd is { } pe)
                rows.Add(new("Leistungszeitraum", $"{Date(ps)} – {Date(pe)}", Slot.Middle));
            if (l.ShowDueDate && inv.DueDate is { } due) rows.Add(new("Fällig am", Date(due), Slot.Middle));
        }
        if (!string.IsNullOrWhiteSpace(inv.OrderNumber))
            rows.Add(new(labels.OrderNumber ?? LayoutLabels.DefaultOrderNumber, inv.OrderNumber, Slot.Left));
        if (!string.IsNullOrWhiteSpace(inv.BuyerReference))
            rows.Add(new(labels.BuyerReference ?? LayoutLabels.DefaultBuyerReference, inv.BuyerReference, Slot.Left));
        if (!string.IsNullOrWhiteSpace(inv.SellerOrderReference))
            rows.Add(new(labels.SellerOrderReference ?? LayoutLabels.DefaultSellerOrderReference, inv.SellerOrderReference, Slot.Left));
        if (!isOffer && inv.Offer is { } offer)
            rows.Add(new(labels.OfferReference ?? LayoutLabels.DefaultOfferReference, offer.Number, Slot.Left));
        // Nicht steuerbar (Kategorie O): keine USt-IdNr. des Empfängers – wie im XML (BR-O-02)
        bool notTaxable = inv.Lines.Any(x => x.TaxCategory == TaxCategory.O);
        if (!notTaxable && !string.IsNullOrWhiteSpace(inv.Recipient.VatId)) rows.Add(new("Ihre USt-IdNr.", inv.Recipient.VatId, Slot.Right));
        if (l.PrintSellerTaxId)
        {
            if (!notTaxable && !string.IsNullOrWhiteSpace(r.Sender.VatId))
                rows.Add(new(labels.SellerVatId ?? LayoutLabels.DefaultSellerVatId, r.Sender.VatId, Slot.Right));
            else if (!string.IsNullOrWhiteSpace(r.Sender.TaxNumber)) rows.Add(new("Unsere Steuernr.", r.Sender.TaxNumber, Slot.Right));
        }
        return rows;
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
        if (!string.IsNullOrWhiteSpace(contact))
            lines.Add((l.Labels.ContactPrefix ?? LayoutLabels.DefaultContactPrefix) is { Length: > 0 } prefix ? $"{prefix} {contact}" : contact);
        lines.Add(a.Street);
        lines.Add($"{a.Postcode} {a.City}");
        if (a.CountryCode != s.CountryCode) lines.Add(Countries.GermanName(a.CountryCode).ToUpper(De));
        var y = l.Address.Y;
        foreach (var line in lines) y += w.Text(line, w.Regular, l.Address.X, y, l.Address.Width);
        var addressBottom = y;

        // Bezugszeile: im Informationsblock nur das Datum, rechtsbündig
        if (l.Kind == LayoutKind.ReferenceLine)
            return (senderBottom, addressBottom,
                l.Info.Y + w.Text(InvoiceDate(inv.InvoiceDate, l), w.Regular, l.Info.X, l.Info.Y, l.Info.Width, XStringAlignment.Far));

        // Informationsblock
        var rows = Entries(r);
        rows.Insert(l.NumberInTitle ? 0 : 1, new(CorrectionTexts.DateLabel(inv.DocumentType), InvoiceDate(inv.InvoiceDate, l), Slot.Left));

        var labelWidth = l.Info.Width * 0.42;
        y = l.Info.Y;
        // Zeilenhöhe = höhere der beiden Zellen: Auch die Beschriftung kann umbrechen („Unsere Auftragsnummer“)
        foreach (var (label, value, _) in rows)
            y += Max(w.LineHeight(w.Small), w.Text(label, w.Small, l.Info.X, y, labelWidth),
                w.Text(value, w.SmallBold, l.Info.X + labelWidth, y, l.Info.Width - labelWidth));
        return (senderBottom, addressBottom, y);
    }

    // ------------------------------------------------------------------ Inhalt: Titel, Tabelle, Summen, Texte

    /// <summary>Abstände des Aufbaus „Bezugszeile“ in mm (nach der Vorlage des Kunden).</summary>
    private static class Gap
    {
        public const double TitleToRule = 10.0, RuleToText = 0.8, TextToRule = -0.6, RuleToHeader = 11.3,
            HeaderToRow = 5.3, AfterRow = 0.4, BeforeTotalRule = 4.2, TotalRuleToText = 5.9, TextToDoubleRule = 4.3,
            DoubleRule = 0.7, DoubleRuleToDetails = 5.3;
    }

    /// <returns>Unterkante des fließenden Inhalts und die Grenze, die er nicht überschreiten darf (mm).</returns>
    private static (double Bottom, double Limit) DrawBody(PageWriter w, RenderRequest r)
    {
        var inv = r.Invoice;
        var calc = r.Calculation;
        var l = r.Layout;
        var labels = l.Labels;
        var refLine = l.Kind == LayoutKind.ReferenceLine;
        var b = l.Body;
        double x = b.X, width = b.Width, y = b.Y;

        y += DrawTitle(w, r, x, y, width);
        if (inv.Kind == InvoiceKind.Correction && !string.IsNullOrWhiteSpace(inv.CorrectedInvoiceNumber))
        {
            var refDate = inv.CorrectedInvoiceDate is { } d ? $" vom {Date(d)}" : "";
            y += w.Text($"zu Rechnung Nr. {inv.CorrectedInvoiceNumber}{refDate}", w.Regular, x, y, width);
        }
        if (refLine) y = DrawReferenceLine(w, r, x, y, width) + Gap.RuleToHeader;
        else y += 4;
        // Angebot: Einleitung über den Positionen
        if (!string.IsNullOrWhiteSpace(inv.IntroText))
            y += w.Text(inv.IntroText.Trim(), w.Regular, x, y, width) + 4;
        if (l.ShowPriceNote && inv.Lines.Any(line => line.TaxCategory == TaxCategory.S))
        {
            y += w.Text(PriceTexts.TableNote(inv.PriceMode), w.Small, x, y, width);
            y += 1;
        }

        // Spalten (mm): Pos | Bezeichnung | Menge+Einheit | USt | Einzelpreis | Gesamt
        // Die USt-Spalte fehlt nur bei einheitlichem Steuersatz – sonst wäre nicht erkennbar, welcher Satz wofür gilt
        bool taxColumn = ShowsTaxColumn(l, inv);
        var (cPos, cQty, cTax, cPrice, cTotal) = l.ColumnWidths(taxColumn);
        double cDesc = width - cPos - cQty - cTax - cPrice - cTotal;
        double xPos = x, xDesc = x + cPos, xQty = xDesc + cDesc, xTax = xQty + cQty, xPrice = xTax + cTax, xTotal = xPrice + cPrice;

        // Zeilenhöhe = höchste Zelle (Kopfzeile und Menge können bei großer Schrift umbrechen, Beträge nie)
        var hf = refLine ? w.Small : w.Bold;
        var nameHeader = labels.NameHeader ?? LayoutLabels.DefaultNameHeader;
        var headerHeight = Max(
            w.LineHeight(hf),
            // ohne Überschrift der Bezeichnung darf „Position“ in deren Spalte reichen
            w.Text(labels.PositionHeader ?? LayoutLabels.DefaultPositionHeader, hf, xPos, y, nameHeader.Length == 0 ? cPos + cDesc : cPos),
            nameHeader.Length == 0 ? 0 : w.Text(nameHeader, hf, xDesc, y, cDesc),
            w.Text(labels.QuantityHeader ?? LayoutLabels.DefaultQuantityHeader, hf, xQty, y, cQty - 2, XStringAlignment.Far),
            taxColumn ? w.Text(labels.TaxHeader ?? LayoutLabels.DefaultTaxHeader, hf, xTax, y, cTax, XStringAlignment.Far) : 0,
            w.Text(labels.UnitPriceHeader ?? PriceTexts.UnitPriceHeader(inv.PriceMode), hf, xPrice, y, cPrice, XStringAlignment.Far),
            w.Text(labels.TotalHeader ?? LayoutLabels.DefaultTotalHeader, hf, xTotal, y, cTotal, XStringAlignment.Far));
        if (refLine) y += headerHeight + Gap.HeaderToRow;
        else
        {
            y += headerHeight + 1;
            w.Line(x, y, x + width, y, 0.6);
            y += 1.5;
        }

        var nameFont = l.BoldItemName ? w.Bold : w.Regular;
        for (int i = 0; i < inv.Lines.Count; i++)
        {
            var line = inv.Lines[i];
            var lc = calc.Lines[i];
            var rowTop = y;

            var cells = Max(
                w.LineHeight(w.Regular),
                w.Text($"{i + 1}", w.Regular, xPos, y, cPos),
                w.Text(QuantityText(line, l), w.Regular, xQty, y, cQty - 2, XStringAlignment.Far),
                taxColumn ? w.Text(line.TaxCategory == TaxCategory.S ? $"{line.TaxRate.ToString("0.##", De)} %" : "0 %", w.Regular, xTax, y, cTax, XStringAlignment.Far) : 0,
                w.Amount(Price(line.UnitPrice, l), w.Regular, xPrice, y, cPrice),
                w.Amount(Euro(lc.Amount, l), w.Regular, xTotal, y, cTotal));

            var descY = rowTop + w.Text(line.Name, nameFont, xDesc, rowTop, cDesc - 2);
            if (!string.IsNullOrWhiteSpace(line.Description))
                descY += w.Text(line.Description.Trim(), w.Regular, xDesc, descY, cDesc - 2);

            if (refLine) y = Math.Max(descY, rowTop + cells) + Gap.AfterRow;
            else
            {
                y = Math.Max(descY, rowTop + cells) + 1.5;
                w.Line(x, y, x + width, y, 0.25);
                y += 1.5;
            }
        }

        // Abweichende Lieferanschrift direkt unter den Positionen (gehört zu den Leistungen, nicht ins Anschriftfeld)
        if (DeliveryLine(inv, r.Sender) is { } delivery)
        {
            y += 1;
            y += w.Text(delivery, w.Regular, x, y, width);
        }

        var totals = TotalsBlock.Lines(inv, calc).Select(t => t with { Label = TotalLabel(t, inv, calc, labels) }).ToList();
        var detailFont = l.SmallTotalDetails ? w.Small : w.Regular;
        if (refLine)
        {
            // Endbetrag über die volle Breite zwischen einfacher und doppelter Linie, Einzelheiten klein darunter
            var final = totals.Single(t => t.Kind == TotalLineKind.Final);
            double ruleX = xTotal + cTotal * 0.2;
            y += Gap.BeforeTotalRule;
            w.Line(ruleX, y, x + width, y, 0.4);
            y += Gap.TotalRuleToText;
            y += Max(w.Text(final.Label, w.Total, xDesc, y, xTotal - xDesc - 2), w.Amount(Euro(final.Amount, l), w.Total, xTotal, y, cTotal));
            y += Gap.TextToDoubleRule;
            w.Line(ruleX, y, x + width, y, 0.4);
            w.Line(ruleX, y + Gap.DoubleRule, x + width, y + Gap.DoubleRule, 0.4);
            y += Gap.DoubleRule + Gap.DoubleRuleToDetails;
            // Nettobetrag zuerst, dann Steuer (bzw. Summe und Rundung)
            foreach (var line in totals.Where(t => t.Kind == TotalLineKind.Net).Concat(totals.Where(t => t.Kind is not (TotalLineKind.Net or TotalLineKind.Final))))
                y += Max(w.Text(line.Label, detailFont, xDesc, y, xPrice + cPrice - xDesc, XStringAlignment.Far),
                    w.Amount(Euro(line.Amount, l), detailFont, xTotal, y, cTotal));
        }
        else
        {
            // Summenblock (rechtsbündig)
            y += 2;
            double totalsWidth = Math.Min(90, width);
            double tx = x + width - totalsWidth, labelW = totalsWidth - cTotal;
            foreach (var line in totals)
            {
                if (line.LineAbove) { w.Line(tx, y, x + width, y, 0.4); y += 1; }
                var f = line.Kind == TotalLineKind.Final ? w.Total : detailFont;
                y += Max(w.Text(line.Label, f, tx, y, labelW), w.Amount(Euro(line.Amount, l), f, tx + labelW, y, cTotal)) + 0.5;
            }
        }

        // Hinweise zu Steuerbefreiungen (Pflichtangabe, BT-120)
        y += 3;
        foreach (var t in calc.TaxBreakdowns.Where(t => t.Category != TaxCategory.S && !string.IsNullOrWhiteSpace(t.ExemptionReason)))
            y += w.Text($"Hinweis: {t.ExemptionReason}", w.Regular, x, y, width) + 1;

        var limit = l.BodyBottom;
        if (!string.IsNullOrWhiteSpace(inv.PaymentTerms))
        {
            if (l.PaymentTermsAtBottom)
            {
                // am unteren Rand: Unterkante = untere Grenze; der übrige Inhalt muss darüber enden
                var terms = inv.PaymentTerms.Trim();
                var top = l.BodyBottom - w.Height(terms, w.Small, width);
                w.Text(terms, w.Small, x, top, width);
                limit = top - 2;
            }
            else
            {
                y += 2;
                y += w.Text(inv.PaymentTerms.Trim(), w.Regular, x, y, width);
            }
        }
        if (!string.IsNullOrWhiteSpace(inv.FreeText))
        {
            y += 3;
            y += w.Text(inv.FreeText.Trim(), w.Regular, x, y, width);
        }
        return (y, limit);
    }

    /// <summary>Titel, ggf. mit Belegnummer dahinter (ab dem Einzug, mindestens hinter dem Titel); liefert die Höhe.</summary>
    private static double DrawTitle(PageWriter w, RenderRequest r, double x, double y, double width)
    {
        var l = r.Layout;
        var title = Title(r.Invoice);
        if (l.TitleUppercase) title = title.ToUpper(De);
        if (!l.NumberInTitle) return w.Text(title, w.Title, x, y, width, brush: w.TitleBrush);

        var number = r.Invoice.Number ?? "(Entwurf)";
        var numberX = Math.Max(l.ValueIndent, w.Width(title, w.Title) + 3);
        if (numberX + w.Width(number, w.Title) > width)
            return w.Text($"{title} {number}", w.Title, x, y, width, brush: w.TitleBrush);
        return Math.Max(w.Text(title, w.Title, x, y, numberX, brush: w.TitleBrush),
            w.Text(number, w.Title, x + numberX, y, width - numberX, brush: w.TitleBrush));
    }

    /// <summary>
    /// Bezugszeile zwischen zwei Linien: links Bezeichnung und Wert (Wert ab dem Einzug), in der Mitte „Bezeichnung: Wert“,
    /// rechts rechtsbündig und unten ausgerichtet die Steuernummern. Liefert die Unterkante der unteren Linie.
    /// </summary>
    private static double DrawReferenceLine(PageWriter w, RenderRequest r, double x, double y, double width)
    {
        var l = r.Layout;
        var entries = Entries(r);
        y += Gap.TitleToRule;
        w.Line(x, y, x + width, y, 0.4);
        if (entries.Count == 0) return y;

        var left = entries.Where(e => e.Slot == Slot.Left).ToList();
        var middle = entries.Where(e => e.Slot == Slot.Middle).ToList();
        var right = entries.Where(e => e.Slot == Slot.Right).ToList();
        int rows = Math.Max(left.Count, Math.Max(middle.Count, right.Count));
        double xMiddle = x + width * 0.413, xRight = x + width * 0.72;
        double indent = Math.Min(l.ValueIndent, xMiddle - x - 10);

        y += Gap.RuleToText;
        for (int i = 0; i < rows; i++)
        {
            var h = w.LineHeight(w.Small);
            if (i < left.Count)
                h = Max(h, w.Text(left[i].Label + ":", w.Small, x, y, indent - 1),
                    w.Text(left[i].Value, w.Small, x + indent, y, xMiddle - x - indent - 2));
            if (i < middle.Count)
                h = Math.Max(h, w.Text($"{middle[i].Label}: {middle[i].Value}", w.Small, xMiddle, y, xRight - xMiddle - 2));
            if (i - (rows - right.Count) is var j and >= 0)
                h = Math.Max(h, w.Text($"{right[j].Label} {right[j].Value}", w.Small, xRight, y, x + width - xRight, XStringAlignment.Far));
            y += h;
        }
        y += Gap.TextToRule;
        w.Line(x, y, x + width, y, 0.4);
        return y;
    }

    /// <summary>Beschriftung einer Summenzeile nach den Beschriftungen der Absendefirma.</summary>
    internal static string TotalLabel(TotalLine line, Invoice inv, InvoiceCalculation calc, LayoutLabels labels)
    {
        switch (line.Kind)
        {
            case TotalLineKind.Net when labels.NetTotal is { } net:
                return net;
            case TotalLineKind.Tax when labels.TaxLine is { } tax && line.Rate is { } rate:
                return tax.Replace(LayoutLabels.RatePlaceholder, rate.ToString("0.##", De), StringComparison.Ordinal);
            case TotalLineKind.Final when labels.GrandTotal is { } total:
                // nur bei einer Rechnung mit genau einem Steuersatz und ohne Rundung – sonst stimmte der Text nicht
                var rates = inv.Lines.Select(x => x.TaxCategory == TaxCategory.S ? (decimal?)x.TaxRate : null).Distinct().ToList();
                if (inv.DocumentType == DocumentType.Offer || inv.Kind == InvoiceKind.Correction || calc.RoundingAmount != 0m
                    || rates is not [{ } single]) return line.Label;
                return total.Replace(LayoutLabels.RatePlaceholder, single.ToString("0.##", De), StringComparison.Ordinal);
            default:
                return line.Label;
        }
    }

    /// <summary>
    /// Spalte USt zeigen: wie eingestellt, aber immer, wenn die Positionen verschiedene Steuerkategorien oder -sätze
    /// haben – sonst wäre nicht erkennbar, welcher Satz für welche Position gilt.
    /// </summary>
    internal static bool ShowsTaxColumn(LayoutConfig l, Invoice inv) =>
        l.ShowTaxColumn || inv.Lines.Select(x => (x.TaxCategory, x.TaxCategory == TaxCategory.S ? x.TaxRate : 0m)).Distinct().Count() > 1;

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
        if (Same(d.Name, a.Name) && Same(d.Line2, a.Line2) && Same(d.Street, a.Street) && Same(d.Postcode, a.Postcode)
            && Same(d.City, a.City) && Same(d.CountryCode, a.CountryCode)) return null;

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(d.Name)) parts.Add(d.Name.Trim());
        if (!string.IsNullOrWhiteSpace(d.Line2)) parts.Add(d.Line2.Trim());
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
    /// <summary>Rechnungsdatum, wahlweise ausgeschrieben („10. Januar 2025“).</summary>
    internal static string InvoiceDate(DateOnly d, LayoutConfig l) => l.LongDate ? d.ToString("d. MMMM yyyy", De) : Date(d);
    internal static string Euro(decimal v, LayoutConfig l) => v.ToString("N2", De) + " " + l.Currency;
    private static string Price(decimal v, LayoutConfig l) => v.ToString("#,##0.00##", De) + " " + l.Currency;
    private static string Qty(decimal v) => v.ToString("#,##0.####", De);

    /// <summary>Menge mit Einheit, z. B. „25 Tsd. Stk“; unbekannte Einheit → ihr Schlüssel (statt leer).</summary>
    internal static string QuantityText(InvoiceLine line) =>
        $"{Qty(line.Quantity)} {Units.Find(line.UnitKey)?.Label ?? line.UnitKey}".TrimEnd();

    /// <summary>Wie <see cref="QuantityText(InvoiceLine)"/>; „1000 Stück“ wahlweise als Stückzahl ohne Einheit („57.556“).</summary>
    internal static string QuantityText(InvoiceLine line, LayoutConfig l) =>
        l.QuantityInPieces && line.UnitKey == Units.Thousand.Key ? Qty(line.Quantity * Units.Thousand.Factor) : QuantityText(line);
}

/// <summary>Zeichnen in Millimetern mit Zeilenumbruch.</summary>
internal sealed class PageWriter
{
    private readonly XGraphics _g;
    private readonly double _spacing;
    private readonly XColor _lineColor;

    public PageWriter(XGraphics g, LayoutConfig layout)
    {
        _g = g;
        var size = layout.FontSize;
        Regular = new XFont(layout.FontFamily, size);
        Bold = new XFont(layout.FontFamily, size, XFontStyleEx.Bold);
        Small = new XFont(layout.FontFamily, layout.EffectiveSmallFontSize);
        SmallBold = new XFont(layout.FontFamily, layout.EffectiveSmallFontSize, XFontStyleEx.Bold);
        Title = new XFont(layout.FontFamily, layout.EffectiveTitleFontSize, XFontStyleEx.Bold);
        Total = new XFont(layout.FontFamily, layout.EffectiveTotalFontSize, layout.TotalBold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
        TitleBrush = layout.TitleColor is { } c ? new XSolidBrush(ParseColor(c)) : XBrushes.Black;
        _lineColor = layout.LineColor is { } lc ? ParseColor(lc) : XColors.Gray;
        _spacing = layout.LineSpacing;
    }

    public XFont Regular { get; }
    public XFont Bold { get; }
    public XFont Small { get; }
    public XFont SmallBold { get; }
    public XFont Title { get; }
    /// <summary>Endbetrag im Summenblock.</summary>
    public XFont Total { get; }
    public XBrush TitleBrush { get; }

    private static XColor ParseColor(string hex) => XColor.FromArgb(
        int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    public double LineHeight(XFont f) => f.GetHeight() / PtPerMm * _spacing;

    /// <summary>Breite eines Texts in mm (ohne Umbruch).</summary>
    public double Width(string text, XFont font) => _g.MeasureString(text, font).Width / PtPerMm;

    /// <summary>Höhe, die <see cref="Text"/> für den Text brauchen würde, ohne zu zeichnen.</summary>
    public double Height(string text, XFont font, double widthMm) => Wrap(text, font, widthMm).Count * LineHeight(font);

    /// <summary>Schreibt (umbrechenden) Text ab Oberkante y; liefert die verbrauchte Höhe in mm.</summary>
    public double Text(string text, XFont font, double xMm, double yMm, double widthMm, XStringAlignment align = XStringAlignment.Near,
        XBrush? brush = null)
    {
        var lines = Wrap(text, font, widthMm);
        var lh = LineHeight(font);
        var format = new XStringFormat { Alignment = align, LineAlignment = XLineAlignment.Near };
        for (int i = 0; i < lines.Count; i++)
        {
            var rect = new XRect(xMm * PtPerMm, (yMm + i * lh) * PtPerMm, widthMm * PtPerMm, lh * PtPerMm);
            _g.DrawString(lines[i], font, brush ?? XBrushes.Black, rect, format);
        }
        return lines.Count * lh;
    }

    /// <summary>Beträge, die breiter sind als ihre Spalte (in der Reihenfolge des Zeichnens, ohne Wiederholung).</summary>
    public List<string> TooWideAmounts { get; } = [];

    /// <summary>
    /// Schreibt einen Betrag rechtsbündig in eine Zeile – nie umbrochen (eine Zahl über zwei Zeilen ist missverständlich).
    /// Ist er breiter als die Spalte, ragt er nach links hinaus und wird in <see cref="TooWideAmounts"/> gemeldet.
    /// </summary>
    public double Amount(string text, XFont font, double xMm, double yMm, double widthMm)
    {
        if (Width(text, font) > widthMm && !TooWideAmounts.Contains(text)) TooWideAmounts.Add(text);
        var lh = LineHeight(font);
        var format = new XStringFormat { Alignment = XStringAlignment.Far, LineAlignment = XLineAlignment.Near };
        _g.DrawString(text, font, XBrushes.Black, new XRect(xMm * PtPerMm, yMm * PtPerMm, widthMm * PtPerMm, lh * PtPerMm), format);
        return lh;
    }

    public void Line(double x1, double y1, double x2, double y2, double widthPt) =>
        _g.DrawLine(new XPen(_lineColor, widthPt), x1 * PtPerMm, y1 * PtPerMm, x2 * PtPerMm, y2 * PtPerMm);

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
                // Überlange Wörter hart umbrechen; ein einzelnes Zeichen bleibt stehen, auch wenn es breiter ist als die
                // Spalte (sonst entstünden endlos leere Zeilen)
                while (current.Length > 1 && TooWide(current))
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
