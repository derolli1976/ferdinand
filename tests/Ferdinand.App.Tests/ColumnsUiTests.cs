using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>
/// Spalten der Rechnungsliste je Benutzer: Katalog und Bereinigung gespeicherter Einstellungen, Speichern in der
/// Datenbank mit Übernahme der früheren <c>ui.json</c>, Dialog „Spalten auswählen“, Anzeigewerte der wählbaren Spalten.
/// </summary>
public sealed class ColumnsUiTests : AppTestContext
{
    private static string[] Keys(IEnumerable<ColumnSetting> columns) => columns.Select(c => c.Key).ToArray();
    private static string[] Visible(IEnumerable<ColumnSetting> columns) => columns.Where(c => c.Visible).Select(c => c.Key).ToArray();

    private string LegacyFile => Path.Combine(Dir, "ui.json");

    private UiPreferences Preferences() => new(new UserSettingsRepository(Services.Database), LegacyFile);

    // ------------------------------------------------------------------ Katalog und Bereinigung

    [Fact]
    public void Default_ShowsTheColumnsOfVersion07_InTheirOrder()
    {
        Assert.Equal(["number", "kind", "date", "sender", "recipient", "amount", "status", "sent_at", "last_edited"],
                     Visible(InvoiceListColumns.Default));
        Assert.Equal(23, InvoiceListColumns.All.Count); // ab 0.9 mit „Unsere Auftragsnr.“ und „Gültig bis“
        Assert.Equal("Belegart", InvoiceListColumns.Get("kind").Header); // bis 0.8 „Art“; gespeicherte Einstellungen bleiben gültig
        Assert.Equal(InvoiceListColumns.All.Count, InvoiceListColumns.All.Select(c => c.Key).Distinct().Count());
    }

    [Fact]
    public void Normalize_DropsUnknownAndDuplicates_InsertsMissingAtDefaultPlace_KeepsRequiredVisible()
    {
        var saved = new[]
        {
            new ColumnSetting("amount", true, 150),
            new ColumnSetting("gibts_nicht", true),
            new ColumnSetting("number", false),             // Pflichtspalte
            new ColumnSetting("amount", false),             // doppelt
            new ColumnSetting("due_date", true, -5),        // unsinnige Breite
        };
        var result = InvoiceListColumns.Normalize(saved);

        Assert.Equal(InvoiceListColumns.All.Count, result.Count);
        Assert.Equal(new ColumnSetting("amount", true, 150), result[0]);
        Assert.Equal(["number", "kind", "date", "sender", "recipient"], Keys(result).SkipWhile(k => k != "number").Take(5));
        Assert.Equal("status", result[1].Key);              // fehlte: direkt hinter seinem Vorgänger „Betrag“
        Assert.True(result.Single(c => c.Key == "number").Visible);
        Assert.Equal(new ColumnSetting("due_date", true), result.Single(c => c.Key == "due_date"));
        // service_date fehlte: steht hinter seinem Vorgänger im Katalog (customer_number), vor due_date nicht zwingend
        var keys = Keys(result).ToList();
        Assert.Equal(keys.IndexOf("customer_number") + 1, keys.IndexOf("service_date"));
        Assert.Equal(InvoiceListColumns.Default, InvoiceListColumns.Normalize(null));
    }

    [Fact]
    public void Serialize_RoundTrip_AndUnreadableTextIsNull()
    {
        var columns = InvoiceListColumns.Normalize([new ColumnSetting("recipient", true, 222.5)]);
        Assert.Equal(columns, InvoiceListColumns.Deserialize(InvoiceListColumns.Serialize(columns)));
        Assert.Null(InvoiceListColumns.Deserialize("kaputt"));
        Assert.Null(InvoiceListColumns.Deserialize(""));
    }

    // ------------------------------------------------------------------ Speichern je Benutzer

    [Fact]
    public void Preferences_StoredInDatabase_PerUser_LegacyFileOnlyAsStart()
    {
        File.WriteAllText(LegacyFile, """{ "ShowLastEditedColumn": false }""");
        var prefs = Preferences();
        Assert.DoesNotContain("last_edited", Visible(prefs.ListColumns)); // aus ui.json übernommen

        var mine = InvoiceListColumns.Default.Select(c => c.Key == "order_number" ? c with { Visible = true } : c).ToList();
        prefs.ListColumns = mine;
        Assert.Equal(mine, Preferences().ListColumns);                       // aus der Datenbank, ui.json zählt nicht mehr
        Assert.Contains("last_edited", Visible(Preferences().ListColumns));

        Services.Database.Actor = new AuditActor(@"DOMAENE\kkollegin", "TS02");   // anderer Benutzer (SQLite)
        Assert.DoesNotContain("order_number", Visible(Preferences().ListColumns));
    }

