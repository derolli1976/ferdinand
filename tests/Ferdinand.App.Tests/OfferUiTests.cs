using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>
/// Angebote in der Oberfläche: Maske (Felder, Nummernvorschlag, Erstellen), gemeinsame Liste mit Belegart und Stand,
/// Filter, Befehle „Rechnung aus Angebot“ und Entscheidung des Kunden, Summen und Export nur aus Rechnungen.
/// </summary>
public sealed class OfferUiTests : AppTestContext
{
    private static Invoice OfferSample() => Samples.All().First().Invoice with
    {
        DocumentType = DocumentType.Offer, ServiceDate = null, ServicePeriodStart = null, ServicePeriodEnd = null, DueDate = null,
        ValidUntil = new DateOnly(2026, 12, 31), IntroText = "Gern bieten wir Ihnen an:",
    };

    private long CreateOffer(string number) => CreateFinalized(SenderId, number, OfferSample());

    private static InvoiceRow Row(MainViewModel main, long id) => main.Invoices.Single(r => r.Summary.Id == id);

    [Fact]
    public void NewOffer_HasOfferFields_SuggestsNumber_AndIsCreatedAsOffer()
    {
        CreateOffer("AN-2026-001");
        CreateFinalized(SenderId, "AN-2026-002"); // gleiche Nummer im Rechnungskreis stört nicht
        // Prüfung gilt nur für Rechnungen
        Services.Senders.Update(Services.Senders.Get(SenderId)! with { RequireReview = true });

        Main().NewOfferCommand.Execute(null);
        var vm = Assert.Single(Ui.OpenedEditors);
        Assert.True(vm.IsOffer);
        Assert.Equal("Neues Angebot", vm.Title);
        Assert.Equal("Angebot", vm.KindTitle);
        Assert.Equal("Angebotsnummer", vm.NumberLabel);
        Assert.Equal("Angebotsdatum", vm.DateLabel);
        Assert.Equal("Schlusstext", vm.FreeTextLabel);
        Assert.Equal("Angebot erstellen…", vm.FinalizeButtonText);
        Assert.Equal("AN-2026-002", vm.Number);
        Assert.Null(vm.ServiceDate);
        Assert.False(vm.RequiresReview);

        FillValid(vm, "AN-2026-002");
        vm.DueDate = new DateTime(2026, 12, 15);     // ausgeblendet – zählt beim Angebot nicht
        vm.ValidUntil = new DateTime(2026, 12, 31);
        vm.IntroText = "Gern bieten wir Ihnen an:";
        vm.FreeText = "Wir freuen uns auf Ihren Auftrag.";
        vm.CheckNumber();
        Assert.Empty(vm.Issues);
        Assert.Equal("Bereit zum Erstellen", vm.StatusText);
        var built = vm.BuildInvoice([]);
        Assert.Equal(DocumentType.Offer, built.DocumentType);
        Assert.Null(built.DueDate);
        Assert.Null(built.ServiceDate);
        Assert.Equal(new DateOnly(2026, 12, 31), built.ValidUntil);
        Assert.Equal("Gern bieten wir Ihnen an:", built.IntroText);

        Ui.ConfirmAnswers.Enqueue(true);  // erstellen
        Ui.ConfirmAnswers.Enqueue(false); // PDF nicht öffnen
        vm.FinalizeInvoiceCommand.Execute(null);
        var stored = Services.Invoices.Get(vm.InvoiceId!.Value)!;
        Assert.Equal(DocumentType.Offer, stored.DocumentType);
        Assert.Equal(InvoiceStatus.Finalized, stored.Status);
        Assert.Contains(Path.DirectorySeparatorChar + "Angebote" + Path.DirectorySeparatorChar, stored.PdfPath);
        Assert.Contains(Ui.Messages, m => m.StartsWith("CONFIRM: Angebot AN-2026-002 jetzt erstellen?"));
        Assert.Contains(Ui.Messages, m => m.StartsWith("CONFIRM: Erstellt und abgelegt:"));
    }

