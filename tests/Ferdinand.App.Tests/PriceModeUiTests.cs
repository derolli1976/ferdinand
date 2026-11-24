using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Brutto- oder Nettoeinzelpreise je Absendefirma: Beschriftung, Summen, Wechsel der Firma, Entwürfe, Korrekturen.</summary>
public sealed class PriceModeUiTests : AppTestContext
{
    private readonly long _grossId;
    private readonly long _netId;

    public PriceModeUiTests() : base(withSender: false)
    {
        _grossId = AddSender();
        _netId = AddSender(Samples.ServiceSender() with { PriceMode = PriceMode.Net });
    }

    private InvoiceEditorViewModel EditorFor(long senderId)
    {
        var vm = new InvoiceEditorViewModel(Services, Ui);
        vm.SelectedSender = vm.Senders.Single(s => s.Id == senderId);
        return vm;
    }

    private static void FillPriced(InvoiceEditorViewModel vm, string price = "100")
    {
        vm.Number = "RE-1";
        vm.RecipientName = "Kunde AG";
        vm.RecipientStreet = "Kundenweg 5";
        vm.RecipientPostcode = "54321";
        vm.RecipientCity = "Kundenstadt";
        vm.Lines[0].Name = "Leistung";
        vm.Lines[0].Quantity = "1";
        vm.Lines[0].Price = price;
    }

    private static string Totals(InvoiceEditorViewModel vm) => string.Join(" | ", vm.Totals.Select(t => $"{t.Label}: {t.Amount}"));

