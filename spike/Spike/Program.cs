// Phase-0-Spike: Briefbogen -> Overlay -> ZUGFeRD PDF/A-3 (EN 16931) -> Validierung mit Mustang
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using s2industries.ZUGFeRD;
using s2industries.ZUGFeRD.PDF;

GlobalFontSettings.FontResolver = new WinFontResolver();

var outDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../out"));
Directory.CreateDirectory(outDir);

// Optional: Pfad zu einem vorhandenen Briefbogen als erstes Argument
var letterhead = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(outDir, "briefbogen.pdf");
if (args.Length == 0) CreateLetterhead(letterhead);

// Testfälle
var cases = new List<SpikeCase>
{
    // Rundungsfall 1,22 brutto 19 %
    new("T1_rundung_122", InvoiceType.Invoice, [new("Kleinteil", "Testposition\nzweite Zeile", 1m, Unit.Stueck, 1.22m, TaxCategoryCodes.S, 19m)]),
    // Rundungsfall 0,03 brutto
    new("T2_rundung_003", InvoiceType.Invoice, [new("Mini", "", 1m, Unit.Stueck, 0.03m, TaxCategoryCodes.S, 19m)]),
    // Gemischt 19/7 + 1000 Stück
    new("T3_gemischt_tsd", InvoiceType.Invoice, [
        new("Etiketten", "Format 50x30 mm\nweiß, permanent haftend", 25m, Unit.Tausend, 12.50m, TaxCategoryCodes.S, 19m),
        new("Fachbuch", "Druckausgabe", 3m, Unit.Stueck, 24.99m, TaxCategoryCodes.S, 7m),
        new("Montage", "Vor-Ort-Service", 2.5m, Unit.Stunde, 89.25m, TaxCategoryCodes.S, 19m)]),
    // Reverse Charge
    new("T4_reverse_charge", InvoiceType.Invoice, [new("Bauleistung", "Montage gem. Angebot", 1m, Unit.Pauschal, 1500m, TaxCategoryCodes.AE, 0m)], BuyerVat: "DE123456789"),
    // Innergemeinschaftliche Lieferung
    new("T5_igl", InvoiceType.Invoice, [new("Etiketten", "Lieferung nach AT", 10m, Unit.Tausend, 9.90m, TaxCategoryCodes.K, 0m)], BuyerVat: "ATU12345678", BuyerCountry: CountryCodes.AT),
    // Gutschrift/Storno (381) mit Bezug
    new("T6_gutschrift_381", InvoiceType.CreditNote, [new("Etiketten", "Storno zu RE-2026-0001", 25m, Unit.Tausend, 12.50m, TaxCategoryCodes.S, 19m)], RefInvoice: "RE-2026-0001"),
    // Steuerfrei (E), z. B. § 4 Nr. 21 UStG
    new("T7_steuerfrei_E", InvoiceType.Invoice, [new("Schulung", "Berufliche Fortbildung", 1m, Unit.Pauschal, 800m, TaxCategoryCodes.E, 0m)]),
    // Ausfuhr Drittland (G)
    new("T8_export_G", InvoiceType.Invoice, [new("Etiketten", "Lieferung in die Schweiz", 5m, Unit.Tausend, 11m, TaxCategoryCodes.G, 0m)], BuyerVat: "CHE123456789", BuyerCountry: CountryCodes.CH),
    // Nicht steuerbar (O) – keine USt-IdNr. Verkäufer/Käufer
    new("T9_nicht_steuerbar_O", InvoiceType.Invoice, [new("Schadenersatz", "Pauschale Entschädigung", 1m, Unit.Pauschal, 250m, TaxCategoryCodes.O, 0m)]),
    // Gemischt S + E
    new("T10_gemischt_S_E", InvoiceType.Invoice, [
        new("Etiketten", "", 2m, Unit.Tausend, 12.50m, TaxCategoryCodes.S, 19m),
        new("Schulung", "Fortbildung", 1m, Unit.Pauschal, 300m, TaxCategoryCodes.E, 0m)]),
    // Kleinstpreise / Bruchmengen: Preisbasis wird vom Rechenkern erhöht
    new("T11_kleinstpreis_12500", InvoiceType.Invoice, [new("Kleinteil", "Einzelstück", 12_500m, Unit.Stueck, 0.0279m, TaxCategoryCodes.S, 19m)]),
    new("T12_kg_bruch", InvoiceType.Invoice, [new("Granulat", "lose", 2.345m, Unit.Kg, 9.99m, TaxCategoryCodes.S, 19m)]),
    new("T13_kleinstpreis_99999", InvoiceType.Invoice, [
        new("Nieten", "", 99_999m, Unit.Stueck, 0.0013m, TaxCategoryCodes.S, 19m),
        new("Granulat", "", 0.333m, Unit.Kg, 1234.56m, TaxCategoryCodes.S, 7m),
        new("Etiketten", "", 0.5m, Unit.Tausend, 12.50m, TaxCategoryCodes.S, 19m)]),
};

