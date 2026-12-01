using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Rechnungsliste im Hauptfenster: Filter und Aktionen, Status- und Korrekturtexte, Statusleiste, leere Liste, Suche.</summary>
public sealed class InvoiceListUiTests : AppTestContext
{
    public InvoiceListUiTests() : base(withSender: false) { }

    [Fact]
    public void Main_ListFiltersAndActions()
    {
        var senderId = AddSender();
        var a = Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = senderId, Number = "RE-A" });
        Assert.True(Services.Workflow.Finalize(a).Success);
        Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = senderId, Number = "RE-B" });

        var main = new MainViewModel(Services, Ui);
        Assert.Equal(2, main.Invoices.Count);

        main.StatusFilter = main.StatusOptions.Single(o => o.Value == new StatusChoice(InvoiceStatus.Draft));
        Assert.Equal("RE-B", Assert.Single(main.Invoices).Number);

        main.StatusFilter = main.StatusOptions[0];
        main.Selected = main.Invoices.Single(r => r.Number == "RE-A");
        Assert.True(main.MarkSentCommand.CanExecute(null));
        Assert.False(main.DeleteDraftCommand.CanExecute(null));
        main.MarkSentCommand.Execute(null);
        Assert.Equal("Versendet", main.Invoices.Single(r => r.Number == "RE-A").Status);

        main.Selected = main.Invoices.Single(r => r.Number == "RE-A");
        main.CorrectionCommand.Execute(null);
        var editor = Assert.Single(Ui.OpenedEditors);
        Assert.True(editor.IsCorrection);
        Assert.Equal("RE-A", editor.CorrectedInvoiceNumber);
        Assert.Equal(3, main.Invoices.Count);

        main.Search = "RE-B";
        Assert.Single(main.Invoices);
    }

    [Fact]
    public void Main_FilterAndSearch_DatabaseFails_IsReported_AndListStays()
    {
        // Filter und Suche laufen im Setter einer Bindung – dort finge WPF die Ausnahme still ab
        var senderId = AddSender();
        Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = senderId, Number = "RE-A" });
        Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = senderId, Number = "RE-B" });
        var main = new MainViewModel(Services, Ui);
        BreakDatabase();

        main.Search = "RE-B";
        main.StatusFilter = main.StatusOptions.Single(o => o.Value == new StatusChoice(InvoiceStatus.Sent));

        Assert.Equal(2, Ui.Messages.Count(m => m.StartsWith("ERROR: Der Zugriff auf die Daten ist fehlgeschlagen")));
        Assert.Equal(["RE-A", "RE-B"], main.Invoices.Select(r => r.Number).Order());
        Assert.Equal("2 Belege", main.CountText);
        // Auswahlfelder springen zurück, damit sie zur Liste passen; die Suche behält den getippten Text
        Assert.Same(main.StatusOptions[0], main.StatusFilter);
        Assert.Equal("RE-B", main.Search);
        main.DocumentTypeFilter = main.DocumentTypeOptions[2];
        Assert.Same(main.DocumentTypeOptions[0], main.DocumentTypeFilter);
        main.SenderFilter = main.SenderOptions[1];
        Assert.Same(main.SenderOptions[0], main.SenderFilter);

        // „Aktualisieren“ ist ein Befehl (Meldung über die allgemeine Fehlerbehandlung) – Filter und Liste bleiben vollständig
        Assert.ThrowsAny<System.Data.Common.DbException>(main.Refresh);
        Assert.Equal(2, main.SenderOptions.Count);
        Assert.Equal(2, main.Invoices.Count);
    }

    [Fact]
    public void Main_RecipientFilter_SortedByName_KeepsSelection_FallsBackWhenDeleted()
    {
        var senderId = AddSender();
        Recipient R(string number, string name) => new() { CustomerNumber = number, Address = new Address { Name = name, Street = "W", Postcode = "1", City = "O" } };
        var zeta = Services.Recipients.Insert(R("10001", "Zeta AG"));
        var alpha = Services.Recipients.Insert(R("10002", "Alpha GmbH"));
        var sample = Samples.All().First().Invoice with { SenderId = senderId };
        Services.Invoices.CreateDraft(sample with { Number = "RE-Z", RecipientId = zeta });
        Services.Invoices.CreateDraft(sample with { Number = "RE-A", RecipientId = alpha });

        var main = new MainViewModel(Services, Ui);
        Assert.Equal(["Alle Empfänger", "10002 – Alpha GmbH", "10001 – Zeta AG"], main.RecipientOptions.Select(o => o.Label));
        Assert.Equal("Alpha GmbH", main.RecipientOptions[1].Name);   // Tastatursuche über den Namen
        Assert.Equal(2, main.Invoices.Count);

        main.RecipientFilter = main.RecipientOptions.Single(o => o.Value == zeta);
        Assert.Equal("RE-Z", Assert.Single(main.Invoices).Number);
        Assert.Equal("Empfänger: 10001 – Zeta AG", main.ListInfo().Filter);   // Kopf von Excel/PDF
        Assert.Equal("RE-Z", Assert.Single(main.ListEntries()).Number);         // Export wie die Liste

        main.Refresh();                                               // Auswahl bleibt erhalten
        Assert.Equal(zeta, main.RecipientFilter?.Value);
        Assert.Equal("RE-Z", Assert.Single(main.Invoices).Number);

        Services.Recipients.Delete(zeta);                             // Rechnung behält ihre Kopie des Empfängers
        main.Refresh();
        Assert.Same(RecipientFilterOption.All, main.RecipientFilter);
        Assert.Equal(2, main.Invoices.Count);
    }

    [Fact]
    public void Row_StatusKindAndCorrectionText()
    {
        var summary = new InvoiceSummary(1, InvoiceStatus.Finalized, InvoiceKind.Invoice, 1, "RE-1", "Kunde", new DateOnly(2026, 1, 2), 119m, null,
            CorrectionState: CorrectionState.Partial);
        var row = new InvoiceRow(summary, "Firma");
        Assert.Equal(InvoiceStatus.Finalized, row.StatusKind);
        Assert.Equal("Finalisiert", row.StatusText);
        Assert.True(row.HasCorrection);
        Assert.Equal("teilweise korrigiert", row.CorrectionText);
        Assert.Equal("Finalisiert · teilweise korrigiert", row.Status);

        var draft = new InvoiceRow(summary with { Status = InvoiceStatus.Draft, CorrectionState = CorrectionState.None }, "Firma");
        Assert.Equal("Entwurf", draft.StatusText);
        Assert.False(draft.HasCorrection);
        Assert.Equal("", draft.CorrectionText);
    }

    [Fact]
    public void OpenSum_OnlyFinalizedNotSent_CorrectionsSubtracted()
    {
        InvoiceRow Row(InvoiceStatus status, InvoiceKind kind, decimal gross) =>
            new(new InvoiceSummary(1, status, kind, 1, "X", "K", new DateOnly(2026, 1, 1), gross, null), "F");

        var rows = new[]
        {
            Row(InvoiceStatus.Finalized, InvoiceKind.Invoice, 100m),
            Row(InvoiceStatus.Finalized, InvoiceKind.Invoice, 50.5m),
            Row(InvoiceStatus.Finalized, InvoiceKind.Correction, 20m),
            Row(InvoiceStatus.Draft, InvoiceKind.Invoice, 1000m),
            Row(InvoiceStatus.Sent, InvoiceKind.Invoice, 1000m),
        };
        Assert.Equal(130.5m, MainViewModel.OpenSum(rows));
    }

    [Fact]
    public void StatusBar_CountAndOpenSum()
    {
        var sender = AddSender();
        CreateFinalized(sender, "RE-A");
        CreateDraft(sender, "RE-B");
        var main = Main();

        Assert.Equal("2 Belege", main.CountText);
        var gross = main.Invoices.Single(r => r.Number == "RE-A").Summary.GrossTotal;
        Assert.Equal("offen (nicht versendet): " + De.Euro(gross), main.OpenSumText);
        Assert.Contains(AppInfo.Version, main.VersionText);
        Assert.False(main.IsEmpty);

        main.Selected = main.Invoices.Single(r => r.Number == "RE-A");
        main.MarkSentCommand.Execute(null);
        Assert.Equal("offen (nicht versendet): " + De.Euro(0m), main.OpenSumText);

        main.Search = "RE-B";
        Assert.Equal("1 Beleg", main.CountText);
    }

    [Fact]
    public void EmptyState_DistinguishesEmptyDatabaseAndFilter()
    {
        var main = Main();
        Assert.True(main.IsEmpty);
        Assert.Equal("Noch keine Belege – mit „Neue Rechnung“ oder „Neues Angebot“ beginnen.", main.EmptyText);

        CreateDraft(AddSender(), "RE-A");
        main.Search = "gibt es nicht";
        Assert.True(main.HasSearch);
        Assert.True(main.IsEmpty);
        Assert.Equal("Keine Belege gefunden.", main.EmptyText);

        main.ClearSearchCommand.Execute(null);
        Assert.Equal("", main.Search);
        Assert.False(main.HasSearch);
        Assert.False(main.IsEmpty);
    }

    [Fact]
    public void New_WithoutSender_PointsToMasterDataMenu()
    {
        Main().NewCommand.Execute(null);
        Assert.Contains("INFO: " + MainViewModel.NoSenderHint, Ui.Messages);
        Assert.Contains("Stammdaten", MainViewModel.NoSenderHint);
        Assert.Empty(Ui.OpenedEditors);
    }

    [Fact]
    public void Search_UsesLoadedSenderNames_RefreshReloadsThem()
    {
        var senderId = AddSender();
        CreateFinalized(senderId, "RE-1");
        var main = new MainViewModel(Services, Ui);
        var oldName = main.Invoices.Single().SenderName;

        // Umbenennen an der Liste vorbei: die Suche fragt die Firmen nicht bei jedem Tastendruck neu ab
        Services.Senders.Update(Services.Senders.Get(senderId)! with { ShortName = "Neuname" });
        main.Search = "RE";
        Assert.Equal(oldName, main.Invoices.Single().SenderName);

        main.Refresh(); // z. B. nach „Stammdaten → Absendefirmen…“
        Assert.Equal("Neuname", main.Invoices.Single().SenderName);
    }
}
