using Dapper;
using Ferdinand.Core.Model;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Data.Tests;

/// <summary>Finalisieren bei gleichzeitigen Sitzungen: geänderter Entwurf, Korrekturgrenze in derselben Transaktion, Schreibsperre.</summary>
public abstract class FinalizeConcurrencyTests(TestStore store) : CorrectionTestBase(store)
{
    public sealed class Sqlite() : FinalizeConcurrencyTests(TestStore.Sqlite())
    {
        [Fact]
        public void BeginTransaction_NotDeferred_TakesWriteLockImmediately()
        {
            // Grundlage für BeginWrite: BeginTransaction(deferred: false) entspricht BEGIN IMMEDIATE
            using var a = (SqliteConnection)_db.Open();
            using var tx = a.BeginTransaction(deferred: false);
            using var b = _db.Open();
            b.Execute("PRAGMA busy_timeout = 0;");
            // Microsoft.Data.Sqlite wiederholt bei SQLITE_BUSY bis zum CommandTimeout (Standard 30 s)
            var ex = Assert.Throws<SqliteException>(() => b.Execute("BEGIN IMMEDIATE;", commandTimeout: 1));
            Assert.Equal(5, ex.SqliteErrorCode); // SQLITE_BUSY
        }
    }

    public sealed class SqlServer() : FinalizeConcurrencyTests(TestStore.SqlServer());

    [Fact]
    public void ParallelFinalize_OfSameDraft_OnlyOneSucceeds()
    {
        var id = _invoices.CreateDraft(_invoices.Get(Finalized("RE-1"))! with { Id = 0, Number = "RE-2", Status = InvoiceStatus.Draft });
        var fingerprint = InvoiceRepository.Fingerprint(_invoices.Get(id)!);

        var results = Enumerable.Range(0, 4).AsParallel().WithDegreeOfParallelism(4).Select(i =>
        {
            try
            {
                _invoices.MarkFinalized(id, new SenderCompany(), $"RE-2-{i}.pdf", "hash", DateTimeOffset.Now, fingerprint);
                return (Exception?)null;
            }
            catch (InvoiceLockedException ex) { return ex; }
        }).ToList();

        Assert.Single(results, r => r is null);
        Assert.Equal(InvoiceStatus.Finalized, _invoices.Get(id)!.Status);
    }

    [Fact]
    public void ParallelCustomers_GetDistinctNumbers()
    {
        var recipients = new RecipientRepository(_db);
        var ids = Enumerable.Range(0, 8).AsParallel().WithDegreeOfParallelism(8)
            .Select(i => recipients.Insert(new Recipient { Address = new Address { Name = $"Kunde {i}" } }))
            .ToList();

        var numbers = ids.Select(id => recipients.Get(id)!.CustomerNumber).ToList();
        Assert.Equal(Enumerable.Range(10001, 8).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)), numbers.Order());
    }

    [Fact]
    public void MarkFinalized_ChangedDraft_IsRejected_AndNothingChanges()
    {
        var id = _invoices.CreateDraft(_invoices.Get(Finalized("RE-1"))! with { Id = 0, Number = "RE-2", Status = InvoiceStatus.Draft });
        var rendered = _invoices.Get(id)!;
        _invoices.UpdateDraft(rendered with { FreeText = "nachträglich geändert" }); // z. B. andere Sitzung

        Assert.Throws<FinalizeConflictException>(() =>
            _invoices.MarkFinalized(id, new SenderCompany(), "RE-2.pdf", "hash", DateTimeOffset.Now, InvoiceRepository.Fingerprint(rendered)));
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(id)!.Status);

        _invoices.MarkFinalized(id, new SenderCompany(), "RE-2.pdf", "hash", DateTimeOffset.Now, InvoiceRepository.Fingerprint(_invoices.Get(id)!));
        Assert.Equal(InvoiceStatus.Finalized, _invoices.Get(id)!.Status);
    }

    [Fact]
    public void MarkFinalized_RechecksCorrectionLimit_InSameTransaction()
    {
        // Zwei Sitzungen haben je eine Korrektur über den ganzen Betrag geprüft; nur die erste darf gesperrt werden
        var original = Finalized("RE-1");
        var first = _invoices.CreateCorrection(original, Today);
        var second = _invoices.CreateCorrection(original, Today);
        Finalize(first, "KO-1");

        _invoices.UpdateDraft(_invoices.Get(second)! with { Number = "KO-2" });
        var ex = Assert.Throws<FinalizeConflictException>(() =>
            _invoices.MarkFinalized(second, new SenderCompany(), "KO-2.pdf", "hash", DateTimeOffset.Now));
        Assert.Contains("übersteigt", ex.Message);
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(second)!.Status);

        // Storno nach Teilkorrektur ebenso
        var storno = _invoices.CreateCorrection(Finalized("RE-3"), Today, cancellation: true);
        var partial = _invoices.CreateCorrection(_invoices.Get(storno)!.CorrectedInvoiceId!.Value, Today);
        _invoices.UpdateDraft(_invoices.Get(partial)! with { Lines = [Line(1, 11.90m)] });
        Finalize(partial, "KO-3");
        _invoices.UpdateDraft(_invoices.Get(storno)! with { Number = "ST-3" });
        Assert.Throws<FinalizeConflictException>(() => _invoices.MarkFinalized(storno, new SenderCompany(), "ST-3.pdf", "hash", DateTimeOffset.Now));
    }
}