var only = Environment.GetEnvironmentVariable("SPIKE_ONLY");
foreach (var c in cases.Where(c => only == null || c.Name.StartsWith(only)))
{
    foreach (var mode in new[] { RoundingMode.Core })
    {
        var calc = mode == RoundingMode.Core ? CoreAdapter.Compute(c.Lines) : Calculator.Compute(c.Lines, mode);
        var visual = Path.Combine(outDir, $"{c.Name}_{mode}_visual.pdf");
        RenderOverlay(letterhead, visual, c, calc);
        SanitizeForPdfA(visual);
        var desc = BuildDescriptor(c, calc);
        var target = Path.Combine(outDir, $"{c.Name}_{mode}.pdf");
        InvoicePdfProcessor.SaveToPdf(target, ZUGFeRDVersion.Version23, Profile.Comfort, ZUGFeRDFormats.CII, visual, desc);
        desc.Save(Path.ChangeExtension(target, ".xml"), ZUGFeRDVersion.Version23, Profile.Comfort);
        Console.WriteLine($"{c.Name,-22} {mode,-9} gross={calc.GrossTotal,8} net={calc.NetTotal,8} tax={calc.TaxTotal,7} grand={calc.GrandTotal,8} rnd={calc.Rounding,5} due={calc.Due,8}");
    }
}

// ---------------------------------------------------------------------------------------------

static void CreateLetterhead(string path)
{
    var doc = new PdfDocument();
    var page = doc.AddPage(); page.Size = PdfSharp.PageSize.A4;
    using var g = XGraphics.FromPdfPage(page);
    var mm = (double v) => XUnit.FromMillimeter(v).Point;
    g.DrawRectangle(new XSolidBrush(XColor.FromArgb(0, 70, 140)), mm(150), mm(12), mm(45), mm(18));
    g.DrawString("MUSTER GRUPPE", new XFont("Arial", 11, XFontStyleEx.Bold), XBrushes.White, new XRect(mm(150), mm(12), mm(45), mm(18)), XStringFormats.Center);
    g.DrawLine(new XPen(XColor.FromArgb(0, 70, 140), 0.8), mm(20), mm(272), mm(190), mm(272));
    var f = new XFont("Arial", 7);
    g.DrawString("Muster Handels GmbH · Musterstraße 1 · 12345 Musterstadt · HRB 12345 AG Musterstadt", f, XBrushes.Gray, mm(20), mm(277));
    g.DrawString("USt-IdNr. DE999999999 · IBAN DE02 1203 0000 0000 2020 51 · BIC BYLADEM1001", f, XBrushes.Gray, mm(20), mm(281));
    doc.Save(path);
}

// PDF/A (ISO 19005-3, 6.2.8): Bilder dürfen kein /Interpolate true haben
static void SanitizeForPdfA(string path)
{
    var doc = PdfReader.Open(path, PdfDocumentOpenMode.Modify);
    int fixedCount = 0;
    foreach (var obj in doc.Internals.GetAllObjects())
        if (obj is PdfDictionary d && d.Elements.GetName("/Subtype") == "/Image" && d.Elements.ContainsKey("/Interpolate"))
        { d.Elements.Remove("/Interpolate"); fixedCount++; }
    doc.Save(path);
    if (fixedCount > 0) Console.WriteLine($"  PDF/A-Bereinigung: {fixedCount} Bild(er) /Interpolate entfernt");
}

