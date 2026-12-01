using Ferdinand.Core.Model;
using Ferdinand.Data;

namespace Ferdinand.Application.Demo;

/// <summary>
/// Fiktive Demodaten: zwei Musterfirmen – „Etiketten“ mit Brutto-, „Service“ mit Nettopreisen, je
/// mit Muster-Briefbogen –, drei Kunden und Rechnungen in allen Status (versendet, finalisiert, Storno, Teilkorrektur,
/// Entwürfe). Alle Daten sind erfunden. Datumswerte sind relativ zu <c>today</c>, die Rechnungsnummern enthalten das
/// Jahr von <c>today</c> (z. B. RE-2026-0101).
/// <para>Genutzt vom Demo-Modus (<c>Ferdinand.exe --demo</c>), von <c>tools/DemoData</c> (Bildschirmfotos) und den Tests.</para>
/// </summary>
public static class DemoSeeder
{
    public const string EtikettenTemplate = "briefbogen-muster-etiketten.pdf";
    public const string ServiceTemplate = "briefbogen-muster-service.pdf";

    /// <summary>Kurzinfo über die angelegten Daten (Ids für Tests und Werkzeuge).</summary>
    public sealed record Result(long EtikettenId, long ServiceId, long KundeAgId, int Year);

    /// <summary>Absendefirma „Muster Etiketten GmbH“ (Bruttopreise).</summary>
    public static SenderCompany Etiketten() => new()
    {
        ShortName = "Etiketten",
        Address = new Address { Name = "Muster Etiketten GmbH", Street = "Industriestraße 12", Postcode = "12345", City = "Musterstadt", CountryCode = "DE" },
        VatId = "DE999999999",
        TaxNumber = "123/456/78901",
        CommercialRegister = "HRB 12345 AG Musterstadt",
        Iban = "DE02 1203 0000 0000 2020 51",
        Bic = "BYLADEM1001",
        BankName = "Musterbank",
        ContactName = "Erika Muster",
        ContactEmail = "rechnung@muster-etiketten.example",
        ElectronicAddress = "rechnung@muster-etiketten.example",
    };

    /// <summary>Absendefirma „Muster Service GmbH“ (Nettopreise).</summary>
    public static SenderCompany Service() => Etiketten() with
    {
        ShortName = "Service",
        Address = new Address { Name = "Muster Service GmbH", Street = "Am Werkhof 3", Postcode = "12347", City = "Musterstadt", CountryCode = "DE" },
        VatId = "DE888888888",
        TaxNumber = "123/456/99999",
        CommercialRegister = "HRB 67890 AG Musterstadt",
        Iban = "DE89 3704 0044 0532 0130 00",
        Bic = "COBADEFFXXX",
        BankName = "Beispielsparkasse",
        ContactName = "Max Muster",
        ContactEmail = "service@muster-service.example",
        ElectronicAddress = "service@muster-service.example",
        PriceMode = PriceMode.Net,
    };

