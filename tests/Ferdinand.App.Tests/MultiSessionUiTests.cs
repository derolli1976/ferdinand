using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>
/// Mehrbenutzerbetrieb in Rechnungsmaske und Hauptfenster: Konflikte beim Speichern (neu laden / weiter bearbeiten),
/// Entwurf gelöscht oder finalisiert, Empfänger-Stamm geändert, vergebene Rechnungsnummer, veraltete Liste,
/// Aktualisieren beim Aktivieren. Die „andere Sitzung“ sind eigene Repositories auf derselben Datenbank.
/// </summary>
public sealed class MultiSessionUiTests : AppTestContext
{
    private InvoiceRepository OtherInvoices => new(Services.Database);
    private RecipientRepository OtherRecipients => new(Services.Database);

    /// <summary>Gespeicherter Entwurf, frisch in einer neuen Maske geöffnet (wie aus der Rechnungsliste).</summary>
    private InvoiceEditorViewModel OpenSavedDraft(string number = "RE-1")
    {
        var first = NewEditor();
        FillValid(first, number);
        Assert.True(first.TrySave());
        return NewEditor(Services.Invoices.Get(first.InvoiceId!.Value));
    }

    /// <summary>Andere Sitzung ändert den Freitext des Entwurfs.</summary>
    private void ChangeElsewhere(long id, string freeText)
    {
        var other = OtherInvoices;
        other.UpdateDraft(other.Get(id)! with { FreeText = freeText });
    }

    // ------------------------------------------------------------------ Konflikt beim Speichern

    [Fact]
    public void SavingRepeatedly_WithoutOtherSession_HasNoConflict()
    {
        var vm = OpenSavedDraft();
        vm.FreeText = "eins";
        Assert.True(vm.TrySave());
        vm.FreeText = "zwei";
        Assert.True(vm.TrySave());

        var created = NewEditor();
        FillValid(created, "RE-2");
        Assert.True(created.TrySave());
        created.FreeText = "drei";
        Assert.True(created.TrySave());

        Assert.DoesNotContain(Ui.Messages, m => m.Contains("anderen Sitzung"));
        Assert.Equal("zwei", Services.Invoices.Get(vm.InvoiceId!.Value)!.FreeText);
    }

    [Fact]
    public void Conflict_Reload_DiscardsOwnChanges_AndShowsCurrentState()
    {
        var vm = OpenSavedDraft();
        var id = vm.InvoiceId!.Value;
        ChangeElsewhere(id, "von der Kollegin");
        vm.OrderNumber = "eigene Änderung";

        Ui.ConfirmAnswers.Enqueue(true); // neu laden
        Assert.False(vm.TrySave());

        Assert.Contains("CONFIRM: " + InvoiceEditorViewModel.ConflictMessage, Ui.Messages);
        Assert.Equal("von der Kollegin", vm.FreeText);
        Assert.Equal("", vm.OrderNumber);
        Assert.False(vm.IsDirty);
        Assert.Null(Services.Invoices.Get(id)!.OrderNumber);

        // nach dem Neuladen speichert die Maske wieder normal
        vm.OrderNumber = "B-7";
        Assert.True(vm.TrySave());
        Assert.Equal(("B-7", "von der Kollegin"), (Services.Invoices.Get(id)!.OrderNumber, Services.Invoices.Get(id)!.FreeText));
    }

    [Fact]
    public void Conflict_ContinueEditing_KeepsMask_AndNeverOverwrites()
    {
        var vm = OpenSavedDraft();
        var id = vm.InvoiceId!.Value;
        ChangeElsewhere(id, "von der Kollegin");
        vm.FreeText = "meins";
        var closed = false;
        vm.CloseRequested += (_, _) => closed = true;

        Ui.ConfirmAnswer = false; // weiter bearbeiten
        vm.SaveAndCloseCommand.Execute(null);

        Assert.False(closed);
        Assert.Equal("meins", vm.FreeText);
        Assert.True(vm.IsDirty);
        Assert.Equal("von der Kollegin", Services.Invoices.Get(id)!.FreeText);

        // erneutes Speichern meldet den Konflikt wieder – kein Überschreiben
        Assert.False(vm.TrySave());
        Assert.Equal(2, Ui.Messages.Count(m => m == "CONFIRM: " + InvoiceEditorViewModel.ConflictMessage));
        Assert.Equal("von der Kollegin", Services.Invoices.Get(id)!.FreeText);
    }

