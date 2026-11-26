using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Ferdinand.Output.Layout;

namespace Ferdinand.Output.Lists;

/// <summary>Ein Eintrag des Bearbeitungsprotokolls für den Export (Texte schon übersetzt, Zeitpunkt in Ortszeit).</summary>
public sealed record AuditLogLine(DateTime Time, string User, string? Machine, string Entity, string? Label, string Action, string Changes);

/// <summary>
/// Bearbeitungsprotokoll als Excel-Datei (.xlsx, Open XML SDK): eine Zeile je Eintrag, Zeitpunkt als echter Wert,
/// Änderungen mehrzeilig in einer Spalte; Kopfzeile fixiert und mit Autofilter.
/// </summary>
public static class AuditLogExcel
{
    private const int HeaderRow = 4;
    private const uint StyleText = 0, StyleHeader = 1, StyleTime = 2, StyleWrap = 3, StyleTitle = 4;
    private static readonly string[] Headers = ["Zeitpunkt", "Benutzer", "Rechner", "Art", "Bezeichnung", "Aktion", "Änderungen"];
    private static readonly double[] Widths = [17, 22, 16, 13, 28, 30, 80];

    /// <param name="heading">Überschrift, z. B. „Bearbeitungsprotokoll“.</param>
    /// <param name="subtitle">Filter und Stand, z. B. „01.11.2026–26.11.2026 · Stand: …“.</param>
    public static byte[] Create(IReadOnlyList<AuditLogLine> lines, string heading, string subtitle)
    {
        using var stream = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = doc.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            workbookPart.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();

            var sheetPart = workbookPart.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            data.Append(Row(1, Text("A", 1, heading, StyleTitle)));
            data.Append(Row(2, Text("A", 2, subtitle)));
            data.Append(Row(HeaderRow, Headers.Select((h, i) => Text(Col(i), HeaderRow, h, StyleHeader)).ToArray()));
            uint r = HeaderRow;
            foreach (var l in lines)
            {
                r++;
                data.Append(Row(r,
                    new Cell { CellReference = "A" + r, CellValue = new CellValue(l.Time.ToOADate()), StyleIndex = StyleTime },
                    Text("B", r, l.User), Text("C", r, l.Machine ?? ""), Text("D", r, l.Entity), Text("E", r, l.Label ?? ""),
                    Text("F", r, l.Action), Text("G", r, l.Changes, StyleWrap)));
            }

            var worksheet = new Worksheet(
                new SheetViews(new SheetView(
                    new Pane { VerticalSplit = HeaderRow, TopLeftCell = $"A{HeaderRow + 1}", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen })
                { TabSelected = true, WorkbookViewId = 0 }),
                new Columns(Widths.Select((w, i) => new Column { Min = (uint)i + 1, Max = (uint)i + 1, Width = w, CustomWidth = true })),
                data);
            if (lines.Count > 0) worksheet.Append(new AutoFilter { Reference = $"A{HeaderRow}:G{r}" });
            sheetPart.Worksheet = worksheet;

            workbookPart.Workbook.AppendChild(new Sheets()).Append(
                new Sheet { Id = workbookPart.GetIdOfPart(sheetPart), SheetId = 1, Name = "Protokoll" });
            if (lines.Count > 0)
            {
                // Autofilter braucht den definierten Namen _FilterDatabase (sonst meldet Excel die Datei als beschädigt)
                workbookPart.Workbook.Append(new DefinedNames(new DefinedName($"Protokoll!$A${HeaderRow}:$G${r}")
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

    private static Stylesheet Styles() => new(
        new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "dd.mm.yyyy hh:mm" }) { Count = 1 },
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
            new CellFormat { Alignment = new Alignment { Vertical = VerticalAlignmentValues.Top }, ApplyAlignment = true },  // 0 Text
            new CellFormat { FontId = 1, FillId = 2, ApplyFont = true, ApplyFill = true },                                 // 1 Kopf
            new CellFormat { NumberFormatId = 164, ApplyNumberFormat = true,
                             Alignment = new Alignment { Vertical = VerticalAlignmentValues.Top }, ApplyAlignment = true },  // 2 Zeitpunkt
            new CellFormat { Alignment = new Alignment { WrapText = true, Vertical = VerticalAlignmentValues.Top }, ApplyAlignment = true }, // 3 umbrechen
            new CellFormat { FontId = 2, ApplyFont = true })                                                               // 4 Titel
        { Count = 5 });
}
