using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Stammdaten-Fenster (Absendefirmen, Empfänger): Prüfen und Bereinigen beim Speichern, Rückfrage bei ungespeicherten Änderungen.</summary>
public sealed class MasterDataUiTests : AppTestContext
{
    // ------------------------------------------------------------------ Fenster aus dem Menü

    [Fact]
    public void ShowSenders_OpensWindow_AndRefreshesFilterAfterwards()
    {
        var main = Main();
        var before = main.SenderOptions.Count; // „Alle Firmen“ und die vorhandene Firma
        AddSender();                       // z. B. im Fenster angelegt
        main.ShowSendersCommand.Execute(null);

        Assert.IsType<SendersViewModel>(Assert.Single(Ui.OpenedWindows));
        Assert.Equal(before + 1, main.SenderOptions.Count);
    }

    [Fact]
    public void ShowRecipients_OpensFreshViewModel()
    {
        var main = Main();
        main.ShowRecipientsCommand.Execute(null);
        main.ShowRecipientsCommand.Execute(null);
        Assert.Equal(2, Ui.OpenedWindows.OfType<RecipientsViewModel>().Distinct().Count());
    }

    // ------------------------------------------------------------------ Speichern: prüfen und bereinigen

    [Fact]
    public void Recipients_NewAgain_AfterDiscarding_StartsEmpty()
    {
        var vm = new RecipientsViewModel(Services, Ui);
        vm.NewCommand.Execute(null);
        vm.Name = "Verworfen GmbH";
        vm.City = "Nirgendwo";
        Ui.AskAnswer = false; // „Nein“: nicht speichern
        vm.NewCommand.Execute(null);
        Assert.Equal("", vm.Name);
        Assert.Equal("", vm.City);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void Recipients_Save_CleansControlCharacters()
    {
        var vm = new RecipientsViewModel(Services, Ui);
        vm.NewCommand.Execute(null);
        vm.Name = "Kunde\vAbteilung";
        vm.Street = "Weg\t1";
        vm.DefaultContact = "Frau\u0001 X";
        vm.SaveCommand.Execute(null);

        var stored = Services.Recipients.Search(null).Single();
        Assert.Equal("Kunde\nAbteilung", stored.Address.Name);
        Assert.Equal("Weg 1", stored.Address.Street);
        Assert.Equal("Frau X", stored.DefaultContact);
    }

    [Fact]
    public void MasterData_Save_ValidatesAndNormalizesVatId()
    {
        var vm = new RecipientsViewModel(Services, Ui);
        vm.NewCommand.Execute(null);
        vm.Name = "Kunde AG"; vm.Street = "Weg 1"; vm.Postcode = "12345"; vm.City = "Ort"; vm.CountryCode = "AT";
        vm.VatId = "123456789";
        vm.SaveCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.Contains("USt-IdNr. ist ungültig"));
        Assert.Empty(Services.Recipients.Search(null));

        vm.VatId = "at u12 345 678";
        vm.SaveCommand.Execute(null);
        Assert.Equal("ATU12345678", Services.Recipients.Search(null).Single().VatId);

        var page = new SendersViewModel(Services, Ui);
        page.NewCommand.Execute(null);
        page.ShortName = "Service"; page.Name = "Muster Service GmbH";
        page.Iban = "DE89 3704 0044 0532 0130 00";
        page.VatId = "888888888";
        var before = Services.Senders.List().Count;
        page.SaveCommand.Execute(null);
        Assert.Equal(before, Services.Senders.List().Count);
    }

    [Fact]
    public void Senders_Save_RejectsDuplicateAndTooLongShortName()
    {
        var existing = Services.Senders.List().First().ShortName;
        var page = new SendersViewModel(Services, Ui);
        page.NewCommand.Execute(null);
        page.Name = "Muster Service GmbH";
        page.VatId = "DE888888888";
        page.Iban = "DE89 3704 0044 0532 0130 00";
        var before = Services.Senders.List().Count;

        page.ShortName = existing.ToUpperInvariant();
        page.SaveCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.Contains("schon von einer anderen Absendefirma"));

