using Ferdinand.Application;
using Ferdinand.Application.Demo;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Microsoft.Data.Sqlite;

namespace Ferdinand.Integration.Tests;

/// <summary>Phase 12: Demo-Modus (Demodaten, temporäre Sitzung, Wasserzeichen).</summary>
public sealed class DemoTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ferdinand-it", Guid.NewGuid().ToString("N"));
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (!Directory.Exists(_root)) return;
        foreach (var f in Directory.GetFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Fact]
    public void Seed_CreatesFirmsCustomersAndInvoicesInAllStates()
    {
        var settings = new AppSettings { DataDirectory = Path.Combine(_root, "daten") };
        Directory.CreateDirectory(settings.DataDirectory);
        var result = DemoSeeder.Seed(settings, Today);
        var db = new Database(settings.DatabasePath);
        var y = Today.Year;

        var senders = new SenderRepository(db);
        Assert.Equal(PriceMode.Gross, senders.Get(result.EtikettenId)!.PriceMode);
        Assert.Equal(PriceMode.Net, senders.Get(result.ServiceId)!.PriceMode);
        Assert.NotNull(senders.GetTemplate(result.EtikettenId));
        Assert.NotNull(senders.GetTemplate(result.ServiceId));
        Assert.Equal(3, new RecipientRepository(db).Search(null, 100).Count);

        var invoices = new InvoiceRepository(db);
        var list = invoices.List(limit: -1);
        InvoiceSummary Of(string number) => list.Single(i => i.Number == number);
        Assert.Equal(InvoiceStatus.Sent, Of($"RE-{y}-0101").Status);
        Assert.Equal(CorrectionState.Partial, Of($"RE-{y}-0101").CorrectionState);
        Assert.Equal(CorrectionState.Cancelled, Of($"RE-{y}-0104").CorrectionState);
        Assert.Equal(InvoiceStatus.Finalized, Of($"SV-{y}-0040").Status);
        Assert.Equal(708.05m, Of($"SV-{y}-0040").GrossTotal);      // 595 netto + 19 %
        Assert.Equal(610.49m, Of($"SV-{y}-0041").GrossTotal);      // Nettopreise, Entwurf
        Assert.Equal(610.60m, Of($"RE-{y}-0105").GrossTotal);      // Beispiel der Anleitung, brutto
        Assert.Equal(4, list.Count(i => i.Status == InvoiceStatus.Draft));
        Assert.Equal(6, list.Count(i => i.Status != InvoiceStatus.Draft));

        foreach (var s in list.Where(i => i.Status != InvoiceStatus.Draft))
            Assert.True(File.Exists(Path.Combine(settings.EffectiveArchiveDirectory, invoices.Get(s.Id)!.PdfPath!)), s.Number);
        // Datumswerte relativ zu heute
        Assert.Equal(Today.AddDays(-2), Of($"RE-{y}-0105").InvoiceDate);
    }

    [Fact]
    public void Seed_IntoExistingDatabase_Fails()
    {
        var settings = new AppSettings { DataDirectory = Path.Combine(_root, "daten") };
        Directory.CreateDirectory(settings.DataDirectory);
        DemoSeeder.Seed(settings, Today);
        Assert.Throws<InvalidOperationException>(() => DemoSeeder.Seed(settings, Today));
    }

    [Fact]
    public void Session_UsesFreshTempFolder_AndDeletesItOnDispose()
    {
        string dir;
        using (var session = DemoSession.Start(Today, _root))
        {
            dir = session.Directory;
            Assert.True(session.Settings.IsDemo);
            Assert.StartsWith(Path.Combine(_root, DemoSession.FolderPrefix), dir);
            Assert.True(File.Exists(session.Settings.DatabasePath));
            Assert.NotEmpty(Directory.GetFiles(session.Settings.EffectiveArchiveDirectory, "*.pdf", SearchOption.AllDirectories));
            // eine laufende Demo ist gesperrt
            Assert.False(SessionLock.TryAcquire(dir, out _, out _));
        }
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public void CleanupStale_RemovesAbandonedFolders_KeepsRunningSessions()
    {
        var abandoned = Path.Combine(_root, DemoSession.FolderPrefix + "alt");
        Directory.CreateDirectory(Path.Combine(abandoned, "Ablage"));
        var readOnly = Path.Combine(abandoned, "Ablage", "x.pdf");
        File.WriteAllText(readOnly, "x");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        var other = Path.Combine(_root, "kein-demo");
        Directory.CreateDirectory(other);

        using var running = DemoSession.Start(Today, _root);
        DemoSession.CleanupStale(_root);

        Assert.False(Directory.Exists(abandoned));
        Assert.True(Directory.Exists(running.Directory));
        Assert.True(Directory.Exists(other));
    }

    [Fact]
    public void Settings_DemoFlag_IsNeverSaved()
    {
        var store = new SettingsStore(Path.Combine(_root, "app"), Path.Combine(_root, "user"), Path.Combine(_root, "common"),
            Path.Combine(_root, "legacy-user"), Path.Combine(_root, "legacy-common"));
        store.Save(new AppSettings { DataDirectory = @"C:\Daten", IsDemo = true });
        Assert.DoesNotContain("IsDemo", File.ReadAllText(store.UserFile));
        Assert.False(store.Load().IsDemo);
    }

    /// <summary>Auch mit Wasserzeichen „DEMO“ bleiben die Rechnungen gültige PDF/A-3-/EN-16931-Dokumente.</summary>
    [Fact]
    public void DemoPdfs_WithWatermark_PassMustang()
    {
        using var session = DemoSession.Start(Today, _root);
        var outDir = Path.Combine(Mustang.RepoRoot, "artifacts", "beispiele");
        Directory.CreateDirectory(outDir);
        foreach (var name in new[] { $"RE-{Today.Year}-0101.pdf", $"SV-{Today.Year}-0040.pdf" })
        {
            var source = Directory.GetFiles(session.Settings.EffectiveArchiveDirectory, name, SearchOption.AllDirectories).Single();
            var target = Path.Combine(outDir, "demo_" + name);
            File.Copy(source, target, overwrite: true);
            File.SetAttributes(target, FileAttributes.Normal);
            var result = Mustang.Validate(target);
            Assert.True(result.Passed, $"{name}: PDF/A {result.PdfACompliant}, XML {result.XmlValid}, {string.Join(" | ", result.Messages)}");
        }
    }
}
