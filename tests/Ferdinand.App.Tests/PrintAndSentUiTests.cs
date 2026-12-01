using Ferdinand.App.ViewModels;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Drucken finalisierter Rechnungen aus der Liste und „Als versendet markieren“ mit wählbarem Versanddatum.</summary>
public sealed class PrintAndSentUiTests : AppTestContext
{
    private (MainViewModel Main, long Id) FinalizedSelected(string number = "RE-P")
    {
        var id = Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = SenderId, Number = number });
        Assert.True(Services.Workflow.Finalize(id).Success);
        var main = new MainViewModel(Services, Ui);
        main.Selected = main.Invoices.Single(r => r.Number == number);
        return (main, id);
    }

    // ------------------------------------------------------------------ Drucken

    [Fact]
    public void Print_FinalizedInvoice_OpensArchivedPdf()
    {
        var (main, id) = FinalizedSelected();
        Assert.True(main.PrintCommand.CanExecute(null));
        main.PrintCommand.Execute(null);
        var path = Assert.Single(Ui.PrintedFiles);
        Assert.Equal(Services.Workflow.ResolveArchivePath(Services.Invoices.Get(id)!), path);
    }

    [Fact]
    public void Print_ChangedArchiveFile_IsRefused()
    {
        var (main, id) = FinalizedSelected();
        var path = Services.Workflow.ResolveArchivePath(Services.Invoices.Get(id)!)!;
        File.SetAttributes(path, FileAttributes.Normal);
        File.AppendAllText(path, "manipuliert");

        main.PrintCommand.Execute(null);
        Assert.Empty(Ui.PrintedFiles);
        Assert.Contains(Ui.Messages, m => m.Contains("fehlt oder wurde verändert"));
    }

    [Fact]
    public void Print_NotForDrafts()
    {
        Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = SenderId, Number = "RE-E" });
        var main = new MainViewModel(Services, Ui);
        main.Selected = main.Invoices.Single(r => r.Number == "RE-E");
        Assert.False(main.PrintCommand.CanExecute(null));
    }

    // ------------------------------------------------------------------ Versanddatum

    [Fact]
    public void MarkSent_AsksForDate_RangeFromFinalizationToToday()
    {
        var (main, id) = FinalizedSelected();
        var today = DateOnly.FromDateTime(DateTime.Today);
        main.MarkSentCommand.Execute(null);

        Assert.Contains(Ui.Messages, m => m.StartsWith("DATE: Als versendet markieren") && m.EndsWith($"[{today:yyyy-MM-dd}..{today:yyyy-MM-dd}]"));
        Assert.Equal(today, DateOnly.FromDateTime(Services.Invoices.Get(id)!.SentAt!.Value.LocalDateTime));
    }

    /// <summary>Zwei Benutzer markieren dieselbe Rechnung: der zweite bekommt einen Hinweis statt „Unerwarteter Fehler“.</summary>
    [Fact]
    public void MarkSent_InAnotherSessionMeanwhile_GivesHint_AndRefreshes()
    {
        var (main, id) = FinalizedSelected();
        Ui.DateAnswer = (initial, _, _) =>
        {
            Services.Invoices.MarkSent(id, DateTimeOffset.Now); // andere Sitzung, während die Abfrage offen ist
            return initial;
        };
        main.MarkSentCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.StartsWith("INFO: Rechnung RE-P wurde inzwischen in einer anderen Sitzung als versendet markiert."));
        Assert.Equal("Versendet", main.Invoices.Single(r => r.Summary.Id == id).StatusText);

        // schon vor dem Befehl versendet (Liste veraltet): ohne Datumsabfrage
        Ui.Messages.Clear();
        main.Selected = main.Invoices.Single(r => r.Summary.Id == id);
        main.MarkSentCommand.Execute(null);
        Assert.DoesNotContain(Ui.Messages, m => m.StartsWith("DATE:"));
    }

    [Fact]
    public void MarkSent_Cancel_OrDateOutOfRange_LeavesInvoiceUnsent()
    {
        var (main, id) = FinalizedSelected();
        Ui.DateAnswer = (_, _, _) => null;
        main.MarkSentCommand.Execute(null);
        Assert.Null(Services.Invoices.Get(id)!.SentAt);

        main.Selected = main.Invoices.Single(r => r.Number == "RE-P");
        Ui.DateAnswer = (_, _, max) => max.AddDays(1);
        main.MarkSentCommand.Execute(null);
        Assert.Null(Services.Invoices.Get(id)!.SentAt);
        Assert.Contains(Ui.Messages, m => m.Contains("Das Versanddatum muss zwischen"));
    }

    [Fact]
    public void SentAt_PastDayIsNoon_ButNeverBeforeFinalization_TodayIsNow()
    {
        var today = new DateOnly(2026, 11, 23);
        var finalized = new DateTimeOffset(2026, 11, 20, 15, 30, 0, TimeSpan.FromHours(1));

        Assert.Equal(new DateTime(2026, 11, 21, 12, 0, 0), MainViewModel.SentAt(new DateOnly(2026, 11, 21), today, finalized).DateTime);
        Assert.Equal(finalized, MainViewModel.SentAt(new DateOnly(2026, 11, 20), today, finalized));
        Assert.True((DateTimeOffset.Now - MainViewModel.SentAt(today, today, finalized)).Duration() < TimeSpan.FromMinutes(1));
    }
}
