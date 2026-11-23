using ERechnung.App.Services;
using ERechnung.App.ViewModels;
using ERechnung.Application;
using ERechnung.Core.Model;
using ERechnung.Output.Tests;
using Microsoft.Data.Sqlite;

namespace ERechnung.App.Tests;

/// <summary>Phase 7: Kundennummer in Rechnungsmaske und Empfänger-Stamm, Admin-PIN für Absendefirmen und Layout.</summary>
public sealed class Phase7UiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "erechnung-app-tests", Guid.NewGuid().ToString("N"));
    private readonly AppServices _services;
    private readonly FakeUi _ui = new();

    public Phase7UiTests()
    {
        _services = new AppServices(new AppSettings { DataDirectory = _dir });
        _services.Senders.Insert(Samples.Sender() with { Id = 0 });
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private InvoiceEditorViewModel NewEditor(Invoice? existing = null) => new(_services, _ui, existing);

    private static void FillValid(InvoiceEditorViewModel vm, string number = "RE-1", string name = "Müller GmbH")
    {
        vm.Number = number;
        vm.RecipientName = name;
        vm.RecipientStreet = "Kundenweg 5";
        vm.RecipientPostcode = "54321";
        vm.RecipientCity = "Kundenstadt";
        vm.Lines[0].Name = "Etiketten";
        vm.Lines[0].Quantity = "25";
        vm.Lines[0].UnitKey = "TSD";
        vm.Lines[0].GrossPrice = "12,50";
    }

    /// <summary>Speichert eine erste Rechnung an „Müller GmbH“ und öffnet den Entwurf erneut.</summary>
    private (InvoiceEditorViewModel Editor, long RecipientId) SavedDraft()
    {
        var first = NewEditor();
        FillValid(first);
        Assert.True(first.TrySave());
        return (NewEditor(_services.Invoices.Get(first.InvoiceId!.Value)), first.RecipientId!.Value);
    }

    // ------------------------------------------------------------------ Rechnungsmaske

    [Fact]
    public void NewCustomer_GetsAutomaticNumber_ShownInFieldAndDraft()
    {
        var vm = NewEditor();
        FillValid(vm);
        Assert.True(vm.TrySave());

        Assert.Equal("10001", vm.RecipientCustomerNumber);
        Assert.Equal("10001", _services.Recipients.Get(vm.RecipientId!.Value)!.CustomerNumber);
        Assert.Equal("10001", _services.Invoices.Get(vm.InvoiceId!.Value)!.Recipient.CustomerNumber);
    }

    [Fact]
    public void TypoInName_UpdatesSameCustomer_WithoutQuestion()
    {
        var (vm, recipientId) = SavedDraft();
        vm.RecipientName = "Müler GmbH";
        Assert.True(vm.TrySave());

        Assert.DoesNotContain(_ui.Messages, m => m.StartsWith("ASK:"));
        Assert.Single(_services.Recipients.Search(null));
        Assert.Equal("Müler GmbH", _services.Recipients.Get(recipientId)!.Address.Name);
        Assert.Equal("10001", vm.RecipientCustomerNumber);
    }

    [Fact]
    public void OtherName_Yes_RenamesCustomer_KeepsNumber()
    {
        var (vm, recipientId) = SavedDraft();
        vm.RecipientName = "Schulze Etiketten AG";
        _ui.AskAnswer = true;
        Assert.True(vm.TrySave());

        Assert.Contains(_ui.Messages, m => m.Contains("„Müller GmbH“ → „Schulze Etiketten AG“"));
        Assert.Single(_services.Recipients.Search(null));
        Assert.Equal("Schulze Etiketten AG", _services.Recipients.Get(recipientId)!.Address.Name);
        Assert.Equal(recipientId, vm.RecipientId);
    }

    [Fact]
    public void OtherName_No_CreatesNewCustomer_WithNewNumber()
    {
        var (vm, recipientId) = SavedDraft();
        vm.RecipientName = "Schulze Etiketten AG";
        _ui.AskAnswer = false;
        Assert.True(vm.TrySave());

        Assert.Equal("Müller GmbH", _services.Recipients.Get(recipientId)!.Address.Name);
        Assert.NotEqual(recipientId, vm.RecipientId);
        Assert.Equal("10002", vm.RecipientCustomerNumber);
        Assert.Equal("10002", _services.Invoices.Get(vm.InvoiceId!.Value)!.Recipient.CustomerNumber);
    }

    [Fact]
    public void AfterNo_SelectionFollowsNewCustomer_AndOldNumberSwitchesBack()
    {
        var (vm, oldId) = SavedDraft();
        Assert.Equal(oldId, vm.SelectedRecipient?.Id);
        vm.RecipientName = "Schulze Etiketten AG";
        _ui.AskAnswer = false;
        Assert.True(vm.TrySave());
        var newId = vm.RecipientId!.Value;
        Assert.Equal(newId, vm.SelectedRecipient?.Id);       // Auswahl zeigt den neu angelegten Kunden
        Assert.False(vm.IsDirty);

        vm.RecipientCustomerNumber = "10001";                 // zurück zum ursprünglichen Kunden
        Assert.Equal(oldId, vm.RecipientId);
        Assert.Equal(oldId, vm.SelectedRecipient?.Id);
        Assert.Equal("Müller GmbH", vm.RecipientName);
        Assert.True(vm.TrySave());
        Assert.Equal("Schulze Etiketten AG", _services.Recipients.Get(newId)!.Address.Name);
        Assert.Equal(oldId, _services.Invoices.Get(vm.InvoiceId!.Value)!.RecipientId);
    }

    [Fact]
    public void AfterYes_SelectionShowsRenamedCustomer()
    {
        var (vm, id) = SavedDraft();
        vm.RecipientName = "Schulze Etiketten AG";
        _ui.AskAnswer = true;
        Assert.True(vm.TrySave());
        Assert.Equal("Schulze Etiketten AG", vm.SelectedRecipient?.Address.Name);
        Assert.Equal("Schulze Etiketten AG", vm.Recipients.Single(r => r.Id == id).Address.Name);
    }

    [Fact]
    public void OtherName_Cancel_SavesNothing()
    {
        var (vm, recipientId) = SavedDraft();
        vm.RecipientName = "Schulze Etiketten AG";
        _ui.AskAnswer = null;
        Assert.False(vm.TrySave());

        Assert.True(vm.IsDirty);
        Assert.Equal("Müller GmbH", _services.Recipients.Get(recipientId)!.Address.Name);
        Assert.Equal("Müller GmbH", _services.Invoices.Get(vm.InvoiceId!.Value)!.Recipient.Address.Name);
    }

    [Fact]
    public void NewRecipientButton_ClearsFieldsAndLink_NewCustomerIsCreated()
    {
        var (vm, recipientId) = SavedDraft();
        vm.ContactPerson = "Herr Müller";
        vm.NewRecipientCommand.Execute(null);

        Assert.Null(vm.RecipientId);
        Assert.Equal("", vm.RecipientName);
        Assert.Equal("", vm.RecipientCustomerNumber);
        Assert.Equal("", vm.ContactPerson);

        vm.RecipientName = "Neu AG"; vm.RecipientStreet = "Weg 1"; vm.RecipientPostcode = "11111"; vm.RecipientCity = "Ort";
        Assert.True(vm.TrySave());
        Assert.DoesNotContain(_ui.Messages, m => m.StartsWith("ASK:"));
        Assert.Equal(2, _services.Recipients.Search(null).Count);
        Assert.Equal("Müller GmbH", _services.Recipients.Get(recipientId)!.Address.Name);
        Assert.Equal("10002", vm.RecipientCustomerNumber);
    }

    [Fact]
    public void TypingExistingNumber_TakesOverThatCustomer()
    {
        var other = _services.Recipients.Insert(new Recipient
        {
            CustomerNumber = "K-0815", DefaultContact = "Frau Schulze",
            Address = new Address { Name = "Schulze AG", Street = "Ring 2", Postcode = "22222", City = "Stadt" },
        });
        var vm = NewEditor();
        vm.RecipientCustomerNumber = "k-0815";

        Assert.Equal(other, vm.RecipientId);
        Assert.Equal("Schulze AG", vm.RecipientName);
        Assert.Equal("Ring 2", vm.RecipientStreet);
        Assert.Equal("Frau Schulze", vm.ContactPerson);
        Assert.Equal("K-0815", vm.RecipientCustomerNumber);
    }

    [Fact]
    public void UnknownNumber_WhileLinked_IsRejectedWithHint()
    {
        var (vm, recipientId) = SavedDraft();
        vm.RecipientCustomerNumber = "99999";

        Assert.Contains(_ui.Messages, m => m.StartsWith("INFO: Die Kundennummer „99999“ gibt es noch nicht"));
        Assert.Equal("10001", vm.RecipientCustomerNumber);
        Assert.Equal(recipientId, vm.RecipientId);
    }

    [Fact]
    public void OwnNumber_ForNewCustomer_IsUsed()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.RecipientCustomerNumber = "KD-77";
        Assert.True(vm.TrySave());
        Assert.Equal("KD-77", _services.Recipients.Get(vm.RecipientId!.Value)!.CustomerNumber);
        Assert.Equal("KD-77", vm.RecipientCustomerNumber);
    }

    [Fact]
    public void TooLongOwnNumber_IsRejected()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.RecipientCustomerNumber = new string('1', CustomerNumbers.MaxLength + 1);
        Assert.False(vm.TrySave());
        Assert.Contains(_ui.Messages, m => m.Contains("zu lang"));
        Assert.Empty(_services.Recipients.Search(null));
    }

    [Fact]
    public void ReopenedDraft_ShowsCurrentNumberOfLinkedCustomer()
    {
        var (vm, recipientId) = SavedDraft();
        _services.Recipients.Update(_services.Recipients.Get(recipientId)! with { CustomerNumber = "M-1" });

        var reopened = NewEditor(_services.Invoices.Get(vm.InvoiceId!.Value));
        Assert.Equal("M-1", reopened.RecipientCustomerNumber);
        Assert.Equal(recipientId, reopened.SelectedRecipient?.Id); // Verknüpfung in der Auswahl sichtbar
        Assert.Equal("Müller GmbH", reopened.RecipientName);
        Assert.False(reopened.IsDirty);
    }

    [Fact]
    public void DraftWithoutLink_ButKnownNumber_IsLinkedOnOpen_AndSavesWithoutError()
    {
        var kunde = _services.Recipients.Insert(new Recipient
        {
            CustomerNumber = "K-1", Address = new Address { Name = "Müller GmbH", Street = "Alt 1", Postcode = "11111", City = "Ort" },
        });
        var draft = Samples.Invoice("RE-9") with
        {
            SenderId = _services.Senders.List().First().Id, RecipientId = null,
            Recipient = Samples.Invoice("RE-9").Recipient with { CustomerNumber = "K-1", Address = new Address { Name = "Müller GmbH", Street = "Neu 2", Postcode = "11111", City = "Ort" } },
        };
        var vm = NewEditor(_services.Invoices.Get(_services.Invoices.CreateDraft(draft)));

        Assert.Equal(kunde, vm.RecipientId);
        Assert.Equal(kunde, vm.SelectedRecipient?.Id);
        Assert.True(vm.TrySave());
        Assert.Equal("Neu 2", _services.Recipients.Get(kunde)!.Address.Street);
        Assert.Single(_services.Recipients.Search(null));
    }

    // ------------------------------------------------------------------ Empfänger-Stamm

    [Fact]
    public void Recipients_NewWithoutNumber_GetsAutomatic_OwnNumberAndDuplicateCheck()
    {
        var page = new RecipientsViewModel(_services, _ui);
        page.NewCommand.Execute(null);
        page.Name = "A GmbH";
        Assert.True(page.TrySave());
        Assert.Equal("10001", page.CustomerNumber);

        page.NewCommand.Execute(null);
        page.Name = "B GmbH";
        page.CustomerNumber = "10001";
        Assert.False(page.TrySave());
        Assert.Contains(_ui.Messages, m => m.Contains("gehört schon zu „A GmbH“"));

        page.CustomerNumber = "B-1";
        Assert.True(page.TrySave());
        Assert.Equal("B-1", _services.Recipients.GetByCustomerNumber("b-1")!.CustomerNumber);
    }

    [Fact]
    public void Recipients_ChangeNumberOfExistingCustomer()
    {
        var id = _services.Recipients.Insert(new Recipient { Address = new Address { Name = "A GmbH" } });
        var page = new RecipientsViewModel(_services, _ui);
        page.Selected = page.Items.Single(r => r.Id == id);
        Assert.Equal("10001", page.CustomerNumber);
        page.CustomerNumber = "A-1";
        Assert.True(page.TrySave());
        Assert.Equal("A-1", _services.Recipients.Get(id)!.CustomerNumber);
    }

    // ------------------------------------------------------------------ Admin-PIN

    private void SetPinInOtherSession(string pin) =>
        new AdminLock(new ERechnung.Data.SettingsRepository(_services.Database)).SetPin(pin);

    [Fact]
    public void Senders_WithoutPin_AreEditable()
    {
        var page = new SendersViewModel(_services, _ui);
        Assert.False(page.IsLocked);
        Assert.True(page.SaveCommand.CanExecute(null));
        Assert.True(page.EditLayoutCommand.CanExecute(null));
    }

    [Fact]
    public void Senders_WithPin_AreLocked_UntilUnlocked()
    {
        SetPinInOtherSession("4711");
        var page = new SendersViewModel(_services, _ui);

        Assert.True(page.IsLocked);
        Assert.False(page.CanEdit);
        foreach (var command in new[] { page.NewCommand, page.SaveCommand, page.UploadTemplateCommand, page.RemoveTemplateCommand, page.EditLayoutCommand })
            Assert.False(command.CanExecute(null));

        // Auch am Befehl vorbei (z. B. Rückfrage beim Schließen) wird nichts gespeichert
        Assert.False(page.TrySave());
        Assert.Contains(_ui.Messages, m => m.Contains("durch die Admin-PIN gesperrt"));

        _ui.PinAnswers.Enqueue("0000");
        page.UnlockCommand.Execute(null);
        Assert.True(page.IsLocked);
        Assert.Contains(_ui.Messages, m => m == "ERROR: Die PIN ist falsch.");

        _ui.PinAnswers.Enqueue("4711");
        page.UnlockCommand.Execute(null);
        Assert.False(page.IsLocked);
        Assert.True(page.SaveCommand.CanExecute(null));
        Assert.True(page.TrySave());

        Assert.False(new SendersViewModel(_services, _ui).IsLocked); // gilt für die ganze Sitzung
    }

    [Fact]
    public void LayoutEditor_RefusesSave_WhenLocked()
    {
        var sender = _services.Senders.List().First();
        var editor = new LayoutEditorViewModel(_services, _ui, sender);
        SetPinInOtherSession("4711");

        Assert.False(editor.TrySave());
        Assert.Contains(_ui.Messages, m => m.Contains("durch die Admin-PIN gesperrt"));
        Assert.Null(_services.Senders.GetLayout(sender.Id));
    }

    [Fact]
    public void AdminPin_SetChangeRemove_ViaMenu()
    {
        var main = new MainViewModel(_services, _ui, new SettingsStore(_dir, _dir, _dir));

        // festlegen (zu kurz → Fehler)
        _ui.PinAnswers.Enqueue("12");
        main.EditAdminPinCommand.Execute(null);
        Assert.False(_services.AdminLock.IsPinSet);
        Assert.Contains(_ui.Messages, m => m.Contains("mindestens 4 Zeichen"));

        _ui.PinAnswers.Enqueue("4711");
        main.EditAdminPinCommand.Execute(null);
        Assert.True(_services.AdminLock.IsPinSet);
        Assert.True(_services.AdminLock.IsUnlocked); // wer die PIN setzt, bleibt in dieser Sitzung entsperrt

        // ändern: falsche bisherige PIN
        _ui.PinAnswers.Enqueue("0000");
        main.EditAdminPinCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.Contains("Die PIN ist falsch.") && m.Contains("pin-reset"));

        // ändern
        _ui.PinAnswers.Enqueue("4711");
        _ui.PinAnswers.Enqueue("neu-123");
        main.EditAdminPinCommand.Execute(null);
        Assert.True(_services.AdminLock.Verify("neu-123"));

        // entfernen (leere neue PIN, Rückfrage bestätigt)
        _ui.PinAnswers.Enqueue("neu-123");
        _ui.PinAnswers.Enqueue("");
        main.EditAdminPinCommand.Execute(null);
        Assert.False(_services.AdminLock.IsPinSet);
        Assert.Contains(_ui.Messages, m => m.StartsWith("CONFIRM: Admin-PIN entfernen?"));
    }
}
