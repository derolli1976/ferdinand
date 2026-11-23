// Füllt einen Datenordner mit fiktiven Demodaten (zwei Musterfirmen – Etiketten mit Brutto-, Service mit Nettopreisen –,
// Empfänger, Rechnungen in allen Status).
// Aufruf: dotnet run --project tools/DemoData -- <Datenordner>
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Tests;

if (args.Length != 1)
{
    Console.Error.WriteLine("Aufruf: DemoData <Datenordner>");
    return 1;
}

var settings = new AppSettings { DataDirectory = Path.GetFullPath(args[0]) };
if (File.Exists(settings.DatabasePath))
{
    Console.Error.WriteLine($"Im Ordner existiert bereits eine Datenbank: {settings.DatabasePath}");
    return 1;
}

var repoRoot = FindRepoRoot();
var db = new Database(settings.DatabasePath);
db.EnsureCreated();
var senders = new SenderRepository(db);
var recipients = new RecipientRepository(db);
var invoices = new InvoiceRepository(db);
var workflow = new InvoiceWorkflow(db, settings.EffectiveArchiveDirectory);

var etiketten = senders.Insert(Samples.Sender() with { Id = 0 });
var service = senders.Insert(Samples.ServiceSender() with { Id = 0, PriceMode = PriceMode.Net });
senders.SetTemplate(etiketten, "briefbogen-muster-etiketten.pdf",
    File.ReadAllBytes(Path.Combine(repoRoot, "assets", "vorlagen", "briefbogen-muster-etiketten.pdf")));
senders.SetTemplate(service, "briefbogen-muster-service.pdf",
    File.ReadAllBytes(Path.Combine(repoRoot, "assets", "vorlagen", "briefbogen-muster-service.pdf")));

var kundeAg = recipients.Insert(new Recipient
{
    Address = new Address { Name = "Kunde AG", Street = "Kundenweg 5", Postcode = "54321", City = "Kundenstadt" },
    VatId = "DE123456789", DefaultContact = "Frau Beispiel", ElectronicAddress = "einkauf@kunde.example",
});
recipients.Insert(new Recipient
{
    Address = new Address { Name = "Beispiel Handels GmbH", Street = "Ringstraße 1", Postcode = "1010", City = "Wien", CountryCode = "AT" },
    VatId = "ATU12345678", DefaultContact = "Herr Muster",
});
recipients.Insert(new Recipient
{
    Address = new Address { Name = "Exempel AG", Street = "Bahnhofstrasse 10", Postcode = "8001", City = "Zürich", CountryCode = "CH" },
    VatId = "CHE123456789",
});

// Rechnungen an die (deutsche) Kunde AG mit deren Stammsatz verknüpfen, alle anderen ohne Kundennummer
var kundeAgNumber = recipients.Get(kundeAg)!.CustomerNumber;
Invoice Pick(string name, string? number, long senderId)
{
    // Preisart der Firma übernehmen (wie eine neue Rechnung in der Maske)
    var inv = Samples.All().Single(c => c.Name == name).Invoice with
    {
        SenderId = senderId, Number = number, PriceMode = senderId == service ? PriceMode.Net : PriceMode.Gross,
    };
    var isKundeAg = inv.Recipient.Address is { Name: "Kunde AG", CountryCode: "DE" };
    return inv with
    {
        RecipientId = isKundeAg ? kundeAg : null,
        Recipient = inv.Recipient with { CustomerNumber = isKundeAg ? kundeAgNumber : null },
    };
}

// Finalisiert + versendet
var a = invoices.CreateDraft(Pick("gemischt_tsd", "RE-2026-0101", etiketten));
Check(workflow.Finalize(a));
invoices.MarkSent(a, DateTimeOffset.Now);
// Finalisiert, noch nicht versendet
Check(workflow.Finalize(invoices.CreateDraft(Pick("igl", "RE-2026-0102", etiketten))));
Check(workflow.Finalize(invoices.CreateDraft(Pick("zeitraum", "SV-2026-0040", service))));
// Storno einer Rechnung und Teilkorrektur einer anderen (Phase 5)
var storniert = invoices.CreateDraft(Pick("kleinstpreis", "RE-2026-0104", etiketten));
Check(workflow.Finalize(storniert));
var storno = invoices.CreateCorrection(storniert, DateOnly.FromDateTime(DateTime.Today), cancellation: true);
invoices.UpdateDraft(invoices.Get(storno)! with { Number = "ST-2026-0001" });
Check(workflow.Finalize(storno));
var teil = invoices.CreateCorrection(a, DateOnly.FromDateTime(DateTime.Today));
var teilInvoice = invoices.Get(teil)!;
invoices.UpdateDraft(teilInvoice with
{
    Number = "KO-2026-0001",
    Lines = [teilInvoice.Lines[0] with { Quantity = 2, Description = "Reklamation: 2 Tsd. fehlerhaft gedruckt" }],
});
Check(workflow.Finalize(teil));
// Entwürfe
invoices.CreateDraft(Pick("rundung_122", "RE-2026-0103", etiketten));
invoices.CreateDraft(Pick("gemischt_tsd", "RE-2026-0105", etiketten)); // Beispiel der Bedienungsanleitung
invoices.CreateDraft(Pick("reverse_charge", null, service));
invoices.CreateDraft(Pick("netto_gemischt_tsd", "SV-2026-0041", service)); // Nettopreise (Phase 11)

Console.WriteLine($"Demodaten angelegt in {settings.DataDirectory}");
return 0;

static void Check(FinalizeResult r)
{
    if (!r.Success) throw new InvalidOperationException(string.Join("; ", r.Issues.Select(i => i.Message)));
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ferdinand.slnx"))) dir = dir.Parent;
    return dir?.FullName ?? throw new DirectoryNotFoundException("Repo-Wurzel nicht gefunden.");
}