    [Fact]
    public void NewInvoice_TakesPriceModeOfFirstSender()
    {
        var vm = new InvoiceEditorViewModel(Services, Ui);
        Assert.Equal(vm.Senders[0].PriceMode, vm.PriceMode);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void NetSender_LabelsAndTotals_AddTax()
    {
        var vm = EditorFor(_netId);
        FillPriced(vm);

        Assert.Equal(PriceMode.Net, vm.PriceMode);
        Assert.Equal("€ netto", vm.Lines[0].PriceUnitLabel);
        Assert.Contains("NETTO", vm.Lines[0].PriceToolTip);
        Assert.Contains("netto", vm.PriceModeHint);
        Assert.Equal("100,00 €", vm.Lines[0].LineTotal);
        Assert.Equal("Nettobetrag: 100,00 € | zzgl. 19 % USt: 19,00 € | Gesamtbetrag: 119,00 €", Totals(vm));
        Assert.Empty(vm.Warnings);
    }

    [Fact]
    public void GrossSender_TotalsUnchanged()
    {
        var vm = EditorFor(_grossId);
        FillPriced(vm, "119");
        Assert.Equal("€ brutto", vm.Lines[0].PriceUnitLabel);
        Assert.Equal("Gesamtbetrag: 119,00 € | darin enthalten 19 % USt: 19,00 € | Nettobetrag: 100,00 €", Totals(vm));
    }

    [Fact]
    public void SwitchingSender_SwitchesPriceMode_AndWarnsWhenPricesEntered()
    {
        var vm = EditorFor(_grossId);
        FillPriced(vm);
        Assert.Empty(vm.Warnings);

        vm.SelectedSender = vm.Senders.Single(s => s.Id == _netId);
        Assert.Equal(PriceMode.Net, vm.PriceMode);
        Assert.Contains(vm.Warnings, w => w.Contains("gelten jetzt als netto"));
        Assert.Contains("Gesamtbetrag: 119,00 €", Totals(vm));

        Assert.True(vm.TrySave());
        Assert.Equal(PriceMode.Net, Services.Invoices.Get(vm.InvoiceId!.Value)!.PriceMode);
    }

    private const string SwitchWarning = "gelten jetzt als";

    private InvoiceEditorViewModel SwitchedWithTwoPrices()
    {
        var vm = EditorFor(_grossId);
        FillPriced(vm);
        vm.AddLineCommand.Execute(null);
        vm.Lines[1].Name = "Zweite";
        vm.Lines[1].Quantity = "1";
        vm.Lines[1].Price = "50";
        vm.SelectedSender = vm.Senders.Single(s => s.Id == _netId);
        Assert.Contains(vm.Warnings, w => w.Contains(SwitchWarning));
        return vm;
    }

    [Fact]
    public void SwitchWarning_Disappears_WhenSwitchedBack()
    {
        var vm = SwitchedWithTwoPrices();
        vm.SelectedSender = vm.Senders.Single(s => s.Id == _grossId);
        Assert.Equal(PriceMode.Gross, vm.PriceMode);
        Assert.Empty(vm.Warnings);
    }

    [Fact]
    public void SwitchWarning_Stays_UntilAllPricesReentered()
    {
        var vm = SwitchedWithTwoPrices();
        vm.Lines[0].Price = "84,03";
        Assert.Contains(vm.Warnings, w => w.Contains(SwitchWarning)); // Position 2 noch in der alten Preisart

        vm.Lines[1].Price = "42,02";
        Assert.DoesNotContain(vm.Warnings, w => w.Contains(SwitchWarning));

        // neu als netto eingegebene Preise → beim Zurückwechseln auf brutto wieder prüfen
        vm.SelectedSender = vm.Senders.Single(s => s.Id == _grossId);
        Assert.Contains(vm.Warnings, w => w.Contains(SwitchWarning) && w.Contains("brutto"));
    }

    [Fact]
    public void SwitchWarning_ClearingTheOldPrice_RemovesIt()
    {
        var vm = SwitchedWithTwoPrices();
        vm.Lines[0].Price = "84,03";
        vm.ClearLineCommand.Execute(vm.Lines[1]);
        Assert.DoesNotContain(vm.Warnings, w => w.Contains(SwitchWarning));
    }

    [Fact]
    public void SwitchWarning_RemovingALine_DoesNotCountAsReentered()
    {
        var vm = EditorFor(_grossId);
        FillPriced(vm);
        vm.AddLineCommand.Execute(null);
        vm.AddLineCommand.Execute(null);
        foreach (var line in vm.Lines.Skip(1)) { line.Name = "Weitere"; line.Quantity = "1"; line.Price = "50"; }
        vm.SelectedSender = vm.Senders.Single(s => s.Id == _netId);

        vm.Lines[0].Price = "84,03";
        vm.Lines[1].Price = "42,02";
        // Position 3 (Preis noch brutto erfasst) rückt auf Platz 2 – das Kopieren ist keine Neueingabe
        vm.RemoveLineCommand.Execute(vm.Lines[1]);
        Assert.Equal("50", vm.Lines[1].Price);
        Assert.Contains(vm.Warnings, w => w.Contains(SwitchWarning));

        vm.Lines[1].Price = "42,02";
        Assert.DoesNotContain(vm.Warnings, w => w.Contains(SwitchWarning));
    }

    [Fact]
    public void SwitchingSender_WithoutPrices_DoesNotWarn()
    {
        var vm = EditorFor(_grossId);
        vm.SelectedSender = vm.Senders.Single(s => s.Id == _netId);
        Assert.Equal(PriceMode.Net, vm.PriceMode);
        Assert.DoesNotContain(vm.Warnings, w => w.Contains("netto"));
    }

    [Fact]
    public void OpenedDraft_KeepsStoredPriceMode_AfterSenderSettingChanged()
    {
        var vm = EditorFor(_netId);
        FillPriced(vm);
        Assert.True(vm.TrySave());
        var id = vm.InvoiceId!.Value;

        Services.Senders.Update(Services.Senders.Get(_netId)! with { PriceMode = PriceMode.Gross });
        var reopened = new InvoiceEditorViewModel(Services, Ui, Services.Invoices.Get(id));

        Assert.Equal(PriceMode.Net, reopened.PriceMode);
        Assert.Equal("€ netto", reopened.Lines[0].PriceUnitLabel);
        Assert.False(reopened.IsDirty);
        Assert.Contains(reopened.Warnings, w => w.Contains("inzwischen auf Bruttopreisen"));
    }

    [Fact]
    public void RecentLines_OnlyFromSamePriceMode()
    {
        var net = EditorFor(_netId);
        FillPriced(net, "100");
        Assert.True(net.TrySave());
        var gross = EditorFor(_grossId);
        FillPriced(gross, "238");
        gross.Number = "RE-2";
        Assert.True(gross.TrySave());

        var vm = EditorFor(_netId);
        Assert.Equal(100m, Assert.Single(vm.RecentLines).UnitPrice);
        vm.SelectedSender = vm.Senders.Single(s => s.Id == _grossId);
        Assert.Equal(238m, Assert.Single(vm.RecentLines).UnitPrice);
    }

    [Fact]
    public void Correction_OfNetInvoice_StaysNet_AndIsValid()
    {
        var invoice = Samples.All().Single(c => c.Name == "netto_gemischt_tsd").Invoice with { SenderId = _netId, Number = "RE-N1" };
        var id = Services.Invoices.CreateDraft(invoice);
        Assert.True(Services.Workflow.Finalize(id).Success);
        Services.Senders.Update(Services.Senders.Get(_netId)! with { PriceMode = PriceMode.Gross });

        var main = new MainViewModel(Services, Ui);
        main.Selected = main.Invoices.Single(r => r.Number == "RE-N1");
        main.CancelCommand.Execute(null);
        var editor = Assert.Single(Ui.OpenedEditors);

        Assert.Equal(PriceMode.Net, editor.PriceMode);
        Assert.Contains("Stornobetrag: 610,49 €", Totals(editor));
        Assert.DoesNotContain(editor.Warnings, w => w.Contains("Preis"));
        Assert.DoesNotContain(editor.Issues, i => i.Contains("Preis"));
    }

    [Fact]
    public void ExternalCorrection_TakesPriceModeOfSender()
    {
        var main = new MainViewModel(Services, Ui);
        main.SenderFilter = main.SenderOptions.Single(o => o.Value == _netId);
        main.ExternalCorrectionCommand.Execute(null);
        Assert.Equal(PriceMode.Net, Assert.Single(Ui.OpenedEditors).PriceMode);
    }

    [Fact]
    public void SendersPage_SavesPriceMode_AndMarksDirty()
    {
        var page = new SendersViewModel(Services, Ui);
        page.Selected = page.Items.Single(s => s.Id == _grossId);
        Assert.Equal(PriceMode.Gross, page.PriceMode);
        Assert.Equal(["Bruttopreise (inkl. USt)", "Nettopreise (zzgl. USt)"], page.PriceModeOptions.Select(o => o.Label));

        page.PriceMode = PriceMode.Net;
        Assert.True(page.IsDirty);
        Assert.True(page.TrySave());
        Assert.Equal(PriceMode.Net, Services.Senders.Get(_grossId)!.PriceMode);
    }
}