    /// <summary>Eingebetteter Muster-Briefbogen (<see cref="EtikettenTemplate"/> oder <see cref="ServiceTemplate"/>).</summary>
    public static byte[] Template(string fileName)
    {
        using var stream = typeof(DemoSeeder).Assembly.GetManifestResourceStream("Ferdinand.Demo." + fileName)
                           ?? throw new FileNotFoundException($"Eingebetteter Briefbogen fehlt: {fileName}");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>
    /// Legt im (leeren) Datenordner von <paramref name="settings"/> eine Datenbank mit den Demodaten an und finalisiert
    /// die Rechnungen in die Ablage.
    /// </summary>
    /// <exception cref="InvalidOperationException">Es existiert schon eine Datenbank oder eine Rechnung ließ sich nicht finalisieren.</exception>
    /// <summary>Bearbeiter der Demodaten im Bearbeitungsprotokoll (SQLite).</summary>
    public static readonly AuditActor DemoActor = new(@"MUSTER\mmuster", "TS01");

    public static Result Seed(AppSettings settings, DateOnly today)
    {
        Database db;
        if (settings.DatabaseKind == DatabaseKind.SqlServer)
        {
            // SQL Server (Bildschirmfotos): eingerichtete, leere Datenbank (Einrichtungsskript); PDFs in Datenbank und Ablage
            db = settings.CreateDatabase();
            db.EnsureCreated();
            if (new SenderRepository(db).List().Count > 0)
                throw new InvalidOperationException($"Die Datenbank {db.Location} enthält bereits Daten.");
        }
        else
        {
            if (File.Exists(settings.DatabasePath))
                throw new InvalidOperationException($"Im Ordner existiert bereits eine Datenbank: {settings.DatabasePath}");
            db = new SqliteDatabase(settings.DatabasePath);
            db.EnsureCreated();
        }
        // Erfundener Bearbeiter im Protokoll der Demodaten (Demo-Modus, Bildschirmfotos) – nie der echte Windows-Login.
        // Bei SQL Server setzt der Server den Login selbst; Bilder der Historie daher aus SQLite-Demodaten.
        db.Actor = DemoActor;
        var senders = new SenderRepository(db);
        var recipients = new RecipientRepository(db);
        var invoices = new InvoiceRepository(db);
        var workflow = new InvoiceWorkflow(invoices, senders, settings.EffectiveArchiveDirectory,
            new Output.InvoiceDocumentGenerator { Demo = settings.IsDemo });

        // Reihenfolge nicht ändern: Ids und Erstellungszeitpunkte bestimmen die Sortierung (Tests, Bildschirmfotos)
        var (etiketten, service) = SeedSenders(senders);
        var (kundeAg, handel) = SeedRecipients(recipients);
        var seeder = new InvoiceSeeder(invoices, workflow, today, etiketten, service, recipients.Get(kundeAg)!, recipients.Get(handel)!);
        var sent = seeder.FinalInvoices();
        seeder.Corrections(sent);
        seeder.Drafts();
        seeder.Offers();
        // Prüfung vor dem Finalisieren: erst jetzt einschalten (die finalisierten Service-Rechnungen oben brauchten
        // sonst eine Freigabe); der Entwurf SV-…-0041 wartet auf Freigabe
        senders.Update(senders.Get(service)! with { RequireReview = true });
        seeder.SubmitForReview(service);
        return new Result(etiketten, service, kundeAg, today.Year);
    }

    /// <summary>Beide Musterfirmen mit ihren Briefbögen.</summary>
    private static (long Etiketten, long Service) SeedSenders(SenderRepository senders)
    {
        var etiketten = senders.Insert(Etiketten());
        var service = senders.Insert(Service());
        senders.SetTemplate(etiketten, EtikettenTemplate, Template(EtikettenTemplate));
        senders.SetTemplate(service, ServiceTemplate, Template(ServiceTemplate));
        return (etiketten, service);
    }

    /// <summary>Drei Kunden (Inland, EU, Drittland).</summary>
    private static (long KundeAg, long Handel) SeedRecipients(RecipientRepository recipients)
    {
        var kundeAg = recipients.Insert(new Recipient
        {
            Address = new Address { Name = "Kunde AG", Street = "Kundenweg 5", Postcode = "54321", City = "Kundenstadt" },
            VatId = "DE123456789", DefaultContact = "Frau Beispiel", ElectronicAddress = "einkauf@kunde.example",
        });
        var handel = recipients.Insert(new Recipient
        {
            Address = new Address { Name = "Beispiel Handels GmbH", Street = "Ringstraße 1", Postcode = "1010", City = "Wien", CountryCode = "AT" },
            VatId = "ATU12345678", DefaultContact = "Herr Muster",
        });
        recipients.Insert(new Recipient
        {
            Address = new Address { Name = "Exempel AG", Street = "Bahnhofstrasse 10", Postcode = "8001", City = "Zürich", CountryCode = "CH" },
            VatId = "CHE123456789",
        });
        return (kundeAg, handel);
    }

    /// <summary>Legt die Demo-Rechnungen an: finalisierte, Korrekturen, Entwürfe und Angebote.</summary>
    private sealed class InvoiceSeeder(
        InvoiceRepository invoices, InvoiceWorkflow workflow, DateOnly today, long etiketten, long service,
        Recipient kundeAg, Recipient handel)
    {
        /// <summary>Finalisierte Rechnungen; liefert die versendete Rechnung (wird später teilweise korrigiert).</summary>
        public long FinalInvoices()
        {
            // Finalisiert und versendet
            var sent = invoices.CreateDraft(Head(etiketten, No("RE", 101), Mixed()));
            Finalize(sent);
            invoices.MarkSent(sent, DateTimeOffset.Now);

            // Finalisiert: innergemeinschaftliche Lieferung nach Österreich
            Finalize(invoices.CreateDraft(Head(etiketten, No("RE", 102), Line("Etiketten", 10, "TSD", 9.90m, TaxCategory.K)) with
            {
                RecipientId = handel.Id, Recipient = handel with { DefaultContact = null }, ContactPerson = "Herr Muster",
            }));

            // Finalisiert: Service mit Nettopreisen und Leistungszeitraum
            Finalize(invoices.CreateDraft(Head(service, No("SV", 40), Line("Wartung", 1, "PAU", 595m, description: "Monatliche Wartung")) with
            {
                ServiceDate = null, ServicePeriodStart = today.AddDays(-31), ServicePeriodEnd = today.AddDays(-2),
            }));
            return sent;
        }

        /// <summary>Storno einer weiteren Rechnung und Teilkorrektur von <paramref name="sent"/>.</summary>
        public void Corrections(long sent)
        {
            // Storno einer Rechnung
            var storniert = invoices.CreateDraft(Head(etiketten, No("RE", 104), Line("Kleinteil", 12_500, "STK", 0.0279m)));
            Finalize(storniert);
            var storno = invoices.CreateCorrection(storniert, today, cancellation: true);
            invoices.UpdateDraft(invoices.Get(storno)! with { Number = No("ST", 1) });
            Finalize(storno);

            // Teilkorrektur der versendeten Rechnung
            var teil = invoices.CreateCorrection(sent, today);
            var teilInvoice = invoices.Get(teil)!;
            invoices.UpdateDraft(teilInvoice with
            {
                Number = No("KO", 1),
                Lines = [teilInvoice.Lines[0] with { Quantity = 2, Description = "Reklamation: 2 Tsd. fehlerhaft gedruckt" }],
            });
            Finalize(teil);
        }

        public void Drafts()
        {
            invoices.CreateDraft(Head(etiketten, No("RE", 103), Line("Kleinteil", 1, "STK", 1.22m, description: "Testposition\nzweite Zeile")));
            invoices.CreateDraft(Head(etiketten, No("RE", 105), Mixed())); // Beispiel der Bedienungsanleitung
            invoices.CreateDraft(Head(service, null, Line("Bauleistung", 1, "PAU", 1500m, TaxCategory.AE, description: "Montage gem. Angebot")));
            invoices.CreateDraft(Head(service, No("SV", 41),
                Line("Etiketten", 25, "TSD", 10.50m, description: "Format 50x30 mm\nweiß, permanent haftend"),
                Line("Fachbuch", 3, "STK", 23.36m, 7, description: "Druckausgabe"),
                Line("Montage", 2.5m, "STD", 75m, description: "Vor-Ort-Service"))); // Nettopreise
        }

        /// <summary>
        /// Drei Angebote der Etiketten-Firma, älter als die Rechnungen (die Liste beginnt weiter mit diesen): abgerechnet
        /// (angenommen, daraus RE-…-0106 finalisiert), erstellt und offen, Entwurf.
        /// </summary>
        public void Offers()
        {
            var billed = invoices.CreateDraft(Offer(No("AN", 11), today.AddDays(-20), Mixed()));
            Finalize(billed);
            invoices.SetOfferDecision(billed, OfferDecision.Accepted);
            var fromOffer = invoices.CreateInvoiceFromOffer(billed, today.AddDays(-6));
            var invoice = invoices.Get(fromOffer)!;
            invoices.UpdateDraft(invoice with { Number = No("RE", 106), DueDate = invoice.InvoiceDate.AddDays(14) });
            Finalize(fromOffer);

            Finalize(invoices.CreateDraft(Offer(No("AN", 12), today.AddDays(-5),
                Line("Etiketten", 50, "TSD", 11.90m, description: "Format 70x40 mm\ngelb, ablösbar"))));

            invoices.CreateDraft(Offer(No("AN", 13), today.AddDays(-3),
                Line("Etiketten", 100, "TSD", 10.90m, description: "Format 50x30 mm\nweiß, permanent haftend"),
                Line("Montage", 4, "STD", 89.25m, description: "Einrichtung des Etikettendruckers")));
        }

        /// <summary>Angebot an die Kunde AG: 30 Tage gültig, mit Einleitung und Schlusstext, ohne Leistungsdatum und Fälligkeit.</summary>
        private Invoice Offer(string number, DateOnly date, params InvoiceLine[] lines) => Head(etiketten, number, lines) with
        {
            DocumentType = DocumentType.Offer,
            InvoiceDate = date,
            ServiceDate = null,
            DueDate = null,
            ValidUntil = date.AddDays(30),
            IntroText = "vielen Dank für Ihre Anfrage. Gern bieten wir Ihnen an:",
            FreeText = "Wir freuen uns auf Ihren Auftrag.",
        };

        /// <summary>Den Entwurf SV-…-0041 der Service GmbH zur Prüfung einreichen.</summary>
        public void SubmitForReview(long senderId)
        {
            var draft = invoices.List(senderId: senderId, search: No("SV", 41)).Single(s => s.Number == No("SV", 41));
            invoices.SubmitForReview(draft.Id);
        }

        private string No(string prefix, int n) => $"{prefix}-{today.Year}-{n:0000}";

        /// <summary>Kopfdaten wie eine übliche Rechnung an die Kunde AG: vor zwei Tagen, Leistung am Vortag, 14 Tage Zahlungsziel.</summary>
        private Invoice Head(long senderId, string? number, params InvoiceLine[] lines)
        {
            var invoiceDate = today.AddDays(-2);
            return new Invoice
            {
                SenderId = senderId,
                PriceMode = senderId == service ? PriceMode.Net : PriceMode.Gross,
                Number = number,
                InvoiceDate = invoiceDate,
                ServiceDate = invoiceDate.AddDays(-1),
                DueDate = invoiceDate.AddDays(14),
                RecipientId = kundeAg.Id,
                Recipient = kundeAg with { DefaultContact = null },
                ContactPerson = "Frau Beispiel",
                OrderNumber = "BEST-4711",
                BuyerReference = "Projekt X",
                PaymentTerms = "Zahlbar innerhalb von 14 Tagen ohne Abzug.",
                FreeText = "Vielen Dank für Ihren Auftrag.",
                Lines = lines,
            };
        }

        private static InvoiceLine[] Mixed() =>
        [
            Line("Etiketten", 25, "TSD", 12.50m, description: "Format 50x30 mm\nweiß, permanent haftend"),
            Line("Fachbuch", 3, "STK", 24.99m, 7, description: "Druckausgabe"),
            Line("Montage", 2.5m, "STD", 89.25m, description: "Vor-Ort-Service"),
        ];

        private void Finalize(long id)
        {
            var r = workflow.Finalize(id);
            if (!r.Success)
                throw new InvalidOperationException("Demodaten: " + string.Join("; ", r.Issues.Select(i => i.Message)));
        }
    }

    private static InvoiceLine Line(string name, decimal qty, string unit, decimal price, decimal rate = 19m,
        TaxCategory cat = TaxCategory.S, string? description = null) => new()
    {
        Name = name, Description = description, Quantity = qty, UnitKey = unit, UnitPrice = price,
        TaxCategory = cat, TaxRate = cat == TaxCategory.S ? rate : 0m, ExemptionReason = TaxTexts.DefaultExemptionReason(cat),
    };

    private static InvoiceLine Line(string name, decimal qty, string unit, decimal price, TaxCategory cat, string? description = null) =>
        Line(name, qty, unit, price, 19m, cat, description);
}
