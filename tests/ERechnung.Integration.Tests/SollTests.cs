using ERechnung.Application;
using ERechnung.Core.Model;
using ERechnung.Data;
using ERechnung.Output.Tests;
using Microsoft.Data.Sqlite;

namespace ERechnung.Integration.Tests;

/// <summary>Phase 5b – Soll: Hinweise im Ablauf, Ablagenamen (C1), defekte Einstellungen (C4).</summary>
public sealed class SollTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "erechnung-it", Guid.NewGuid().ToString("N"));

    public SollTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in Directory.Exists(_dir) ? Directory.GetFiles(_dir, "*", SearchOption.AllDirectories) : [])
            File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private (InvoiceWorkflow Workflow, InvoiceRepository Invoices, long SenderId) Setup(DateTimeOffset now)
    {
        var db = new Database(Path.Combine(_dir, "daten.db"));
        db.EnsureCreated();
        var senderId = new SenderRepository(db).Insert(Samples.Sender() with { Id = 0 });
        return (new InvoiceWorkflow(db, Path.Combine(_dir, "Ablage"), time: new FixedTime(now)), new InvoiceRepository(db), senderId);
    }

    private static Invoice Sample(long senderId) =>
        Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with { SenderId = senderId, Number = "RE-2026-0001" };

    [Fact]
    public void Check_UsesWorkflowClock_ForDateWarning_AndFinalizeReportsIt()
    {
        var invoice = Sample(0);
        var (workflow, invoices, senderId) = Setup(new DateTimeOffset(invoice.InvoiceDate.AddYears(2).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
        invoice = invoice with { SenderId = senderId };

        var warning = Assert.Single(workflow.Check(invoice));
        Assert.True(warning.IsWarning);
        Assert.Equal("InvoiceDate", warning.Field);

        var result = workflow.Finalize(invoices.CreateDraft(invoice));
        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));
        Assert.Contains(warning.Message, result.Warnings);
    }

    [Fact]
    public void Check_AtInvoiceDate_HasNoIssues()
    {
        var invoice = Sample(0);
        var (workflow, _, senderId) = Setup(new DateTimeOffset(invoice.InvoiceDate.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero));
        Assert.Empty(workflow.Check(invoice with { SenderId = senderId }));
    }

    [Fact]
    public void RelativeArchivePath_EscapesReservedNames_AndLimitsLength()
    {
        var sender = Samples.Sender() with { ShortName = "", Address = Samples.Sender().Address with { Name = new string('X', 80) } };
        var path = InvoiceWorkflow.RelativeArchivePath(sender, Sample(1) with { Number = "nul" });
        Assert.Equal(Path.Combine(new string('X', 60), Sample(1).InvoiceDate.Year.ToString(), "_nul.pdf"), path);
        Assert.Equal("_COM1", InvoiceWorkflow.SafeName("COM1"));
    }

    // ------------------------------------------------------------------ C4 Einstellungen

    [Fact]
    public void Settings_BrokenMachineFile_IsSkippedWithMessage_UserFileWins()
    {
        var app = Path.Combine(_dir, "app");
        var user = Path.Combine(_dir, "user");
        Directory.CreateDirectory(app);
        var machineFile = Path.Combine(app, "erechnung.settings.json");
        File.WriteAllText(machineFile, "{ \"DataDirectory\": ");
        var store = new SettingsStore(app, user, Path.Combine(_dir, "common"));

        var defaults = store.Load(out var error);
        Assert.False(defaults.IsConfigured);
        Assert.NotNull(error);
        Assert.Contains(machineFile, error);
        Assert.Contains("fehlerhaft", error);

        store.Save(new AppSettings { DataDirectory = @"\\server\user" });
        Assert.Equal(@"\\server\user", store.Load(out error).DataDirectory);
        Assert.Contains(machineFile, error);
        Assert.Equal(@"\\server\user", store.Load().DataDirectory); // ohne Meldung, wirft nicht
    }

    [Fact]
    public void Settings_ValidFiles_HaveNoError()
    {
        var store = new SettingsStore(Path.Combine(_dir, "app"), Path.Combine(_dir, "user"), Path.Combine(_dir, "common"));
        store.Load(out var error);
        Assert.Null(error);
        store.Save(new AppSettings { DataDirectory = @"\\server\user" });
        Assert.Equal(@"\\server\user", store.Load(out error).DataDirectory);
        Assert.Null(error);
    }
}
