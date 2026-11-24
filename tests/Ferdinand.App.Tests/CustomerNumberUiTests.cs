using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Kundennummer in der Rechnungsmaske (Verknüpfung mit dem Empfänger-Stamm, Rückfrage bei neuem Namen) und im Empfänger-Stamm.</summary>
public sealed class CustomerNumberUiTests : AppTestContext
{
    private const string Mueller = "Müller GmbH";

    /// <summary>Speichert eine erste Rechnung an „Müller GmbH“ und öffnet den Entwurf erneut.</summary>
    private (InvoiceEditorViewModel Editor, long RecipientId) SavedDraft()
    {
        var first = NewEditor();
        FillValid(first, name: Mueller);
        Assert.True(first.TrySave());
        return (NewEditor(Services.Invoices.Get(first.InvoiceId!.Value)), first.RecipientId!.Value);
    }

    // ------------------------------------------------------------------ Rechnungsmaske

    [Fact]
    public void NewCustomer_GetsAutomaticNumber_ShownInFieldAndDraft()
    {
        var vm = NewEditor();
        FillValid(vm, name: Mueller);
        Assert.True(vm.TrySave());

        Assert.Equal("10001", vm.RecipientCustomerNumber);
        Assert.Equal("10001", Services.Recipients.Get(vm.RecipientId!.Value)!.CustomerNumber);
        Assert.Equal("10001", Services.Invoices.Get(vm.InvoiceId!.Value)!.Recipient.CustomerNumber);
    }

    [Fact]
    public void TypoInName_UpdatesSameCustomer_WithoutQuestion()
    {
        var (vm, recipientId) = SavedDraft();
        vm.RecipientName = "Müler GmbH";
        Assert.True(vm.TrySave());

        Assert.DoesNotContain(Ui.Messages, m => m.StartsWith("ASK:"));
        Assert.Single(Services.Recipients.Search(null));
        Assert.Equal("Müler GmbH", Services.Recipients.Get(recipientId)!.Address.Name);
        Assert.Equal("10001", vm.RecipientCustomerNumber);
    }

    [Fact]
    public void OtherName_Yes_RenamesCustomer_KeepsNumber()
    {
        var (vm, recipientId) = SavedDraft();
        vm.RecipientName = "Schulze Etiketten AG";
        Ui.AskAnswer = true;
        Assert.True(vm.TrySave());

        Assert.Contains(Ui.Messages, m => m.Contains("„Müller GmbH“ → „Schulze Etiketten AG“"));
        Assert.Single(Services.Recipients.Search(null));
        Assert.Equal("Schulze Etiketten AG", Services.Recipients.Get(recipientId)!.Address.Name);
        Assert.Equal(recipientId, vm.RecipientId);
    }

    [Fact]
    public void OtherName_No_CreatesNewCustomer_WithNewNumber()
    {
        var (vm, recipientId) = SavedDraft();
        vm.RecipientName = "Schulze Etiketten AG";
        Ui.AskAnswer = false;
        Assert.True(vm.TrySave());

        Assert.Equal("Müller GmbH", Services.Recipients.Get(recipientId)!.Address.Name);
        Assert.NotEqual(recipientId, vm.RecipientId);
        Assert.Equal("10002", vm.RecipientCustomerNumber);
        Assert.Equal("10002", Services.Invoices.Get(vm.InvoiceId!.Value)!.Recipient.CustomerNumber);
    }

    [Fact]
    public void AfterNo_SelectionFollowsNewCustomer_AndOldNumberSwitchesBack()
    {
        var (vm, oldId) = SavedDraft();
        Assert.Equal(oldId, vm.SelectedRecipient?.Id);
        vm.RecipientName = "Schulze Etiketten AG";
        Ui.AskAnswer = false;
        Assert.True(vm.TrySave());
        var newId = vm.RecipientId!.Value;
        Assert.Equal(newId, vm.SelectedRecipient?.Id);       // Auswahl zeigt den neu angelegten Kunden
        Assert.False(vm.IsDirty);

        vm.RecipientCustomerNumber = "10001";                 // zurück zum ursprünglichen Kunden
        Assert.Equal(oldId, vm.RecipientId);
        Assert.Equal(oldId, vm.SelectedRecipient?.Id);
        Assert.Equal("Müller GmbH", vm.RecipientName);
        Assert.True(vm.TrySave());
        Assert.Equal("Schulze Etiketten AG", Services.Recipients.Get(newId)!.Address.Name);
        Assert.Equal(oldId, Services.Invoices.Get(vm.InvoiceId!.Value)!.RecipientId);
    }

