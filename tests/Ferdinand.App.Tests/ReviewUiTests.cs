using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Prüfung vor dem Finalisieren in der Rechnungsmaske und der Rechnungsliste.</summary>
public sealed class ReviewUiTests : AppTestContext
{
    private static readonly AuditActor Author = new(@"DOMAENE\mmuster", "TS1");
    private static readonly AuditActor Reviewer = new(@"DOMAENE\pruefer", "TS2");

    public ReviewUiTests()
    {
        Services.Database.Actor = Author;
        Services.Senders.Update(Services.Senders.Get(SenderId)! with { RequireReview = true });
    }

    private InvoiceEditorViewModel NewDraft(string number = "RE-1")
    {
        var vm = NewEditor();
        FillValid(vm, number);
        return vm;
    }

    private InvoiceEditorViewModel Reopen(InvoiceEditorViewModel vm) => NewEditor(Services.Invoices.Get(vm.InvoiceId!.Value));

    [Fact]
    public void Finalize_IsBlockedUntilApproved_ThenWorks()
    {
        var vm = NewDraft();
        Assert.True(vm.RequiresReview);
        Assert.True(vm.CanSubmitForReview);
        Assert.False(vm.CanApprove);

        vm.FinalizeInvoiceCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR:") && m.Contains("Zur Prüfung einreichen"));
        Assert.Equal(InvoiceStatus.Draft, Services.Invoices.Get(vm.InvoiceId!.Value)!.Status);

        vm.SubmitForReviewCommand.Execute(null);
        Assert.Equal(ReviewStatus.InReview, vm.ReviewStatus);
        Assert.StartsWith("Zur Prüfung eingereicht von mmuster am ", vm.ReviewInfo);
        Assert.Equal("Zur Prüfung eingereicht – wartet auf Freigabe", vm.StatusText);
        Assert.False(vm.IsDirty);

        // eine andere Person prüft
        Services.Database.Actor = Reviewer;
        var review = Reopen(vm);
        Assert.True(review.CanApprove);
        Assert.False(review.HasReviewSelfHint);
        review.ApproveCommand.Execute(null);
        Assert.Equal(ReviewStatus.Approved, review.ReviewStatus);
        Assert.StartsWith("Freigegeben von pruefer am ", review.ReviewInfo);

        Ui.Messages.Clear();
        review.FinalizeInvoiceCommand.Execute(null);
        Assert.Equal(InvoiceStatus.Finalized, Services.Invoices.Get(vm.InvoiceId.Value)!.Status);
    }

