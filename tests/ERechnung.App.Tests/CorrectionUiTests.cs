using ERechnung.App.Services;
using ERechnung.App.ViewModels;
using ERechnung.Application;
using ERechnung.Core.Model;
using ERechnung.Output.Tests;
using Microsoft.Data.Sqlite;

namespace ERechnung.App.Tests;

/// <summary>Phase 5: Stornieren, Rechnungskorrektur und Korrektur zu Altrechnungen in Liste und Maske.</summary>
public sealed class CorrectionUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "erechnung-app-tests", Guid.NewGuid().ToString("N"));
    private readonly AppServices _services;
    private readonly FakeUi _ui = new();
    private readonly long _senderId;

    public CorrectionUiTests()
    {
        _services = new AppServices(new AppSettings { DataDirectory = _dir });
        _senderId = _services.Senders.Insert(Samples.Sender() with { Id = 0 });
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir))
            foreach (var f in Directory.GetFiles(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private long FinalizedOriginal(string number = "RE-A")
    {
        var id = _services.Invoices.CreateDraft(Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with { SenderId = _senderId, Number = number });
        Assert.True(_services.Workflow.Finalize(id).Success);
        return id;
    }

    private MainViewModel MainWith(string number)
    {
        var main = new MainViewModel(_services, _ui);
        main.Selected = main.Invoices.Single(r => r.Number == number);
        return main;
    }

    [Fact]
    public void Storno_FromList_OpensLockedEditor_FinalizesAndMarksOriginal()
    {
        FinalizedOriginal();
        var main = MainWith("RE-A");
        Assert.True(main.CancelCommand.CanExecute(null));
        Assert.True(main.CorrectionCommand.CanExecute(null));

        main.CancelCommand.Execute(null);
        var editor = Assert.Single(_ui.OpenedEditors);
        Assert.True(editor.IsCancellation);
        Assert.True(editor.IsLinkedCorrection);
        Assert.False(editor.CanEditLines);
        Assert.False(editor.CanChangeSender);
        Assert.Equal("Stornorechnung", editor.IsCorrectionText);
        Assert.Contains(editor.Totals, t => t.Label == "Stornobetrag");
        Assert.Contains("Storno der Rechnung RE-A", editor.CorrectionHint);
        Assert.Equal(CorrectionTexts.RefundNote, editor.PaymentTerms);

        // Speichern und erneut öffnen: Bezug und Kennzeichen bleiben erhalten
        editor.Number = "ST-1";
        Assert.True(editor.TrySave());
        var reopened = new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(editor.InvoiceId!.Value)!);
        Assert.True(reopened.IsCancellation);
        Assert.NotNull(reopened.CorrectedInvoiceId);
        Assert.False(reopened.HasIssues, string.Join(" | ", reopened.Issues));

        Assert.True(_services.Workflow.Finalize(editor.InvoiceId.Value).Success);
        main.Refresh();
        var original = main.Invoices.Single(r => r.Number == "RE-A");
        Assert.Equal("Finalisiert · storniert", original.Status);
        Assert.Equal("Storno zu RE-A", main.Invoices.Single(r => r.Number == "ST-1").Kind);

        main.Selected = original;
        Assert.False(main.CancelCommand.CanExecute(null));
        Assert.False(main.CorrectionCommand.CanExecute(null));
        main.Selected = main.Invoices.Single(r => r.Number == "ST-1");
        Assert.False(main.DuplicateCommand.CanExecute(null));   // Korrekturen nicht duplizierbar
        Assert.False(main.CorrectionCommand.CanExecute(null));  // keine Korrektur einer Korrektur
    }

    [Fact]
    public void PartialCorrection_ShowsRemaining_LiveLimitIssue()
    {
        FinalizedOriginal();
        var main = MainWith("RE-A");
        main.CorrectionCommand.Execute(null);
        var editor = Assert.Single(_ui.OpenedEditors);

        Assert.True(editor.CanEditLines);
        Assert.Equal("Rechnungskorrektur", editor.IsCorrectionText);
        Assert.Contains("Noch nicht korrigierter Betrag", editor.CorrectionHint);

        editor.Number = "KO-1";
        editor.Lines[0].Quantity = "30";   // mehr als die 25 Tsd. der Rechnung
        Assert.Contains(editor.Issues, i => i.Contains("übersteigt den noch nicht korrigierten Betrag"));

        editor.Lines[0].Quantity = "5";
        editor.Lines[1].Clear();
        editor.Lines[2].Clear();
        Assert.False(editor.HasIssues, string.Join(" | ", editor.Issues));
        Assert.True(editor.TrySave());
        Assert.True(_services.Workflow.Finalize(editor.InvoiceId!.Value).Success);

        main.Refresh();
        main.Selected = main.Invoices.Single(r => r.Number == "RE-A");
        Assert.Equal("Finalisiert · teilweise korrigiert", main.Selected.Status);
        Assert.False(main.CancelCommand.CanExecute(null));   // nach Teilkorrektur kein Storno mehr
        Assert.True(main.CorrectionCommand.CanExecute(null));
    }

    [Fact]
    public void ExternalCorrection_HasEditableReference_NoLimit()
    {
        var main = new MainViewModel(_services, _ui);
        main.ExternalCorrectionCommand.Execute(null);
        var editor = Assert.Single(_ui.OpenedEditors);

        Assert.True(editor.IsExternalCorrection);
        Assert.False(editor.IsLinkedCorrection);
        Assert.True(editor.CanEditLines);
        Assert.True(editor.CanChangeSender);
        Assert.Contains(editor.Issues, i => i.Contains("Nummer der Ursprungsrechnung"));

        editor.CorrectedInvoiceNumber = "ALT-2025-117";
        Assert.DoesNotContain(editor.Issues, i => i.Contains("Nummer der Ursprungsrechnung"));
    }

    [Fact]
    public void Storno_DoesNotOverwriteRecipientMasterData()
    {
        var recipientId = _services.Recipients.Insert(Samples.Invoice("x").Recipient);
        var id = _services.Invoices.CreateDraft(Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with
        {
            SenderId = _senderId, Number = "RE-A", RecipientId = recipientId,
        });
        Assert.True(_services.Workflow.Finalize(id).Success);
        // Kunde ist inzwischen umgezogen
        var moved = _services.Recipients.Get(recipientId)!;
        _services.Recipients.Update(moved with { Address = moved.Address with { Street = "Neue Straße 1" } });

        MainWith("RE-A").CancelCommand.Execute(null);
        var editor = Assert.Single(_ui.OpenedEditors);
        Assert.False(editor.SaveRecipient);
        editor.Number = "ST-1";
        Assert.True(editor.TrySave());

        Assert.Equal("Neue Straße 1", _services.Recipients.Get(recipientId)!.Address.Street);
    }

    [Fact]
    public void DraftOriginal_CannotBeCorrected()
    {
        _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-D" });
        var main = MainWith("RE-D");
        Assert.False(main.CancelCommand.CanExecute(null));
        Assert.False(main.CorrectionCommand.CanExecute(null));
        Assert.True(main.DuplicateCommand.CanExecute(null));
    }
}