    [Fact]
    public void NewOffer_NumberAlreadyUsedByAnotherOffer_IsReported()
    {
        CreateOffer("AN-7");
        var vm = new InvoiceEditorViewModel(Services, Ui, documentType: DocumentType.Offer);
        FillValid(vm, "AN-7");
        vm.CheckNumber();
        Assert.Contains(vm.Issues, i => i.Contains("Angebotsnummer „AN-7“ ist für diese Absendefirma bereits vergeben"));
    }

    [Fact]
    public void List_ShowsBothTypes_SumsOnlyInvoices_AndCommandsFollowTheType()
    {
        var invoice = CreateFinalized(SenderId, "RE-1");
        var offer = CreateOffer("AN-1");
        var main = Main();

        Assert.Equal("2 Belege", main.CountText);
        Assert.Equal(Row(main, invoice).Summary.GrossTotal, MainViewModel.OpenSum(main.Invoices)); // ohne das Angebot
        Assert.Equal("Rechnung", Row(main, invoice).DocumentType);
        Assert.Equal("Angebot", Row(main, offer).DocumentType);
        Assert.Equal("Erstellt", Row(main, offer).StatusText);

        main.Selected = Row(main, offer);
        Assert.False(main.CancelCommand.CanExecute(null));
        Assert.False(main.CorrectionCommand.CanExecute(null));
        Assert.True(main.DuplicateCommand.CanExecute(null));
        Assert.True(main.MarkSentCommand.CanExecute(null));
        Assert.True(main.InvoiceFromOfferCommand.CanExecute(null));
        Assert.True(main.AcceptOfferCommand.CanExecute(null));
        Assert.True(main.RejectOfferCommand.CanExecute(null));
        Assert.False(main.ResetOfferDecisionCommand.CanExecute(null));

        main.Selected = Row(main, invoice);
        Assert.True(main.CancelCommand.CanExecute(null));
        Assert.False(main.InvoiceFromOfferCommand.CanExecute(null));
        Assert.False(main.AcceptOfferCommand.CanExecute(null));

        // Belegart-Filter
        main.DocumentTypeFilter = main.DocumentTypeOptions.Single(o => o.Value == DocumentType.Offer);
        Assert.Equal([offer], main.Invoices.Select(r => r.Summary.Id));
        Assert.Equal("Belegart: Angebote", main.ListInfo().Filter);
        main.DocumentTypeFilter = main.DocumentTypeOptions.Single(o => o.Value == DocumentType.Invoice);
        Assert.Equal([invoice], main.Invoices.Select(r => r.Summary.Id));
    }

