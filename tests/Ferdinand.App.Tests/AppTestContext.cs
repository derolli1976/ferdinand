using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>
/// Grundlage der App-Tests: je Test ein frischer Datenordner mit <see cref="AppServices"/> und eine protokollierende
/// Dialog-Attrappe; auf Wunsch mit einer Absendefirma (<see cref="SenderId"/>). Aufgeräumt wird samt schreibgeschützter
/// Ablagedateien und offener SQLite-Verbindungen.
/// </summary>
public abstract class AppTestContext : IDisposable
{
    private readonly TempDirectory _temp = new("ferdinand-app-tests");

    /// <param name="withSender">Legt die Absendefirma <see cref="Samples.Sender"/> an.</param>
    protected AppTestContext(bool withSender = true)
    {
        Services = new AppServices(new AppSettings { DataDirectory = _temp.Path });
        if (withSender) SenderId = AddSender();
    }

    /// <summary>Datenordner des Tests (zugleich Platz für weitere Testdateien).</summary>
    protected string Dir => _temp.Path;

    protected AppServices Services { get; }

    internal FakeUi Ui { get; } = new();

    /// <summary>Id der beim Start angelegten Absendefirma (0 ohne Absendefirma).</summary>
    protected long SenderId { get; }

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Macht die SQLite-Datenbank unlesbar: Jede weitere Abfrage scheitert wie bei getrenntem Netzlaufwerk (die Datei
    /// wird nicht offen gehalten).
    /// </summary>
    protected void BreakDatabase() => File.WriteAllText(Services.Settings.DatabasePath, "keine Datenbank");

    protected long AddSender(SenderCompany? sender = null) => Services.Senders.Insert((sender ?? Samples.Sender()) with { Id = 0 });

    internal InvoiceEditorViewModel NewEditor(Invoice? existing = null) => new(Services, Ui, existing);

    internal MainViewModel Main(SettingsStore? store = null) => new(Services, Ui, store);

    /// <summary>Entwurf aus einer Beispielrechnung (Standard: die erste aus <see cref="Samples.All"/>).</summary>
    protected long CreateDraft(long senderId, string? number, Invoice? from = null) =>
        Services.Invoices.CreateDraft((from ?? Samples.All().First().Invoice) with { SenderId = senderId, Number = number });

    /// <summary>Finalisierte Rechnung aus einer Beispielrechnung.</summary>
    protected long CreateFinalized(long senderId, string number, Invoice? from = null)
    {
        var id = CreateDraft(senderId, number, from);
        Assert.True(Services.Workflow.Finalize(id).Success);
        return id;
    }

    /// <summary>Füllt die Maske mit einer vollständigen, finalisierbaren Rechnung (eine Position 25 Tsd. × 12,50 €).</summary>
    internal static void FillValid(InvoiceEditorViewModel vm, string number = "RE-1", string name = "Kunde AG")
    {
        vm.Number = number;
        vm.RecipientName = name;
        vm.RecipientStreet = "Kundenweg 5";
        vm.RecipientPostcode = "54321";
        vm.RecipientCity = "Kundenstadt";
        vm.Lines[0].Name = "Etiketten";
        vm.Lines[0].Description = "Format 50x30 mm\nweiß";
        vm.Lines[0].Quantity = "25";
        vm.Lines[0].UnitKey = "TSD";
        vm.Lines[0].Price = "12,50";
    }
}