    [Fact]
    public void AfterYes_SelectionShowsRenamedCustomer()
    {
        var (vm, id) = SavedDraft();
        vm.RecipientName = "Schulze Etiketten AG";
        Ui.AskAnswer = true;
        Assert.True(vm.TrySave());
        Assert.Equal("Schulze Etiketten AG", vm.SelectedRecipient?.Address.Name);
        Assert.Equal("Schulze Etiketten AG", vm.Recipients.Single(r => r.Id == id).Address.Name);
    }

    [Fact]
    public void OtherName_Cancel_SavesNothing()
    {
        var (vm, recipientId) = SavedDraft();
        vm.RecipientName = "Schulze Etiketten AG";
        Ui.AskAnswer = null;
        Assert.False(vm.TrySave());

        Assert.True(vm.IsDirty);
        Assert.Equal("Müller GmbH", Services.Recipients.Get(recipientId)!.Address.Name);
        Assert.Equal("Müller GmbH", Services.Invoices.Get(vm.InvoiceId!.Value)!.Recipient.Address.Name);
    }

    [Fact]
    public void Editor_DuplicateWithOtherCustomer_DoesNotOverwriteOriginalRecipient()
    {
        var first = NewEditor();
        FillValid(first);
        first.RecipientVatId = "DE123456789";
        Assert.True(first.TrySave());
        var kundeId = first.RecipientId!.Value;

        // Duplizieren und anderen Kunden eintragen
        var copyId = Services.Invoices.Duplicate(first.InvoiceId!.Value, new DateOnly(2026, 12, 1));
        var copy = new InvoiceEditorViewModel(Services, Ui, Services.Invoices.Get(copyId));
        copy.RecipientName = "Andere GmbH";
        copy.RecipientStreet = "Andere Straße 1";
        copy.RecipientVatId = "DE999000111";
        Ui.AskAnswer = false; // Rückfrage „deutlich anderer Name“: Nein = als neuen Kunden anlegen
        Assert.True(copy.TrySave());
        Assert.Contains(Ui.Messages, m => m.StartsWith("ASK: Der Name von Kunde 10001"));

        var kunde = Services.Recipients.Get(kundeId)!;
        Assert.Equal("Kunde AG", kunde.Address.Name);
        Assert.Equal("DE123456789", kunde.VatId);
        Assert.Equal(2, Services.Recipients.Search(null).Count);
        Assert.NotEqual(kundeId, copy.RecipientId);

        // Gleicher Kunde mit geänderter Anschrift -> Stammsatz wird aktualisiert, kein neuer
        var again = new InvoiceEditorViewModel(Services, Ui, Services.Invoices.Get(first.InvoiceId!.Value));
        again.RecipientStreet = "Neuer Weg 9";
        Assert.True(again.TrySave());
        Assert.Equal("Neuer Weg 9", Services.Recipients.Get(kundeId)!.Address.Street);
        Assert.Equal(2, Services.Recipients.Search(null).Count);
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
        Assert.DoesNotContain(Ui.Messages, m => m.StartsWith("ASK:"));
        Assert.Equal(2, Services.Recipients.Search(null).Count);
        Assert.Equal("Müller GmbH", Services.Recipients.Get(recipientId)!.Address.Name);
        Assert.Equal("10002", vm.RecipientCustomerNumber);
    }