    [Fact]
    public void Decision_And_InvoiceFromOffer_ChangeTheOfferState()
    {
        var offer = CreateOffer("AN-1");
        var main = Main();
        main.Selected = Row(main, offer);

        main.AcceptOfferCommand.Execute(null);
        Assert.Equal("angenommen", main.Selected!.OfferStateText);
        Assert.Equal("Erstellt · angenommen", main.Selected.Status);
        Assert.False(main.AcceptOfferCommand.CanExecute(null));
        Assert.True(main.ResetOfferDecisionCommand.CanExecute(null));
        main.StatusFilter = main.StatusOptions.Single(o => o.Label == "Angebote: angenommen");
        Assert.Equal([offer], main.Invoices.Select(r => r.Summary.Id));
        main.StatusFilter = main.StatusOptions[0];
        main.Selected = Row(main, offer);

        // Rechnung aus Angebot: Entwurf mit Bezug, die Maske zeigt und behält ihn
        main.InvoiceFromOfferCommand.Execute(null);
        var vm = Assert.Single(Ui.OpenedEditors);
        Assert.False(vm.IsOffer);
        Assert.Equal("Aus Angebot AN-1 vom 21.11.2026", vm.OfferReferenceText);
        var built = vm.BuildInvoice([]);
        Assert.Equal(offer, built.OfferId);
        Assert.Equal("AN-1", built.Offer?.Number);
        Assert.Null(built.ValidUntil);
        Assert.Null(built.IntroText);

        vm.Number = "RE-1";
        vm.ServiceDate = new DateTime(2026, 11, 30);
        Ui.ConfirmAnswers.Enqueue(true);
        Ui.ConfirmAnswers.Enqueue(false);
        vm.FinalizeInvoiceCommand.Execute(null);
        Assert.Equal(InvoiceStatus.Finalized, Services.Invoices.Get(vm.InvoiceId!.Value)!.Status);

        main.Refresh();
        main.Selected = Row(main, offer);
        Assert.Equal("abgerechnet", main.Selected!.OfferStateText);
        Assert.Equal(OfferListState.Billed, main.Selected.OfferState);

        // erneut: Rückfrage wegen der vorhandenen Rechnung; „Nein“ legt nichts an
        Ui.Messages.Clear();
        Ui.ConfirmAnswers.Enqueue(false);
        main.InvoiceFromOfferCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.StartsWith("CONFIRM: Aus Angebot AN-1 wurde bereits eine Rechnung angelegt: RE-1."));
        Assert.Single(Ui.OpenedEditors);
        Assert.Single(Services.Invoices.InvoicesFromOffer(offer));
    }

    [Fact]
    public void RejectedOffer_InvoiceOnlyAfterConfirmation_ResetClearsTheDecision()
    {
        var offer = CreateOffer("AN-1");
        var main = Main();
        main.Selected = Row(main, offer);
        main.RejectOfferCommand.Execute(null);
        Assert.Equal("abgelehnt", main.Selected!.OfferStateText);

        Ui.ConfirmAnswers.Enqueue(false);
        main.InvoiceFromOfferCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.StartsWith("CONFIRM: Angebot AN-1 ist als abgelehnt markiert."));
        Assert.Empty(Ui.OpenedEditors);

        main.ResetOfferDecisionCommand.Execute(null);
        Assert.Null(main.Selected!.OfferState);
        Assert.Equal(OfferDecision.None, Services.Invoices.Get(offer)!.OfferDecision);
    }

    [Fact]
    public void Export_ListsOffers_WithTheirType_ButSumsOnlyInvoices()
    {
        CreateFinalized(SenderId, "RE-1");
        CreateOffer("AN-1");
        var entries = Main().ListEntries();
        Assert.Equal(2, entries.Count);
        var offerEntry = Assert.Single(entries, e => e.IsOffer);
        Assert.Equal("Angebot", offerEntry.DocumentType);
        Assert.Equal("Erstellt", offerEntry.Status);
        Assert.Single(entries, e => !e.IsOffer);
    }

    [Fact]
    public void AuditLogAndHistory_NameOffersAsOffers()
    {
        var offer = CreateOffer("AN-1");
        var draft = Services.Invoices.CreateDraft(OfferSample() with { SenderId = SenderId, Number = "AN-2" });
        Services.Invoices.DeleteDraft(draft);
        CreateFinalized(SenderId, "RE-1");

        Main().ShowAuditLogCommand.Execute(null);
        var log = Assert.IsType<AuditLogViewModel>(Ui.OpenedWindows[^1]);
        Assert.Equal("Rechnung oder Angebot", log.EntityOptions.Single(o => o.Value == AuditEntity.Invoice).Label);
        var created = log.Entries.Single(r => r.Label == "AN-1" && r.Entry.Action == AuditActions.Finalized);
        Assert.Equal(("Angebot", "erstellt"), (created.Entity, created.Action));
        var first = log.Entries.Single(r => r.Label == "AN-1" && r.Entry.Action == AuditActions.Created);
        Assert.Contains(first.Changes, c => c.StartsWith("Angebotsnummer: ", StringComparison.Ordinal));
        Assert.Equal("Angebot", log.Entries.Single(r => r.Label == "AN-2" && r.Entry.Action == AuditActions.Deleted).Entity); // gelöschter Entwurf
        var invoice = log.Entries.Single(r => r.Label == "RE-1" && r.Entry.Action == AuditActions.Finalized);
        Assert.Equal(("Rechnung", "finalisiert"), (invoice.Entity, invoice.Action));

        var duplicate = Services.Invoices.Duplicate(offer, new DateOnly(2026, 11, 30));
        var history = NewEditor(Services.Invoices.Get(duplicate)).History;
        Assert.Equal("als Kopie angelegt", history.Items[0].Action);
        Assert.DoesNotContain(history.Items.SelectMany(i => i.Changes), c => c.StartsWith("Rechnungsnummer", StringComparison.Ordinal));
    }
}
