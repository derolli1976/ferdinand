using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Data;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>
/// Bearbeitungsprotokoll in der Oberfläche: deutsche Feldnamen und Werte, „Zuletzt bearbeitet von …“ und Historie in
/// Rechnungsmaske, Absendefirmen und Empfängern, Spalte der Rechnungsliste, Fenster „Protokoll“ mit Excel-Export.
/// </summary>
public sealed class AuditUiTests : AppTestContext
{
    public AuditUiTests() => Services.Database.Actor = new AuditActor(@"DOMAENE\mmuster", "TS-CLIENT-7");

    // ------------------------------------------------------------------ Übersetzung

    [Theory]
    [InlineData("Number", "Rechnungsnummer")]
    [InlineData("Lines[0].Quantity", "Position 1 – Menge")]
    [InlineData("Lines[2].TaxCategory", "Position 3 – Umsatzsteuer")]
    [InlineData("Recipient.Address.Name", "Empfänger – Name")]
    [InlineData("Recipient.VatId", "Empfänger – USt-IdNr.")]
    [InlineData("DeliveryAddress.City", "Lieferanschrift – Ort")]
    [InlineData("Layout.Info.X", "Layout – Informationsblock X")]
    [InlineData("admin_pin", "Admin-PIN")]
    [InlineData("Unbekannt.Feld", "Unbekannt.Feld")]
    public void Field_IsTranslated(string key, string expected) => Assert.Equal(expected, AuditTexts.Field(key));

    [Theory]
    [InlineData("InvoiceDate", "2026-11-26", "26.11.2026")]
    [InlineData("Lines[0].Quantity", "2.5", "2,5")]
    [InlineData("Lines[0].UnitPrice", "1234.5", "1.234,50 €")]
    [InlineData("Lines[0].TaxRate", "19", "19 %")]
    [InlineData("Lines[0].UnitKey", "TSD", "Tsd. Stk")]
    [InlineData("PriceMode", "Net", "netto")]
    [InlineData("IsCancellation", "true", "ja")]
    [InlineData("pdf_storage", "database_only", "nur Datenbank")]
    [InlineData("FreeText", null, "–")]
    public void Value_IsReadable(string key, string? value, string expected) => Assert.Equal(expected, AuditTexts.Value(key, value));

    [Fact]
    public void Change_ShowsOldAndNew_OrOnlyNewWhenCreated()
    {
        Assert.Equal("Position 1 – Menge: 25 → 30", AuditTexts.Change(new AuditChange("Lines[0].Quantity", "25", "30")));
        Assert.Equal("Rechnungsnummer: RE-1", AuditTexts.Change(new AuditChange("Number", null, "RE-1")));
        Assert.Equal("Absendefirma: Etiketten", AuditTexts.Change(new AuditChange("SenderId", null, "7"), id => id == 7 ? "Etiketten" : null));
        var utc = new DateTimeOffset(2026, 11, 26, 13, 32, 0, TimeSpan.Zero);
        Assert.Equal(utc.ToLocalTime().ToString("dd.MM.yyyy, HH:mm"), AuditTexts.Time(utc)); // Anzeige in Ortszeit
    }

    // ------------------------------------------------------------------ Rechnungsmaske

    [Fact]
    public void Editor_ShowsLastEditedAndHistory_UpdatedAfterSaving()
    {
        var vm = NewEditor();
        Assert.Equal("Noch nicht gespeichert.", vm.History.LastEdited);
        Assert.True(vm.History.IsEmpty);

        FillValid(vm, "RE-H1");
        vm.SaveCommand.Execute(null);
        Assert.StartsWith(@"Zuletzt bearbeitet von DOMAENE\mmuster am ", vm.History.LastEdited);
        var created = Assert.Single(vm.History.Items);
        Assert.Equal(("angelegt", @"DOMAENE\mmuster (TS-CLIENT-7)"), (created.Action, created.Who));
        Assert.Contains("Rechnungsnummer: RE-H1", created.Changes);

        vm.Lines[0].Quantity = "30";
        vm.SaveCommand.Execute(null);
        Assert.Equal("Bearbeitungshistorie (2 Einträge)", vm.History.Header);
        Assert.Equal("geändert", vm.History.Items[0].Action);                       // neueste zuerst
        Assert.Contains("Position 1 – Menge: 25 → 30", vm.History.Items[0].Changes);

        // erneut geöffnet: dieselbe Historie
        var reopened = NewEditor(Services.Invoices.Get(vm.InvoiceId!.Value));
        Assert.Equal(2, reopened.History.Items.Count);
    }