    [Fact]
    public void TypingExistingNumber_TakesOverThatCustomer()
    {
        var other = Services.Recipients.Insert(new Recipient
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

        Assert.Contains(Ui.Messages, m => m.StartsWith("INFO: Die Kundennummer „99999“ gibt es noch nicht"));
        Assert.Equal("10001", vm.RecipientCustomerNumber);
        Assert.Equal(recipientId, vm.RecipientId);
    }

    [Fact]
    public void OwnNumber_ForNewCustomer_IsUsed()
    {
        var vm = NewEditor();
        FillValid(vm, name: Mueller);
        vm.RecipientCustomerNumber = "KD-77";
        Assert.True(vm.TrySave());
        Assert.Equal("KD-77", Services.Recipients.Get(vm.RecipientId!.Value)!.CustomerNumber);
        Assert.Equal("KD-77", vm.RecipientCustomerNumber);
    }

    [Fact]
    public void TooLongOwnNumber_IsRejected()
    {
        var vm = NewEditor();
        FillValid(vm, name: Mueller);
        vm.RecipientCustomerNumber = new string('1', CustomerNumbers.MaxLength + 1);
        Assert.False(vm.TrySave());
        Assert.Contains(Ui.Messages, m => m.Contains("zu lang"));
        Assert.Empty(Services.Recipients.Search(null));
    }

    [Fact]
    public void ReopenedDraft_ShowsCurrentNumberOfLinkedCustomer()
    {
        var (vm, recipientId) = SavedDraft();
        Services.Recipients.Update(Services.Recipients.Get(recipientId)! with { CustomerNumber = "M-1" });

        var reopened = NewEditor(Services.Invoices.Get(vm.InvoiceId!.Value));
        Assert.Equal("M-1", reopened.RecipientCustomerNumber);
        Assert.Equal(recipientId, reopened.SelectedRecipient?.Id); // Verknüpfung in der Auswahl sichtbar
        Assert.Equal("Müller GmbH", reopened.RecipientName);
        Assert.False(reopened.IsDirty);
    }

    /// <summary>
    /// Entwurf ohne Verknüpfung, aber mit der Kundennummer eines Stammkunden: entsteht, wenn der Entwurf mit
    /// abgewähltem „Im Empfänger-Stamm speichern“ und einer noch freien Kundennummer gespeichert und der Kunde später im
    /// Empfänger-Stamm mit dieser Nummer angelegt wurde – oder wenn der verknüpfte Kunde gelöscht wurde.
    /// </summary>
    [Fact]
    public void DraftWithoutLink_ButKnownNumber_IsLinkedOnOpen_AndSavesWithoutError()
    {
        var kunde = Services.Recipients.Insert(new Recipient
        {
            CustomerNumber = "K-1", Address = new Address { Name = "Müller GmbH", Street = "Alt 1", Postcode = "11111", City = "Ort" },
        });
        var draft = Samples.Invoice("RE-9") with
        {
            SenderId = Services.Senders.List().First().Id, RecipientId = null,
            Recipient = Samples.Invoice("RE-9").Recipient with { CustomerNumber = "K-1", Address = new Address { Name = "Müller GmbH", Street = "Neu 2", Postcode = "11111", City = "Ort" } },
        };
        var vm = NewEditor(Services.Invoices.Get(Services.Invoices.CreateDraft(draft)));

        Assert.Equal(kunde, vm.RecipientId);
        Assert.Equal(kunde, vm.SelectedRecipient?.Id);
        Assert.True(vm.TrySave());
        Assert.Equal("Neu 2", Services.Recipients.Get(kunde)!.Address.Street);
        Assert.Single(Services.Recipients.Search(null));
    }

    // ------------------------------------------------------------------ Empfänger-Stamm

    [Fact]
    public void Recipients_NewWithoutNumber_GetsAutomatic_OwnNumberAndDuplicateCheck()
    {
        var page = new RecipientsViewModel(Services, Ui);
        page.NewCommand.Execute(null);
        page.Name = "A GmbH";
        Assert.True(page.TrySave());
        Assert.Equal("10001", page.CustomerNumber);

        page.NewCommand.Execute(null);
        page.Name = "B GmbH";
        page.CustomerNumber = "10001";
        Assert.False(page.TrySave());
        Assert.Contains(Ui.Messages, m => m.Contains("gehört schon zu „A GmbH“"));

        page.CustomerNumber = "B-1";
        Assert.True(page.TrySave());
        Assert.Equal("B-1", Services.Recipients.GetByCustomerNumber("b-1")!.CustomerNumber);
    }

    [Fact]
    public void Recipients_ChangeNumberOfExistingCustomer()
    {
        var id = Services.Recipients.Insert(new Recipient { Address = new Address { Name = "A GmbH" } });
        var page = new RecipientsViewModel(Services, Ui);
        page.Selected = page.Items.Single(r => r.Id == id);
        Assert.Equal("10001", page.CustomerNumber);
        page.CustomerNumber = "A-1";
        Assert.True(page.TrySave());
        Assert.Equal("A-1", Services.Recipients.Get(id)!.CustomerNumber);
    }
}