    [Fact]
    public void Conflict_BeforeFinalize_DoesNotFinalize()
    {
        var vm = OpenSavedDraft();
        var id = vm.InvoiceId!.Value;
        ChangeElsewhere(id, "von der Kollegin");

        Ui.ConfirmAnswer = false;
        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Contains("CONFIRM: " + InvoiceEditorViewModel.ConflictMessage, Ui.Messages);
        Assert.DoesNotContain(Ui.Messages, m => m.Contains("jetzt finalisieren"));
        Assert.Equal(InvoiceStatus.Draft, Services.Invoices.Get(id)!.Status);
    }

    [Fact]
    public void ChangedElsewhere_WhileConfirmingFinalize_DoesNotFinalizeOtherState()
    {
        var vm = OpenSavedDraft();
        var id = vm.InvoiceId!.Value;
        Ui.WhileConfirming = m =>
        {
            if (m.Contains("jetzt finalisieren")) { Ui.WhileConfirming = null; ChangeElsewhere(id, "von der Kollegin"); }
        };
        Ui.ConfirmAnswers.Enqueue(true);  // finalisieren
        Ui.ConfirmAnswers.Enqueue(false); // Konflikt: weiter bearbeiten

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Contains("CONFIRM: " + InvoiceEditorViewModel.ConflictMessage, Ui.Messages);
        Assert.Equal(InvoiceStatus.Draft, Services.Invoices.Get(id)!.Status);
    }

    [Fact]
    public void Conflict_DoesNotTouchRecipientMaster()
    {
        var vm = OpenSavedDraft();
        ChangeElsewhere(vm.InvoiceId!.Value, "von der Kollegin");
        vm.RecipientStreet = "Neue Straße 1";

        Ui.ConfirmAnswer = false;
        Assert.False(vm.TrySave());
        Assert.Equal("Kundenweg 5", Services.Recipients.Get(vm.RecipientId!.Value)!.Address.Street);
    }

    // ------------------------------------------------------------------ Gelöscht oder finalisiert

    [Fact]
    public void DeletedElsewhere_Yes_SavesAsNewDraft_KeepingKindAndReference()
    {
        var original = CreateFinalized(SenderId, "RE-50");
        var correctionId = Services.Invoices.CreateCorrection(original, DateOnly.FromDateTime(DateTime.Today), cancellation: true);
        var vm = NewEditor(Services.Invoices.Get(correctionId));
        vm.Number = "ST-1";
        OtherInvoices.DeleteDraft(correctionId);

        Ui.ConfirmAnswers.Enqueue(true);
        Assert.True(vm.TrySave());

        Assert.Contains("CONFIRM: " + InvoiceEditorViewModel.DeletedQuestion, Ui.Messages);
        var saved = Services.Invoices.Get(vm.InvoiceId!.Value)!;
        Assert.Equal((InvoiceKind.Correction, original, true, "ST-1"), (saved.Kind, saved.CorrectedInvoiceId, saved.IsCancellation, saved.Number));

        // danach ganz normal weiter speichern
        vm.FreeText = "Storno";
        Assert.True(vm.TrySave());
    }

    [Fact]
    public void DeletedElsewhere_No_SavesNothing()
    {
        var vm = OpenSavedDraft();
        var id = vm.InvoiceId!.Value;
        OtherInvoices.DeleteDraft(id);
        vm.FreeText = "abschreiben";

        Ui.ConfirmAnswer = false;
        Assert.False(vm.TrySave());

        Assert.Equal(id, vm.InvoiceId);
        Assert.Empty(Services.Invoices.List());
        Assert.Equal("abschreiben", vm.FreeText);
    }