        page.ShortName = new string('x', SenderRules.MaxShortNameLength + 1);
        page.SaveCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.Contains("zu lang"));
        Assert.Equal(before, Services.Senders.List().Count);
    }

    [Fact]
    public void Senders_Save_ValidatesIban()
    {
        var page = new SendersViewModel(Services, Ui);
        page.NewCommand.Execute(null);
        page.ShortName = "Service";
        page.Name = "Muster Service GmbH";
        page.VatId = "DE888888888";
        page.Iban = "DE00 1234";
        page.SaveCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.Contains("IBAN"));
        Assert.Single(Services.Senders.List());

        page.Iban = "DE89 3704 0044 0532 0130 00";
        page.SaveCommand.Execute(null);
        Assert.Equal(2, Services.Senders.List().Count);
    }

    // ------------------------------------------------------------------ Rückfrage bei ungespeicherten Änderungen

    [Fact]
    public void MasterData_ConfirmClose_AsksForUnsavedChanges()
    {
        var id = Services.Recipients.Insert(new Recipient { Address = new Address { Name = "Kunde A", Street = "Weg 1", Postcode = "11111", City = "Ort" } });
        var vm = new RecipientsViewModel(Services, Ui);
        Assert.True(vm.ConfirmClose()); // nichts geändert → ohne Rückfrage
        Assert.DoesNotContain(Ui.Messages, m => m.StartsWith("ASK:"));

        vm.Selected = vm.Items.Single(r => r.Id == id);
        vm.Street = "Neu 2";
        Ui.AskAnswer = null;                       // Abbrechen → Fenster bleibt offen
        Assert.False(vm.ConfirmClose());
        Ui.AskAnswer = true;                       // Ja → speichern und schließen
        Assert.True(vm.ConfirmClose());
        Assert.Equal("Neu 2", Services.Recipients.Get(id)!.Address.Street);

        var senders = new SendersViewModel(Services, Ui);
        senders.NewCommand.Execute(null);
        senders.ShortName = "NEU";
        Ui.AskAnswer = false;                      // Nein → verwerfen
        Assert.True(senders.ConfirmClose());
        Assert.DoesNotContain(Services.Senders.List(), s => s.ShortName == "NEU");
    }

    private (long A, long B) TwoRecipients()
    {
        var a = Services.Recipients.Insert(new Recipient { Address = new Address { Name = "Kunde A", Street = "Weg 1", Postcode = "11111", City = "Ort" } });
        var b = Services.Recipients.Insert(new Recipient { Address = new Address { Name = "Kunde B", Street = "Weg 2", Postcode = "22222", City = "Ort" } });
        return (a, b);
    }

    [Fact]
    public void Recipients_DirtySwitch_Cancel_StaysOnRecord()
    {
        var (a, b) = TwoRecipients();
        var vm = new RecipientsViewModel(Services, Ui);
        vm.Selected = vm.Items.Single(r => r.Id == a);
        Assert.False(vm.IsDirty); // Füllen zählt nicht als Änderung

        vm.Street = "Neue Straße 5";
        Assert.True(vm.IsDirty);
        Ui.AskAnswer = null; // Abbrechen
        vm.Selected = vm.Items.Single(r => r.Id == b);

        Assert.Equal(a, vm.Selected!.Id);
        Assert.Equal("Neue Straße 5", vm.Street);
        Assert.Contains(Ui.Messages, m => m.StartsWith("ASK: Die Änderungen an „Kunde A“ sind noch nicht gespeichert"));
        Assert.Equal("Weg 1", Services.Recipients.Get(a)!.Address.Street);
    }

    [Fact]
    public void Recipients_DirtySwitch_No_Discards_Yes_Saves()
    {
        var (a, b) = TwoRecipients();
        var vm = new RecipientsViewModel(Services, Ui);
        vm.Selected = vm.Items.Single(r => r.Id == a);
        vm.Street = "Verworfen 1";
        Ui.AskAnswer = false; // Nein = verwerfen
        vm.Selected = vm.Items.Single(r => r.Id == b);
        Assert.Equal(b, vm.Selected!.Id);
        Assert.Equal("Weg 2", vm.Street);
        Assert.False(vm.IsDirty);
        Assert.Equal("Weg 1", Services.Recipients.Get(a)!.Address.Street);

        vm.Street = "Gespeichert 2";
        Ui.AskAnswer = true; // Ja = speichern
        vm.Selected = vm.Items.Single(r => r.Id == a);
        Assert.Equal(a, vm.Selected!.Id);
        Assert.Equal("Weg 1", vm.Street);
        Assert.Equal("Gespeichert 2", Services.Recipients.Get(b)!.Address.Street);
    }

    [Fact]
    public void Recipients_DirtySearch_Cancel_KeepsSearchAndRecord()
    {
        var (a, _) = TwoRecipients();
        var vm = new RecipientsViewModel(Services, Ui);
        vm.Selected = vm.Items.Single(r => r.Id == a);
        vm.Street = "Neu 1";
        Ui.AskAnswer = null;
        vm.Search = "Kunde B";
        Assert.Equal("", vm.Search);
        Assert.Equal(a, vm.Selected!.Id);
        Assert.Equal("Neu 1", vm.Street);
        Assert.Equal(2, vm.Items.Count);
    }

    [Fact]
    public void Recipients_DirtySave_Fails_StaysOnRecord()
    {
        var (a, b) = TwoRecipients();
        var vm = new RecipientsViewModel(Services, Ui);
        vm.Selected = vm.Items.Single(r => r.Id == a);
        vm.Name = ""; // ungültig
        Ui.AskAnswer = true;
        vm.Selected = vm.Items.Single(r => r.Id == b);
        Assert.Equal(a, vm.Selected!.Id);
        Assert.Contains(Ui.Messages, m => m == "ERROR: Name fehlt.");
    }

    [Fact]
    public void Senders_DirtySwitch_Yes_Saves_AndSwitches()
    {
        var second = Services.Senders.Insert(Samples.ServiceSender() with { Id = 0 });
        var vm = new SendersViewModel(Services, Ui);
        Assert.False(vm.IsDirty);
        vm.Selected = vm.Items.Single(s => s.Id == SenderId);
        vm.ContactPhone = "0123 456";
        Assert.True(vm.IsDirty);

        Ui.AskAnswer = true;
        vm.Selected = vm.Items.Single(s => s.Id == second);
        Assert.Equal(second, vm.Selected!.Id);
        Assert.False(vm.IsDirty);
        Assert.Equal("0123 456", Services.Senders.Get(SenderId)!.ContactPhone);

        // Neu: ebenfalls Rückfrage
        vm.ContactPhone = "999";
        Ui.AskAnswer = null;
        vm.NewCommand.Execute(null);
        Assert.Equal(second, vm.Selected!.Id);
        Assert.Equal("999", vm.ContactPhone);
    }

    // ------------------------------------------------------------------ Datenzugriff scheitert beim Wechsel (Bindung)

    [Fact]
    public void Recipients_DirtySwitch_Yes_DatabaseFails_StaysOnRecordWithInput()
    {
        var (a, b) = TwoRecipients();
        var vm = new RecipientsViewModel(Services, Ui);
        vm.Selected = vm.Items.Single(r => r.Id == a);
        vm.Street = "Neue Straße 5";
        Ui.AskAnswer = true; // Ja = speichern
        BreakDatabase();

        vm.Selected = vm.Items.Single(r => r.Id == b);

        Assert.Equal(a, vm.Selected!.Id);
        Assert.Equal("Neue Straße 5", vm.Street);
        Assert.True(vm.IsDirty);
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Der Zugriff auf die Daten ist fehlgeschlagen"));
    }

    [Fact]
    public void Senders_Switch_DatabaseFails_ClearsSelectionAndFields()
    {
        var second = Services.Senders.Insert(Samples.ServiceSender() with { Id = 0 });
        var vm = new SendersViewModel(Services, Ui);
        vm.Selected = vm.Items.Single(s => s.Id == SenderId);
        BreakDatabase();

        vm.Selected = vm.Items.Single(s => s.Id == second);

        // weder Liste „Service“ mit den Feldern von „Etiketten“ noch umgekehrt
        Assert.Null(vm.Selected);
        Assert.False(vm.IsEditing);
        Assert.Equal(new SenderCompany().ShortName, vm.ShortName);
        Assert.False(vm.IsDirty);
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Der Zugriff auf die Daten ist fehlgeschlagen"));
    }
}
