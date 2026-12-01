using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Ferdinand.Output.Layout;

namespace Ferdinand.Output.Lists;

/// <summary>
/// Rechnungsliste als Excel-Datei (.xlsx, Open XML SDK). Datum und Beträge sind echte Werte (rechnen, filtern);
/// Kopfzeile fixiert und mit Autofilter, darunter eine Summenzeile mit Formeln (ohne Angebote: Belegart ≠ „Angebot“).
/// </summary>
public static class InvoiceListExcel
{
    private const int HeaderRow = 4;

    // Zellformate (Index in CellFormats)
    private const uint StyleText = 0, StyleHeader = 1, StyleDate = 2, StyleMoney = 3, StyleMoneyBold = 4, StyleBold = 5, StyleTitle = 6;

    private static readonly double[] Widths = [16, 26, 12, 14, 12, 36, 13, 12, 13, 13, 20, 13];

    /// <summary>Spalte „Belegart“ (Bedingung der Summen) und letzte Spalte.</summary>
    private const string TypeColumn = "B", LastColumn = "L";

    public static byte[] Create(IReadOnlyList<InvoiceListEntry> entries, InvoiceListInfo info)
    {
        using var stream = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = doc.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            workbookPart.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();

            var sheetPart = workbookPart.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            data.Append(Row(1, Text("A", 1, info.Heading, StyleTitle)));
            data.Append(Row(2, Text("A", 2, info.Filter + " · " + info.Stand, StyleText)));
            data.Append(Row(HeaderRow, InvoiceListFormat.Headers.Select((h, i) => Text(Col(i), HeaderRow, h, StyleHeader)).ToArray()));

            uint r = HeaderRow;
            foreach (var e in entries)
            {
                r++;
                data.Append(Row(r,
                    // Angebote immer mit genau diesem Text – die Summenformel schließt ihn aus
                    Text("A", r, e.Number), Text("B", r, e.IsOffer ? InvoiceListFormat.OfferType : e.Kind), Date("C", r, e.InvoiceDate), Text("D", r, e.Sender),
                    Text("E", r, e.CustomerNumber ?? ""), Text("F", r, e.Recipient),
                    Money("G", r, e.Net), Money("H", r, e.Tax), Money("I", r, e.Gross),
                    Text("J", r, e.Status), Text("K", r, e.Note),
                    e.SentAt is { } sent ? Date("L", r, sent) : Text("L", r, "")));
            }

            var last = r;
            var sumRow = r + 2;
            var invoices = entries.Where(e => !e.IsOffer).ToList();
            data.Append(Row(sumRow,
                // in Spalte A: der Text läuft über die leeren Zellen bis vor die Beträge
                Text("A", sumRow, InvoiceListFormat.SumLabel(entries), StyleBold),
                Sum("G", sumRow, last, invoices.Sum(e => e.Net)),
                Sum("H", sumRow, last, invoices.Sum(e => e.Tax)),
                Sum("I", sumRow, last, invoices.Sum(e => e.Gross))));

            var worksheet = new Worksheet(
                new SheetViews(new SheetView(
                    new Pane { VerticalSplit = HeaderRow, TopLeftCell = $"A{HeaderRow + 1}", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen })
                { TabSelected = true, WorkbookViewId = 0 }),
                new Columns(Widths.Select((w, i) => new Column { Min = (uint)i + 1, Max = (uint)i + 1, Width = w, CustomWidth = true })),
                data);
            if (entries.Count > 0) worksheet.Append(new AutoFilter { Reference = $"A{HeaderRow}:{LastColumn}{last}" });
            worksheet.Append(new PageSetup { Orientation = OrientationValues.Landscape, PaperSize = 9, FitToWidth = 1, FitToHeight = 0 });
            sheetPart.Worksheet = worksheet;
            // Seitenformat „auf eine Seite Breite“ greift nur mit FitToPage
            worksheet.InsertAt(new SheetProperties(new PageSetupProperties { FitToPage = true }), 0);

            var sheets = workbookPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet { Id = workbookPart.GetIdOfPart(sheetPart), SheetId = 1, Name = "Rechnungen" });
            if (entries.Count > 0)
            {
                // Autofilter braucht den definierten Namen _FilterDatabase (sonst meldet Excel die Datei als beschädigt)
                workbookPart.Workbook.Append(new DefinedNames(new DefinedName($"Rechnungen!$A${HeaderRow}:${LastColumn}${last}")
                    { Name = "_xlnm._FilterDatabase", LocalSheetId = 0, Hidden = true }));
            }
            workbookPart.Workbook.Save();
        }
        return stream.ToArray();
    }

    private static string Col(int index) => ((char)('A' + index)).ToString();

    private static Row Row(uint index, params Cell[] cells) => new(cells) { RowIndex = index };

    private static Cell Text(string col, uint row, string value, uint style = StyleText) => new()
    {
        CellReference = col + row,
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(value) { Space = SpaceProcessingModeValues.Preserve }),
        StyleIndex = style,
    };

    private static Cell Date(string col, uint row, DateOnly value) => new()
    {
        CellReference = col + row,
        CellValue = new CellValue(value.ToDateTime(TimeOnly.MinValue).ToOADate()),
        StyleIndex = StyleDate,
    };

    private static Cell Money(string col, uint row, decimal value) => new()
    {
        CellReference = col + row,
        CellValue = new CellValue(value),
        StyleIndex = StyleMoney,
    };

    /// <summary>Summe einer Betragsspalte ohne Angebote (Belegart ≠ „Angebot“, gilt auch nach Änderungen in Excel).</summary>
    private static Cell Sum(string col, uint row, uint lastDataRow, decimal value) => new()
    {
        CellReference = col + row,
        CellFormula = lastDataRow > HeaderRow
            ? new CellFormula($"SUMIF({TypeColumn}{HeaderRow + 1}:{TypeColumn}{lastDataRow},\"<>{InvoiceListFormat.OfferType}\",{col}{HeaderRow + 1}:{col}{lastDataRow})")
            : null,
        CellValue = new CellValue(value),
        StyleIndex = StyleMoneyBold,
    };

    private static Stylesheet Styles() => new(
        new NumberingFormats(
            new NumberingFormat { NumberFormatId = 164, FormatCode = "dd.mm.yyyy" },
            new NumberingFormat { NumberFormatId = 165, FormatCode = "#,##0.00 \"€\";[Red]-#,##0.00 \"€\"" })
        { Count = 2 },
        new Fonts(
            new Font(new FontSize { Val = 10 }, new FontName { Val = LayoutConfig.DefaultFontFamily }),
            new Font(new Bold(), new FontSize { Val = 10 }, new FontName { Val = LayoutConfig.DefaultFontFamily }),
            new Font(new Bold(), new FontSize { Val = 14 }, new FontName { Val = LayoutConfig.DefaultFontFamily }))
        { Count = 3 },
        new Fills(
            new Fill(new PatternFill { PatternType = PatternValues.None }),
            new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
            new Fill(new PatternFill(new ForegroundColor { Rgb = "FFDCE8F5" }) { PatternType = PatternValues.Solid }))
        { Count = 3 },
        new Borders(new Border()) { Count = 1 },
        new CellFormats(
            new CellFormat(),                                                                                   // 0 Text
            new CellFormat { FontId = 1, FillId = 2, ApplyFont = true, ApplyFill = true },                     // 1 Kopf
            new CellFormat { NumberFormatId = 164, ApplyNumberFormat = true },                                 // 2 Datum
            new CellFormat { NumberFormatId = 165, ApplyNumberFormat = true },                                 // 3 Betrag
            new CellFormat { NumberFormatId = 165, FontId = 1, ApplyNumberFormat = true, ApplyFont = true },   // 4 Summe
            new CellFormat { FontId = 1, ApplyFont = true },                                                   // 5 fett
            new CellFormat { FontId = 2, ApplyFont = true })                                                   // 6 Titel
        { Count = 7 });
}