    [Fact]
    public void FinalizedElsewhere_ShowsHint_AndCloses()
    {
        var vm = OpenSavedDraft();
        Assert.True(Services.Workflow.Finalize(vm.InvoiceId!.Value).Success); // andere Sitzung finalisiert
        vm.FreeText = "zu spät";
        bool? closed = null;
        vm.CloseRequested += (_, saved) => closed = saved;

        Assert.False(vm.TrySave());

        Assert.Contains("INFO: " + InvoiceEditorViewModel.FinalizedElsewhere, Ui.Messages);
        Assert.True(vm.MustClose);
        Assert.False(closed);
        Assert.Null(Services.Invoices.Get(vm.InvoiceId!.Value)!.FreeText);
    }

    // ------------------------------------------------------------------ Empfänger-Stamm

    [Fact]
    public void RecipientChangedElsewhere_RenameFromEditor_IsRejected()
    {
        var vm = OpenSavedDraft();
        var recipientId = vm.RecipientId!.Value;
        var other = OtherRecipients;
        other.Update(other.Get(recipientId)! with { VatId = "DE123456789" });
        var before = Services.Invoices.Get(vm.InvoiceId!.Value)!;

        Ui.AskAnswer = true; // deutlich anderer Name: umbenennen
        vm.RecipientName = "Kunde AG & Co. KG";
        Assert.False(vm.TrySave());

        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR:") && m.Contains("in einer anderen Sitzung im Empfänger-Stamm geändert"));
        var master = Services.Recipients.Get(recipientId)!;
        Assert.Equal(("Kunde AG", "DE123456789"), (master.Address.Name, master.VatId));
        Assert.Equal(InvoiceRepository.Fingerprint(before), InvoiceRepository.Fingerprint(Services.Invoices.Get(before.Id)!));

        // Kunden aus dem Stamm neu übernehmen: aktueller Stand, danach speichert die Maske wieder
        vm.SelectedRecipient = vm.Recipients.Single(r => r.Id == recipientId);
        Assert.Equal("DE123456789", vm.RecipientVatId);
        vm.RecipientName = "Kunde AG & Co. KG";
        Assert.True(vm.TrySave());
        Assert.Equal(("Kunde AG & Co. KG", "DE123456789"), (Services.Recipients.Get(recipientId)!.Address.Name, Services.Recipients.Get(recipientId)!.VatId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // auch eine Umbenennung in der anderen Sitzung löst keine Rückfrage „umbenennen?“ aus
    public void RecipientUntouchedHere_MasterChangedElsewhere_DraftSaves_AndMasterKeepsOtherChange(bool renamed)
    {
        var vm = OpenSavedDraft();
        var recipientId = vm.RecipientId!.Value;
        var other = OtherRecipients;
        var changed = other.Get(recipientId)! with { ElectronicAddress = "rechnung@kunde.example" };
        if (renamed) changed = changed with { Address = changed.Address with { Name = "Kunde Holding AG" } };
        other.Update(changed);

        vm.FreeText = "nur die Rechnung geändert"; // Empfänger hier nicht angefasst, „Im Stamm speichern“ bleibt an
        Assert.True(vm.TrySave());

        Assert.DoesNotContain(Ui.Messages, m => m.StartsWith("ERROR:") || m.StartsWith("ASK"));
        Assert.Equal("nur die Rechnung geändert", Services.Invoices.Get(vm.InvoiceId!.Value)!.FreeText);
        var master = Services.Recipients.Get(recipientId)!;
        Assert.Equal("rechnung@kunde.example", master.ElectronicAddress); // nicht mit dem älteren Stand der Maske überschrieben
        Assert.Equal(renamed ? "Kunde Holding AG" : "Kunde AG", master.Address.Name);
    }

    [Fact]
    public void RecipientUnchanged_MasterChangedElsewhere_SavingOwnChangeTwice_Works()
    {
        var vm = OpenSavedDraft();
        // eigene Änderungen am Kunden zweimal hintereinander: der eigene Stand gilt als bekannt
        vm.RecipientStreet = "Neue Straße 1";
        Assert.True(vm.TrySave());
        vm.RecipientStreet = "Neue Straße 2";
        Assert.True(vm.TrySave());
        Assert.Equal("Neue Straße 2", Services.Recipients.Get(vm.RecipientId!.Value)!.Address.Street);
    }

    [Fact]
    public void RecipientDeletedElsewhere_ShowsMessage_SavesNothing_ThenCreatesNewCustomer()
    {
        var vm = OpenSavedDraft();
        var recipientId = vm.RecipientId!.Value;
        OtherRecipients.Delete(recipientId);
        vm.FreeText = "geändert";

        Assert.False(vm.TrySave());
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR:") && m.Contains("aus dem Empfänger-Stamm gelöscht"));
        Assert.Null(Services.Invoices.Get(vm.InvoiceId!.Value)!.FreeText);
        Assert.Null(vm.RecipientId);

        Assert.True(vm.TrySave());
        Assert.NotNull(vm.RecipientId); // neu angelegt (SQLite kann die Id wiederverwenden)
        Assert.Equal("Kunde AG", Assert.Single(Services.Recipients.Search(null)).Address.Name);
        Assert.Equal("geändert", Services.Invoices.Get(vm.InvoiceId!.Value)!.FreeText);
    }

    // ------------------------------------------------------------------ Vergebene Rechnungsnummer

    [Fact]
    public void TakenNumber_DialogSuggestsNextFree_ThenFinalizes()
    {
        var vm = NewEditor();
        FillValid(vm, "RE-2026-041");
        Assert.True(vm.TrySave());
        CreateFinalized(SenderId, "RE-2026-041"); // andere Sitzung
        CreateFinalized(SenderId, "RE-2026-042");

        vm.FinalizeInvoiceCommand.Execute(null); // Dialog übernimmt den Vorschlag

        Assert.Equal("RE-2026-043", Ui.LastTextInitial);
        var saved = Services.Invoices.Get(vm.InvoiceId!.Value)!;
        Assert.Equal((InvoiceStatus.Finalized, "RE-2026-043"), (saved.Status, saved.Number));
        Assert.Contains(Ui.Messages, m => m.StartsWith("CONFIRM:") && m.Contains("RE-2026-043 jetzt finalisieren?"));
        Assert.DoesNotContain(Ui.Messages, m => m.StartsWith("ERROR:"));
    }

    [Fact]
    public void TakenNumber_Cancel_KeepsDraftUnchanged()
    {
        var vm = NewEditor();
        FillValid(vm, "RE-7");
        Assert.True(vm.TrySave());
        CreateFinalized(SenderId, "RE-7");

        Ui.TextAnswers.Enqueue(null);
        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Equal("RE-7", vm.Number);
        Assert.False(vm.IsDirty);
        var saved = Services.Invoices.Get(vm.InvoiceId!.Value)!;
        Assert.Equal((InvoiceStatus.Draft, "RE-7"), (saved.Status, saved.Number));
        Assert.DoesNotContain(Ui.Messages, m => m.Contains("jetzt finalisieren"));
    }

    [Fact]
    public void TakenNumber_DialogValidates_OwnNumberAccepted()
    {
        var vm = NewEditor();
        FillValid(vm, "RE-A");
        Assert.True(vm.TrySave());
        CreateFinalized(SenderId, "RE-A");
        CreateFinalized(SenderId, "RE-B");

        Ui.TextAnswers.Enqueue("  ");
        Ui.TextAnswers.Enqueue("RE-B");
        Ui.TextAnswers.Enqueue(" Sonder-1 ");
        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Equal("RE-A", Ui.LastTextInitial); // ohne Ziffern am Ende kein Vorschlag
        Assert.Contains("TEXT-FEHLER: Bitte eine Rechnungsnummer eingeben.", Ui.Messages);
        Assert.Contains(Ui.Messages, m => m.StartsWith("TEXT-FEHLER:") && m.Contains("„RE-B“") && m.Contains("bereits vergeben"));
        Assert.Equal((InvoiceStatus.Finalized, "Sonder-1"), (Services.Invoices.Get(vm.InvoiceId!.Value)!.Status, Services.Invoices.Get(vm.InvoiceId!.Value)!.Number));
    }

    // ------------------------------------------------------------------ Hauptfenster

    [Fact]
    public void Main_OpenDeletedDraft_ShowsHint_AndRefreshes()
    {
        var id = CreateDraft(SenderId, "RE-1");
        var main = Main();
        main.Selected = Assert.Single(main.Invoices);
        OtherInvoices.DeleteDraft(id);

        main.OpenCommand.Execute(null);

        Assert.Empty(Ui.OpenedEditors);
        Assert.Contains(Ui.Messages, m => m.StartsWith("INFO:") && m.Contains("existiert nicht mehr"));
        Assert.Empty(main.Invoices);
    }

    [Fact]
    public void Main_OpenDraftFinalizedElsewhere_OpensPdf_NotEditor()
    {
        var id = CreateDraft(SenderId, "RE-1");
        var main = Main();
        main.Selected = Assert.Single(main.Invoices);
        Assert.True(Services.Workflow.Finalize(id).Success);

        main.OpenCommand.Execute(null);

        Assert.Empty(Ui.OpenedEditors);
        Assert.Contains(Ui.Messages, m => m.StartsWith("INFO:") && m.Contains("inzwischen in einer anderen Sitzung finalisiert"));
        Assert.Single(Ui.OpenedFiles);
        Assert.Equal("Finalisiert", Assert.Single(main.Invoices).Status);
    }

    [Fact]
    public void Main_DeleteDraftFinalizedElsewhere_ShowsHint()
    {
        var id = CreateDraft(SenderId, "RE-1");
        var main = Main();
        main.Selected = Assert.Single(main.Invoices);
        Assert.True(Services.Workflow.Finalize(id).Success);

        main.DeleteDraftCommand.Execute(null);

        Assert.Contains(Ui.Messages, m => m.StartsWith("INFO:") && m.Contains("wird nicht gelöscht"));
        Assert.Equal(InvoiceStatus.Finalized, Services.Invoices.Get(id)!.Status);
    }

    [Fact]
    public void Main_RefreshOnActivation_AfterPause_KeepsFilterSearchAndSelection()
    {
        var time = new ManualTime();
        CreateDraft(SenderId, "RE-1");
        CreateDraft(SenderId, "RE-2");
        var main = new MainViewModel(Services, Ui, time: time);
        main.StatusFilter = main.StatusOptions.Single(o => o.Value == new StatusChoice(InvoiceStatus.Draft));
        main.Search = "RE";
        main.Selected = main.Invoices.Single(r => r.Number == "RE-1");

        OtherInvoices.CreateDraft(Samples.All().First().Invoice with { SenderId = SenderId, Number = "RE-3" });
        main.RefreshOnActivation(); // eben erst geladen: kein doppeltes Laden
        Assert.Equal(2, main.Invoices.Count);

        time.Advance(MainViewModel.ActivationPause);
        main.RefreshOnActivation();
        Assert.Equal(3, main.Invoices.Count);
        Assert.Equal(new StatusChoice(InvoiceStatus.Draft), main.StatusFilter!.Value);
        Assert.Equal("RE", main.Search);
        Assert.Equal("RE-1", main.Selected?.Number);
    }

    /// <summary>Uhr zum Weiterstellen (nur die Zeitmessung über Zeitstempel).</summary>
    private sealed class ManualTime : TimeProvider
    {
        private long _ticks = TimeSpan.TicksPerDay;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan span) => _ticks += span.Ticks;
    }
}