    [Fact]
    public void History_WithoutEntries_SaysBeforeTheLog()
    {
        // Datensatz von vor der Einführung des Protokolls (umgestellte Datenbank): keine Einträge
        var history = HistoryViewModel.From([]);
        Assert.Equal("Keine Angaben – vor Einführung des Protokolls angelegt.", history.LastEdited);
        Assert.Equal("Keine Einträge – vor Einführung des Protokolls angelegt.", history.EmptyText);
        Assert.Equal("Bearbeitungshistorie (0 Einträge)", history.Header);
    }

    // ------------------------------------------------------------------ Stammdaten

    [Fact]
    public void Recipients_And_Senders_ShowHistoryOfSelection()
    {
        var recipients = new RecipientsViewModel(Services, Ui);
        recipients.NewCommand.Execute(null);
        Assert.Equal("Noch nicht gespeichert.", recipients.History.LastEdited);
        recipients.Name = "Kunde AG"; recipients.Street = "Weg 1"; recipients.Postcode = "12345"; recipients.City = "Ort";
        recipients.SaveCommand.Execute(null);
        Assert.Equal("angelegt", Assert.Single(recipients.History.Items).Action);
        recipients.City = "Neustadt";
        recipients.SaveCommand.Execute(null);
        Assert.Contains("Ort: Ort → Neustadt", recipients.History.Items[0].Changes);

        // Die Absendefirma hat der Testaufbau angelegt (vor dem Testbenutzer, also mit dem Windows-Login des Rechners)
        var senders = new SendersViewModel(Services, Ui);
        Assert.StartsWith("Zuletzt bearbeitet von ", senders.History.LastEdited);
        Assert.Equal("angelegt", senders.History.Items[^1].Action);
    }

    // ------------------------------------------------------------------ Rechnungsliste

    [Fact]
    public void List_ShowsLastEditor_WithoutDomain()
    {
        CreateDraft(SenderId, "RE-L1");
        var main = Main();
        var row = main.Invoices.Single(r => r.Number == "RE-L1");
        Assert.StartsWith("mmuster, ", row.LastEdited);
        Assert.NotNull(row.LastEditedAt);
    }

    [Fact]
    public void ColumnPreference_IsRemembered()
    {
        var file = Path.Combine(Dir, "ui.json");
        var prefs = new UiPreferences(file);
        Assert.True(prefs.ShowLastEditedColumn);
        prefs.ShowLastEditedColumn = false;
        Assert.False(new UiPreferences(file).ShowLastEditedColumn);
        File.WriteAllText(file, "kaputt");
        Assert.True(new UiPreferences(file).ShowLastEditedColumn); // defekte Datei: Standard
    }

    // ------------------------------------------------------------------ Fenster „Protokoll“

    [Fact]
    public void AuditLog_FiltersAndShowsChanges()
    {
        var id = CreateDraft(SenderId, "RE-P1");
        Services.Invoices.UpdateDraft(Services.Invoices.Get(id)! with { FreeText = "Sonderwunsch" });
        Main().ShowAuditLogCommand.Execute(null);
        var log = Assert.IsType<AuditLogViewModel>(Ui.OpenedWindows[^1]);

        Assert.True(log.Entries.Count >= 3);                                     // Firma, Rechnung angelegt und geändert
        Assert.Equal("Alle Benutzer", log.UserOptions[0].Label);
        Assert.Contains(log.UserOptions, o => o.Value == @"DOMAENE\mmuster");
        Assert.Equal("geändert", log.Selected!.Action);                          // neueste zuerst, markiert

        log.Text = "sonderwunsch";
        var row = Assert.Single(log.Entries);
        Assert.Equal(("Rechnung", "RE-P1"), (row.Entity, row.Label));
        Assert.Contains(row.Changes, c => c.StartsWith("Freitext: ", StringComparison.Ordinal) && c.EndsWith(" → Sonderwunsch", StringComparison.Ordinal));

        log.Text = "";
        log.Entity = log.EntityOptions.Single(o => o.Value == AuditEntity.Sender);
        Assert.All(log.Entries, r => Assert.Equal("Absendefirma", r.Entity));

        log.Entity = log.EntityOptions[0];
        log.From = DateTime.Today.AddDays(1);
        Assert.Empty(log.Entries);
        Assert.Equal("0 Einträge", log.CountText);
    }

    [Fact]
    public void AuditLog_ExportsExcel()
    {
        CreateDraft(SenderId, "RE-X1");
        var log = new AuditLogViewModel(Services, Ui);
        Ui.SaveFile = Path.Combine(Dir, "protokoll.xlsx");
        Ui.ConfirmAnswer = false;
        log.ExportExcelCommand.Execute(null);

        using var doc = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(Ui.SaveFile, false);
        var text = string.Join(" ", doc.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Text>()
            .Select(t => t.Text));
        Assert.Contains("Bearbeitungsprotokoll", text);
        Assert.Contains("RE-X1", text);
        Assert.Contains(@"DOMAENE\mmuster", text);
        Assert.Contains("Rechnungsnummer: RE-X1", text);
    }
}