static void RenderOverlay(string template, string target, SpikeCase c, CalcResult calc)
{
    var src = PdfReader.Open(template, PdfDocumentOpenMode.Import);
    var doc = new PdfDocument();
    var page = doc.AddPage(src.Pages[0]);
    using var g = XGraphics.FromPdfPage(page);
    var mm = (double v) => XUnit.FromMillimeter(v).Point;
    var f = new XFont("Arial", 9); var fb = new XFont("Arial", 9, XFontStyleEx.Bold); var fs = new XFont("Arial", 7);
    g.DrawString("Muster Handels GmbH · Musterstraße 1 · 12345 Musterstadt", fs, XBrushes.Black, mm(25), mm(50));
    string[] addr = ["Kunde AG", "Frau Beispiel", "Kundenweg 5", "54321 Kundenstadt"];
    for (int i = 0; i < addr.Length; i++) g.DrawString(addr[i], f, XBrushes.Black, mm(25), mm(58 + i * 4.5));
    g.DrawString(c.Type == InvoiceType.CreditNote ? "Gutschrift" : "Rechnung", new XFont("Arial", 14, XFontStyleEx.Bold), XBrushes.Black, mm(25), mm(100));
    g.DrawString($"Nr. {c.Name}   Datum 21.11.2026", f, XBrushes.Black, mm(25), mm(107));
    double y = 120;
    g.DrawString("Pos  Bezeichnung", fb, XBrushes.Black, mm(25), mm(y));
    g.DrawString("Menge", fb, XBrushes.Black, mm(115), mm(y)); g.DrawString("Einzelpreis", fb, XBrushes.Black, mm(140), mm(y)); g.DrawString("Gesamt", fb, XBrushes.Black, mm(172), mm(y));
    y += 6;
    for (int i = 0; i < c.Lines.Count; i++)
    {
        var l = c.Lines[i]; var r = calc.Lines[i];
        g.DrawString($"{i + 1}    {l.Name}", fb, XBrushes.Black, mm(25), mm(y));
        g.DrawString($"{l.Qty:0.###} {Calculator.UnitLabel(l.Unit)}", f, XBrushes.Black, mm(115), mm(y));
        g.DrawString($"{l.GrossPrice:N2} €", f, XBrushes.Black, mm(140), mm(y));
        g.DrawString($"{r.Gross:N2} €", f, XBrushes.Black, mm(172), mm(y));
        foreach (var dl in l.Description.Split('\n', StringSplitOptions.RemoveEmptyEntries)) { y += 4.5; g.DrawString("      " + dl, f, XBrushes.Black, mm(25), mm(y)); }
        y += 7;
    }
    y += 4;
    g.DrawString("Gesamtbetrag brutto", fb, XBrushes.Black, mm(115), mm(y)); g.DrawString($"{calc.Due:N2} €", fb, XBrushes.Black, mm(172), mm(y));
    foreach (var t in calc.Groups)
    {
        y += 5; g.DrawString(t.Category == TaxCategoryCodes.S ? $"darin enthalten {t.Rate:0} % USt" : $"USt 0 % ({t.Category})", f, XBrushes.Black, mm(115), mm(y));
        g.DrawString($"{t.Tax:N2} €", f, XBrushes.Black, mm(172), mm(y));
    }
    y += 5; g.DrawString("Nettobetrag", f, XBrushes.Black, mm(115), mm(y)); g.DrawString($"{calc.NetTotal:N2} €", f, XBrushes.Black, mm(172), mm(y));
    if (calc.Rounding != 0) { y += 5; g.DrawString("Rundungsdifferenz", f, XBrushes.Black, mm(115), mm(y)); g.DrawString($"{calc.Rounding:N2} €", f, XBrushes.Black, mm(172), mm(y)); }
    doc.Save(target);
}