    [Fact]
    public void Preferences_UnreadableValue_OrBrokenLegacyFile_GiveTheDefault()
    {
        File.WriteAllText(LegacyFile, "kaputt");
        Assert.Equal(InvoiceListColumns.Default, Preferences().ListColumns);
        new UserSettingsRepository(Services.Database).Set(InvoiceListColumns.SettingKey, "kaputt");
        Assert.Equal(InvoiceListColumns.Default, Preferences().ListColumns);
        Assert.Equal(InvoiceListColumns.Default, new UiPreferences(null, LegacyFile).ListColumns);
    }

    // ------------------------------------------------------------------ Dialog

    [Fact]
    public void Dialog_MoveToggleReset()
    {
        var dialog = new ColumnsViewModel(InvoiceListColumns.Default);
        Assert.False(dialog.MoveUpCommand.CanExecute(null));
        dialog.Selected = dialog.Items.Single(i => i.Key == "amount");
        dialog.MoveUpCommand.Execute(null);
        dialog.MoveUpCommand.Execute(null);
        Assert.Equal(["number", "kind", "date", "amount", "sender"], Keys(dialog.Result).Take(5));

        dialog.Selected = dialog.Items[^1];
        Assert.False(dialog.MoveDownCommand.CanExecute(null));
        Assert.True(dialog.MoveUpCommand.CanExecute(null));

        Assert.False(dialog.Items.Single(i => i.Key == "status").CanToggle);
        dialog.Items.Single(i => i.Key == "kind").IsVisible = false;
        dialog.Items.Single(i => i.Key == "price_mode").IsVisible = true;
        Assert.DoesNotContain("kind", Visible(dialog.Result));
        Assert.Contains("price_mode", Visible(dialog.Result));

        dialog.ResetCommand.Execute(null);
        Assert.Equal(InvoiceListColumns.Default, dialog.Result);
        Assert.Null(dialog.Selected);
    }

    [Fact]
    public void ChooseColumns_SavesAndNotifies_CancelChangesNothing()
    {
        var main = new MainViewModel(Services, Ui, preferences: Preferences());
        var changed = 0;
        main.ColumnsChanged += (_, _) => changed++;

        main.ChooseColumnsCommand.Execute(null);                       // Abbrechen
        Assert.Equal(0, changed);
        Assert.Null(new UserSettingsRepository(Services.Database).Get(InvoiceListColumns.SettingKey));

        Ui.ColumnsAnswer = d => d.Items.Single(i => i.Key == "customer_number").IsVisible = true;
        main.ChooseColumnsCommand.Execute(null);
        Assert.Equal(1, changed);
        Assert.Contains("customer_number", Visible(main.Preferences.ListColumns));
        Assert.Contains("customer_number", Visible(Preferences().ListColumns));
    }

    // ------------------------------------------------------------------ Anzeigewerte

    [Fact]
    public void Row_ShowsTheSelectableHeaderData()
    {
        var senderId = AddSender();
        var id = Services.Invoices.CreateDraft(Samples.All().First().Invoice with
        {
            SenderId = senderId, Number = "RE-S2",
            Recipient = new Recipient { CustomerNumber = "10001", Address = new Address { Name = "Kunde AG", Street = "W", Postcode = "1", City = "O" } },
            ServiceDate = null, ServicePeriodStart = new DateOnly(2026, 11, 1), ServicePeriodEnd = new DateOnly(2026, 11, 30),
            DueDate = new DateOnly(2026, 12, 10), OrderNumber = "BEST-1", BuyerReference = "Projekt", ContactPerson = "Frau B",
            PaymentTerms = "14 Tage", DeliveryAddress = new Address { Name = "Lager Süd", Street = "Hof 1", Postcode = "11111", City = "Woanders" },
            PriceMode = PriceMode.Net,
        });
        var row = new MainViewModel(Services, Ui, preferences: Preferences()).Invoices.Single(r => r.Summary.Id == id);

        Assert.Equal("10001", row.CustomerNumber);
        Assert.Equal("01.11.2026 – 30.11.2026", row.ServiceDate);
        Assert.Equal(new DateOnly(2026, 11, 1), row.ServiceDateSort);
        Assert.Equal("10.12.2026", row.DueDate);
        Assert.Equal(("BEST-1", "Projekt", "Frau B", "14 Tage"), (row.OrderNumber, row.BuyerReference, row.ContactPerson, row.PaymentTerms));
        Assert.Equal("Lager Süd, Hof 1, 11111 Woanders", row.DeliveryAddress);
        Assert.Equal("netto", row.PriceMode);
        Assert.Equal("", row.CorrectedInvoice);
        Assert.Matches(@"^\d\d\.\d\d\.\d{4} \d\d:\d\d$", row.CreatedAt);
        Assert.Equal("", row.FinalizedAt);
    }
}
