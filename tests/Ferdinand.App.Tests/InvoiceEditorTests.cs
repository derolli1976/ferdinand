using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Rechnungsmaske: Summen, Speichern und Laden, Finalisieren, Eingaben bereinigen, Empfängerwechsel.</summary>
public sealed class InvoiceEditorTests : AppTestContext
{
    // ------------------------------------------------------------------ Rechnen und prüfen

    [Fact]
    public void Editor_LiveTotals_AndLineTotal()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].Price = "12,00"; // 25 Tsd. × 12,00 = 300,00 (ohne Rundungsdifferenz)

        Assert.Equal("300,00 €", vm.Lines[0].LineTotal);
        Assert.Contains(vm.Totals, t => t.Label == "Gesamtbetrag" && t.Amount == "300,00 €" && t.Bold);
        Assert.Contains(vm.Totals, t => t.Label == "darin enthalten 19 % USt" && t.Amount == "47,90 €");
        Assert.DoesNotContain(vm.Totals, t => t.Label == "Rundungsdifferenz");
    }

    [Fact]
    public void Editor_RoundingCase_ShowsRoundingRow()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].Quantity = "1";
        vm.Lines[0].UnitKey = "STK";
        vm.Lines[0].Price = "1,22";

        Assert.Contains(vm.Totals, t => t.Label == "Rundungsdifferenz" && t.Amount == "-0,01 €");
        Assert.Contains(vm.Totals, t => t.Label == "Zahlbetrag" && t.Amount == "1,22 €");
        // dieselben Zeilen wie im PDF (InvoicePdfRenderer): Netto, USt, Summe, Rundung, Zahlbetrag
        Assert.Equal(["Nettobetrag", "zzgl. 19 % USt", "Summe", "Rundungsdifferenz", "Zahlbetrag"], vm.Totals.Select(t => t.Label));
        Assert.Contains(vm.Totals, t => t.Label == "Summe" && t.Amount == "1,23 €");
    }

    [Fact]
    public void Editor_ShowsIssues_UntilComplete()
    {
        var vm = NewEditor();
        Assert.True(vm.HasIssues);
        Assert.Contains(vm.Issues, i => i.Contains("Rechnungsnummer"));

        FillValid(vm);
        Assert.False(vm.HasIssues, string.Join("; ", vm.Issues));
        Assert.Equal("Bereit zum Finalisieren", vm.StatusText);
    }

    [Fact]
    public void Editor_RaisesPreviewRequest_OnChange()
    {
        var vm = NewEditor();
        int count = 0;
        vm.PreviewRequested += (_, _) => count++;
        vm.Lines[1].Name = "Neu";
        vm.FreeText = "Danke";
        Assert.True(count >= 2);
        Assert.True(vm.IsDirty);
    }

    [Fact]
    public void Editor_PickRecentText_AppliesAndResets()
    {
        var vm = NewEditor();
        vm.PickPaymentTerms = "Sofort fällig";
        Assert.Equal("Sofort fällig", vm.PaymentTerms);
        Assert.Null(vm.PickPaymentTerms);
    }

    [Fact]
    public void Editor_ControlCharacters_AreCleanedSilently()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.RecipientName = "Kunde\tAG";
        vm.FreeText = "Zeile 1\vZeile 2\u0001";
        vm.ContactPerson = "Frau\u0007 Muster";
        vm.Lines[0].Description = "Format\f50x30";
        vm.Lines[0].Name = "Etiketten\u001F";

        var inv = vm.BuildInvoice([]);
        Assert.Equal("Kunde AG", inv.Recipient.Address.Name);
        Assert.Equal("Zeile 1\nZeile 2", inv.FreeText);
        Assert.Equal("Frau Muster", inv.ContactPerson);
        Assert.Equal("Format\n50x30", inv.Lines[0].Description);
        Assert.Equal("Etiketten", inv.Lines[0].Name);
        Assert.False(vm.HasIssues, string.Join("; ", vm.Issues));
    }

    [Fact]
    public void Editor_HugeAmount_ShowsIssue_InsteadOfException()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].Quantity = "99999999999999999999";
        vm.Lines[0].Price = "99999999999999999999";

        Assert.Contains(InvoiceEditorViewModel.AmountTooLarge, vm.Issues);
        Assert.NotEqual("Bereit zum Finalisieren", vm.StatusText);
        Assert.Empty(vm.Totals);

        // Speichern/Finalisieren: Meldung statt OverflowException im Repository
        Assert.False(vm.TrySave());
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Speichern nicht möglich") && m.Contains("Betrag zu groß"));
        vm.FinalizeInvoiceCommand.Execute(null);
        Assert.Null(vm.InvoiceId);

        vm.Lines[0].Quantity = "1";
        vm.Lines[0].Price = "1";
        Assert.False(vm.HasIssues, string.Join("; ", vm.Issues));
    }

    // ------------------------------------------------------------------ Speichern, Laden, Finalisieren

    [Fact]
    public void Editor_Save_CreatesDraft_AndRecipientOnce()
    {
        var vm = NewEditor();
        FillValid(vm);
        Assert.True(vm.TrySave());
        vm.RecipientVatId = "DE123456789";
        Assert.True(vm.TrySave());

        var recipients = Services.Recipients.Search(null);
        var r = Assert.Single(recipients);
        Assert.Equal("DE123456789", r.VatId);

        var stored = Services.Invoices.Get(vm.InvoiceId!.Value)!;
        Assert.Equal(InvoiceStatus.Draft, stored.Status);
        Assert.Equal(r.Id, stored.RecipientId);
        Assert.Equal(25m, Assert.Single(stored.Lines).Quantity);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void Editor_Save_WithInvalidNumber_IsRejected()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].Price = "zwölf";
        Assert.False(vm.TrySave());
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR") && m.Contains("Einzelpreis"));
        Assert.Null(vm.InvoiceId);
    }

    [Fact]
    public void Editor_LoadExisting_RoundTrips()
    {
        var original = Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with { SenderId = SenderId };
        var id = Services.Invoices.CreateDraft(original);

        var vm = new InvoiceEditorViewModel(Services, Ui, Services.Invoices.Get(id));
        Assert.False(vm.IsDirty);
        var rebuilt = vm.BuildInvoice([]);

        Assert.Equal(original.Lines, rebuilt.Lines);
        Assert.Equal(original.Recipient.Address, rebuilt.Recipient.Address);
        Assert.Equal(original.Number, rebuilt.Number);
        Assert.Equal(original.DueDate, rebuilt.DueDate);
    }

    [Fact]
    public void Editor_Finalize_CreatesArchivedInvoice_AndCloses()
    {
        var vm = NewEditor();
        FillValid(vm);
        bool? closed = null;
        vm.CloseRequested += (_, saved) => closed = saved;

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.True(closed);
        var stored = Services.Invoices.Get(vm.InvoiceId!.Value)!;
        Assert.Equal(InvoiceStatus.Finalized, stored.Status);
        Assert.True(Services.Workflow.VerifyArchive(stored.Id));
        Assert.Single(Ui.OpenedFiles); // "PDF jetzt öffnen?" bejaht
    }

    [Fact]
    public void Editor_Finalize_Declined_KeepsDraft()
    {
        var vm = NewEditor();
        FillValid(vm);
        Ui.ConfirmAnswer = false;
        vm.FinalizeInvoiceCommand.Execute(null);
        Assert.Equal(InvoiceStatus.Draft, Services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    // ------------------------------------------------------------------ Empfängerwechsel

    private (Recipient A, Recipient B) TwoRecipients()
    {
        Recipient Make(string name, string contact) => new()
        {
            Address = new Address { Name = name, Street = "Weg 1", Postcode = "12345", City = "Stadt" },
            DefaultContact = contact,
        };
        var a = Services.Recipients.Insert(Make("Kunde A", "Herr A"));
        var b = Services.Recipients.Insert(Make("Kunde B", "Frau B"));
        return (Services.Recipients.Get(a)!, Services.Recipients.Get(b)!);
    }

    [Fact]
    public void Editor_RecipientChange_ReplacesDefaultContact_AndResetsDelivery()
    {
        TwoRecipients();
        var vm = NewEditor();
        vm.SelectedRecipient = vm.Recipients.Single(r => r.Address.Name == "Kunde A");
        Assert.Equal("Herr A", vm.ContactPerson);
        vm.HasDeliveryAddress = true;
        vm.DeliveryName = "Lager A";
        vm.DeliveryCity = "Lagerstadt";
        vm.DeliveryCountry = "AT";

        vm.SelectedRecipient = vm.Recipients.Single(r => r.Address.Name == "Kunde B");
        Assert.Equal("Kunde B", vm.RecipientName);
        Assert.Equal("Frau B", vm.ContactPerson);
        Assert.False(vm.HasDeliveryAddress);
        Assert.Equal("", vm.DeliveryName);
        Assert.Equal("", vm.DeliveryCity);
        Assert.Equal("DE", vm.DeliveryCountry);
    }

    [Fact]
    public void Editor_RecipientChange_KeepsOwnContact()
    {
        TwoRecipients();
        var vm = NewEditor();
        vm.SelectedRecipient = vm.Recipients.Single(r => r.Address.Name == "Kunde A");
        vm.ContactPerson = "Einkauf, Frau X";

        vm.SelectedRecipient = vm.Recipients.Single(r => r.Address.Name == "Kunde B");
        Assert.Equal("Einkauf, Frau X", vm.ContactPerson);
    }

    [Fact]
    public void Editor_RecipientChange_AfterLoadingDraft_UsesStoredRecipient()
    {
        var (a, _) = TwoRecipients();
        var id = Services.Invoices.CreateDraft(Samples.All().First().Invoice with
        {
            SenderId = SenderId, RecipientId = a.Id, Recipient = a, ContactPerson = "Herr A",
            DeliveryAddress = new Address { Name = "Lager A", Street = "Hof 2", Postcode = "11111", City = "Lagerstadt" },
        });
        var vm = new InvoiceEditorViewModel(Services, Ui, Services.Invoices.Get(id));
        Assert.True(vm.HasDeliveryAddress);

        vm.SelectedRecipient = vm.Recipients.Single(r => r.Address.Name == "Kunde B");
        Assert.Equal("Frau B", vm.ContactPerson);
        Assert.False(vm.HasDeliveryAddress);
    }

    [Fact]
    public void Editor_SenderChange_DatabaseFails_IsReported_AndSenderStays()
    {
        // Setter einer Bindung: WPF finge die Ausnahme still ab – neue Firma mit Briefbogen und Layout der bisherigen
        var second = AddSender(Samples.ServiceSender());
        var vm = NewEditor();
        var first = vm.SelectedSender;
        BreakDatabase();

        vm.SelectedSender = vm.Senders.Single(s => s.Id == second);

        Assert.Same(first, vm.SelectedSender);
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Der Zugriff auf die Daten ist fehlgeschlagen") && m.EndsWith("Die Absendefirma wurde nicht gewechselt."));
    }
}