static InvoiceDescriptor BuildDescriptor(SpikeCase c, CalcResult calc)
{
    var d = InvoiceDescriptor.CreateInvoice(c.Name, new DateTime(2026, 11, 21), CurrencyCodes.EUR);
    d.Type = c.Type;
    d.SetSeller("Muster Handels GmbH", "12345", "Musterstadt", "Musterstraße 1", CountryCodes.DE,
        legalOrganization: new LegalOrganization(null, "HRB 12345 AG Musterstadt", "Muster Handels GmbH")); // BT-30
    bool notTaxable = c.Lines.Any(l => l.Cat == TaxCategoryCodes.O);
    // BR-O-02/03: bei "nicht steuerbar" keine USt-IdNr. -> Steuernummer (FC) statt VA
    if (notTaxable) d.AddSellerTaxRegistration("123/456/78901", TaxRegistrationSchemeID.FC);
    else d.AddSellerTaxRegistration("DE999999999", TaxRegistrationSchemeID.VA);
    d.SetSellerContact("Max Muster", emailAddress: "rechnung@example.com", phoneno: "+49 123 4567");
    d.SetSellerElectronicAddress("rechnung@example.com", ElectronicAddressSchemeIdentifiers.ElectronicMailSmtp);
    d.SetBuyer("Kunde AG", "54321", "Kundenstadt", "Kundenweg 5", c.BuyerCountry);
    d.SetBuyerContact("Frau Beispiel");
    d.SetBuyerElectronicAddress("einkauf@example.org", ElectronicAddressSchemeIdentifiers.ElectronicMailSmtp);
    if (c.BuyerVat != null && !notTaxable) d.AddBuyerTaxRegistration(c.BuyerVat, TaxRegistrationSchemeID.VA);
    // BR-IC-12: bei innergemeinschaftlicher Lieferung ist das Lieferland Pflicht
    if (c.Lines.Any(l => l.Cat == TaxCategoryCodes.K))
        d.ShipTo = new Party { Name = "Kunde AG", Postcode = "54321", City = "Kundenstadt", Street = "Kundenweg 5", Country = c.BuyerCountry };
    d.SetBuyerOrderReferenceDocument("BEST-4711");
    d.ReferenceOrderNo = "Projekt X";
    d.ActualDeliveryDate = new DateTime(2026, 11, 20);
    if (c.RefInvoice != null) d.AddInvoiceReferencedDocument(c.RefInvoice, new DateTime(2026, 11, 1));
    d.SetPaymentMeans(PaymentMeansTypeCodes.SEPACreditTransfer, "Überweisung");
    d.AddCreditorFinancialAccount("DE02120300000000202051", "BYLADEM1001", bankName: "Musterbank");
    d.AddTradePaymentTerms("Zahlbar innerhalb 14 Tagen ohne Abzug", new DateTime(2026, 12, 5));
    d.AddNote("Vielen Dank für Ihren Auftrag.");

    for (int i = 0; i < c.Lines.Count; i++)
    {
        var l = c.Lines[i]; var r = calc.Lines[i];
        var basis = r.Basis ?? (l.Unit == Unit.Tausend ? 1000m : 1m);
        var billed = r.Billed ?? l.Qty * (l.Unit == Unit.Tausend ? 1000m : 1m);
        d.AddTradeLineItem((i + 1).ToString(), l.Name, r.NetPrice, Calculator.UnitCode(l.Unit), l.Description.Length > 0 ? l.Description : null,
            unitQuantity: basis == 1m ? null : basis, billedQuantity: billed, lineTotalAmount: r.Net,
            taxType: TaxTypes.VAT, categoryCode: l.Cat, taxPercent: l.Rate);
    }
    foreach (var t in calc.Groups)
    {
        string? reason = t.Category switch
        {
            TaxCategoryCodes.AE => "Steuerschuldnerschaft des Leistungsempfängers (§ 13b UStG)",
            TaxCategoryCodes.K => "Steuerfreie innergemeinschaftliche Lieferung (§ 4 Nr. 1b UStG)",
            TaxCategoryCodes.E => "Steuerfrei gemäß § 4 Nr. 21 UStG",
            TaxCategoryCodes.G => "Steuerfreie Ausfuhrlieferung (§ 4 Nr. 1a UStG)",
            TaxCategoryCodes.O => "Nicht im Inland steuerbare Leistung",
            _ => null
        };
        TaxExemptionReasonCodes? code = t.Category switch { TaxCategoryCodes.AE => TaxExemptionReasonCodes.VATEX_EU_AE, TaxCategoryCodes.K => TaxExemptionReasonCodes.VATEX_EU_IC,
            TaxCategoryCodes.G => TaxExemptionReasonCodes.VATEX_EU_G, TaxCategoryCodes.O => TaxExemptionReasonCodes.VATEX_EU_O, _ => null };
        d.AddApplicableTradeTax(t.Net, t.Rate, t.Tax, TaxTypes.VAT, t.Category, exemptionReasonCode: code, exemptionReason: reason);
    }
    d.SetTotals(calc.NetTotal, 0m, 0m, calc.NetTotal, calc.TaxTotal, calc.GrandTotal, 0m, calc.Due, calc.Rounding == 0 ? null : calc.Rounding);
    return d;
}

enum Unit { Stueck, Tausend, Stunde, Pauschal, Kg }
enum RoundingMode { Naive, Adjusted, Core }
record SpikeLine(string Name, string Description, decimal Qty, Unit Unit, decimal GrossPrice, TaxCategoryCodes Cat, decimal Rate);
record SpikeCase(string Name, InvoiceType Type, List<SpikeLine> Lines, string? BuyerVat = null, CountryCodes BuyerCountry = CountryCodes.DE, string? RefInvoice = null);
record LineResult(decimal Gross, decimal Net, decimal NetPrice, decimal? Basis = null, decimal? Billed = null);
record TaxGroup(TaxCategoryCodes Category, decimal Rate, decimal Gross, decimal Net, decimal Tax);
record CalcResult(List<LineResult> Lines, List<TaxGroup> Groups, decimal GrossTotal, decimal NetTotal, decimal TaxTotal, decimal GrandTotal, decimal Rounding, decimal Due);