    [Fact]
    public void ApprovingOwnSubmission_ShowsHint_ButIsAllowed()
    {
        var vm = NewDraft();
        vm.SubmitForReviewCommand.Execute(null);
        Assert.True(vm.HasReviewSelfHint);
        Ui.ConfirmAnswers.Enqueue(false); // erst abbrechen: nichts passiert
        vm.ApproveCommand.Execute(null);
        Assert.Equal(ReviewStatus.InReview, vm.ReviewStatus);
        vm.ApproveCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.StartsWith("CONFIRM:") && m.Contains("Achtung: Sie haben diese Rechnung selbst eingereicht"));
        Assert.Equal(ReviewStatus.Approved, vm.ReviewStatus);
        Assert.False(vm.HasReviewSelfHint);
    }

    [Fact]
    public void EditingAfterApproval_RequiresNewReview()
    {
        var vm = NewDraft();
        vm.SubmitForReviewCommand.Execute(null);
        Services.Database.Actor = Reviewer;
        var review = Reopen(vm);
        review.ApproveCommand.Execute(null);

        review.FreeText = "Nachtrag";
        review.SaveCommand.Execute(null);
        Assert.Equal(ReviewStatus.InReview, review.ReviewStatus);
        Assert.Contains("erneut geprüft", review.ReviewInfo);
        review.FinalizeInvoiceCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR:") && m.Contains("noch nicht freigegeben"));
        Assert.Equal(InvoiceStatus.Draft, Services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void Reject_AsksReason_ShowsItToTheAuthor()
    {
        var vm = NewDraft();
        vm.SubmitForReviewCommand.Execute(null);
        Services.Database.Actor = Reviewer;
        var review = Reopen(vm);
        Ui.TextAnswers.Enqueue("Menge stimmt nicht");
        review.RejectCommand.Execute(null);
        Assert.Equal(ReviewStatus.None, review.ReviewStatus);
        Assert.NotNull(Ui.LastTextValidate!(" ")); // ein leerer Grund wird abgelehnt

        Services.Database.Actor = Author;
        var again = Reopen(vm);
        Assert.StartsWith("Zurückgewiesen von pruefer am ", again.ReviewInfo);
        Assert.EndsWith(": Menge stimmt nicht", again.ReviewInfo);
        Assert.True(again.CanSubmitForReview);
        Assert.Equal("Bereit zur Prüfung – vor dem Finalisieren einreichen", again.StatusText);
    }

    [Fact]
    public void SenderWithoutReview_FinalizesAsBefore_NoReviewArea()
    {
        Services.Senders.Update(Services.Senders.Get(SenderId)! with { RequireReview = false });
        var vm = NewDraft();
        Assert.False(vm.ShowReview);
        vm.FinalizeInvoiceCommand.Execute(null);
        Assert.Equal(InvoiceStatus.Finalized, Services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void List_ShowsReviewStatus_AndFilters()
    {
        var submitted = NewDraft("RE-1");
        submitted.SubmitForReviewCommand.Execute(null);
        NewDraft("RE-2").SaveCommand.Execute(null);

        var main = Main();
        Assert.Equal("Zur Prüfung", main.Invoices.Single(r => r.Number == "RE-1").StatusText);
        Assert.Equal("Entwurf", main.Invoices.Single(r => r.Number == "RE-2").StatusText);

        main.StatusFilter = main.StatusOptions.Single(o => o.Label == "Zur Prüfung");
        Assert.Equal(["RE-1"], main.Invoices.Select(r => r.Number));
        main.StatusFilter = main.StatusOptions.Single(o => o.Label == "Entwürfe");
        Assert.Equal(2, main.Invoices.Count);
    }

    [Fact]
    public void Cancellation_AlsoNeedsReview()
    {
        var id = CreateDraft(SenderId, "RE-8");
        Services.Invoices.SubmitForReview(id);
        Services.Invoices.Approve(id);
        Assert.True(Services.Workflow.Finalize(id).Success);

        var storno = Services.Invoices.CreateCorrection(id, DateOnly.FromDateTime(DateTime.Today), cancellation: true);
        Services.Invoices.UpdateDraft(Services.Invoices.Get(storno)! with { Number = "ST-8" });
        Assert.False(Services.Workflow.Finalize(storno).Success);
        Services.Invoices.SubmitForReview(storno);
        Services.Invoices.Approve(storno);
        Assert.True(Services.Workflow.Finalize(storno).Success);
    }

    [Fact]
    public void Workflow_RefusesUnapprovedInvoice_EvenWithoutTheMask()
    {
        var id = CreateDraft(SenderId, "RE-9");
        var result = Services.Workflow.Finalize(id);
        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Message.Contains("nicht freigegeben"));
    }

    [Fact]
    public void ChangingTheIban_AsksFirst_ThenApprovedInvoicesNeedNewReview()
    {
        var vm = NewDraft();
        vm.SubmitForReviewCommand.Execute(null);
        Services.Database.Actor = Reviewer;
        Reopen(vm).ApproveCommand.Execute(null);
        var id = vm.InvoiceId!.Value;

        var page = new SendersViewModel(Services, Ui);
        page.Selected = page.Items.Single(s => s.Id == SenderId);
        page.Iban = "DE89 3704 0044 0532 0130 00";
        Ui.ConfirmAnswers.Enqueue(false); // „Nein“: nichts speichern
        page.SaveCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.StartsWith("CONFIRM: Bankverbindung bzw. Steuerdaten der Firma ändern sich. Die freigegebene Rechnung RE-1 muss"));
        Assert.Equal(ReviewStatus.Approved, Services.Invoices.Get(id)!.ReviewStatus);
        Assert.NotEqual("DE89 3704 0044 0532 0130 00", Services.Senders.Get(SenderId)!.Iban);

        Ui.ConfirmAnswers.Enqueue(true);
        page.SaveCommand.Execute(null);
        Assert.Equal("DE89 3704 0044 0532 0130 00", Services.Senders.Get(SenderId)!.Iban);
        var reopened = NewEditor(Services.Invoices.Get(id));
        Assert.Equal(ReviewStatus.InReview, reopened.ReviewStatus);
        Assert.StartsWith("Freigabe zurückgenommen von pruefer am ", reopened.ReviewInfo);
        Assert.Contains("Bankverbindung oder Steuerdaten", reopened.ReviewInfo);
    }
}