static class Calculator
{
    static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public static CalcResult Compute(List<SpikeLine> lines, RoundingMode mode)
    {
        var gross = lines.Select(l => R2(l.Qty * l.GrossPrice)).ToList();
        var groups = new List<TaxGroup>();
        var netPerLine = new decimal[lines.Count];
        foreach (var grp in lines.Select((l, i) => (l, i)).GroupBy(x => (x.l.Cat, x.l.Rate)))
        {
            var g = grp.Sum(x => gross[x.i]); var rate = grp.Key.Rate;
            decimal tax = R2(g * rate / (100m + rate)); decimal net = g - tax;
            if (mode == RoundingMode.Adjusted)
            {
                // Suche Netto, für das net + round(net*rate) == gross gilt; sonst BR-CO-17-konform rechnen
                var candidates = new[] { net, net - 0.01m, net + 0.01m };
                var hit = candidates.FirstOrDefault(n => n + R2(n * rate / 100m) == g, -1m);
                if (hit >= 0) { net = hit; tax = g - net; }
                else tax = R2(net * rate / 100m);
            }
            groups.Add(new(grp.Key.Cat, rate, g, net, tax));
            // Netto auf Positionen verteilen, Rest auf größte Position
            var items = grp.ToList(); decimal assigned = 0;
            foreach (var x in items) { netPerLine[x.i] = g == 0 ? 0 : R2(gross[x.i] * net / g); assigned += netPerLine[x.i]; }
            var biggest = items.OrderByDescending(x => gross[x.i]).First();
            netPerLine[biggest.i] += net - assigned;
        }
        var lr = lines.Select((l, i) =>
        {
            var basisQty = l.Qty; // Preis bezieht sich auf die erfasste Einheit (bei Tausend: je 1000)
            var np = basisQty == 0 ? 0 : Math.Round(netPerLine[i] / basisQty, 4, MidpointRounding.AwayFromZero);
            return new LineResult(gross[i], netPerLine[i], np);
        }).ToList();
        var netTotal = groups.Sum(x => x.Net); var taxTotal = groups.Sum(x => x.Tax); var grossTotal = gross.Sum();
        var grand = netTotal + taxTotal; var rounding = grossTotal - grand;
        return new(lr, groups, grossTotal, netTotal, taxTotal, grand, rounding, grand + rounding);
    }

    public static QuantityCodes UnitCode(Unit u) => u switch
    {
        Unit.Stueck or Unit.Tausend => QuantityCodes.H87, Unit.Stunde => QuantityCodes.HUR, Unit.Pauschal => QuantityCodes.LS, Unit.Kg => QuantityCodes.KGM, _ => QuantityCodes.H87
    };
    public static string UnitLabel(Unit u) => u switch { Unit.Stueck => "Stk", Unit.Tausend => "Tsd. Stk", Unit.Stunde => "Std", Unit.Pauschal => "pausch.", Unit.Kg => "kg", _ => "" };
}

class WinFontResolver : IFontResolver
{
    static readonly string Dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) =>
        new((bold, italic) switch { (true, true) => "arialbi", (true, false) => "arialbd", (false, true) => "ariali", _ => "arial" });
    public byte[]? GetFont(string faceName) => File.ReadAllBytes(Path.Combine(Dir, faceName + ".ttf"));
}

static class CoreAdapter
{
    static string Key(Unit u) => u switch { Unit.Tausend => "TSD", Unit.Stunde => "STD", Unit.Pauschal => "PAU", Unit.Kg => "KG", _ => "STK" };

    public static CalcResult Compute(List<SpikeLine> lines)
    {
        var core = ERechnung.Core.Calculation.InvoiceCalculator.Calculate(lines.Select(l => new ERechnung.Core.Model.InvoiceLine
        {
            Name = l.Name, Description = l.Description, Quantity = l.Qty, UnitKey = Key(l.Unit), GrossUnitPrice = l.GrossPrice,
            TaxCategory = Enum.Parse<ERechnung.Core.Model.TaxCategory>(l.Cat.ToString()), TaxRate = l.Rate,
        }).ToList());
        return new CalcResult(
            core.Lines.Select(x => new LineResult(x.Gross, x.Net, x.NetPrice, x.BasisQuantity, x.BilledQuantity)).ToList(),
            core.TaxBreakdowns.Select(b => new TaxGroup(Enum.Parse<TaxCategoryCodes>(b.Category.ToString()), b.Rate, b.Gross, b.Net, b.Tax)).ToList(),
            core.GrossTotal, core.NetTotal, core.TaxTotal, core.GrandTotal, core.RoundingAmount, core.DuePayable);
    }
}
