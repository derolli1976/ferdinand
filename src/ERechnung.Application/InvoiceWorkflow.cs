using System.Security.Cryptography;
using ERechnung.Core.Model;
using ERechnung.Core.Validation;
using ERechnung.Data;
using ERechnung.Output;
using ERechnung.Output.Layout;
using ERechnung.Output.Pdf;

namespace ERechnung.Application;

/// <param name="Success">Rechnung wurde finalisiert und abgelegt.</param>
/// <param name="Issues">Gründe, warum nicht finalisiert werden konnte.</param>
public sealed record FinalizeResult(bool Success, IReadOnlyList<ValidationIssue> Issues, string? PdfPath, IReadOnlyList<string> Warnings)
{
    public static FinalizeResult Failed(IReadOnlyList<ValidationIssue> issues) => new(false, issues, null, []);
}

/// <summary>
/// Abläufe rund um eine Rechnung: Prüfen, Vorschau, Finalisieren (PDF/A-3 + XML, Ablage, Sperre), Integritätsprüfung.
/// </summary>
public sealed class InvoiceWorkflow
{
    private readonly InvoiceRepository _invoices;
    private readonly SenderRepository _senders;
    private readonly InvoiceDocumentGenerator _generator;
    private readonly TimeProvider _time;

    /// <param name="archiveRoot">Ablageordner; Struktur: &lt;Firma&gt;\&lt;Jahr&gt;\&lt;Rechnungsnr&gt;.pdf</param>
    public InvoiceWorkflow(Database db, string archiveRoot, InvoiceDocumentGenerator? generator = null, TimeProvider? time = null)
    {
        _invoices = new InvoiceRepository(db);
        _senders = new SenderRepository(db);
        _generator = generator ?? new InvoiceDocumentGenerator();
        _time = time ?? TimeProvider.System;
        ArchiveRoot = Path.GetFullPath(archiveRoot);
    }

    public string ArchiveRoot { get; }

    /// <summary>Prüft eine (auch ungespeicherte) Rechnung inkl. Eindeutigkeit der Nummer.</summary>
    public IReadOnlyList<ValidationIssue> Check(Invoice invoice)
    {
        var sender = _senders.Get(invoice.SenderId);
        if (sender is null) return [new("SenderId", "Bitte eine Absendefirma wählen.")];

        var issues = InvoiceValidator.Validate(invoice, sender).ToList();
        if (!string.IsNullOrWhiteSpace(invoice.Number) && _invoices.NumberExists(invoice.SenderId, invoice.Number))
            issues.Add(new("Number", $"Die Rechnungsnummer „{invoice.Number.Trim()}“ ist für diese Absendefirma bereits vergeben."));
        if (invoice.CorrectedInvoiceId is long originalId)
            issues.AddRange(CorrectionRules.Validate(invoice, _invoices.Get(originalId), _invoices.FinalCorrectionsOf(originalId)));
        return issues;
    }

    /// <summary>Vorschau (Wasserzeichen „ENTWURF“) – auch für den ungespeicherten Stand aus der Maske.</summary>
    public RenderResult Preview(Invoice invoice)
    {
        var sender = _senders.Get(invoice.SenderId) ?? throw new KeyNotFoundException("Absendefirma nicht gefunden.");
        var (template, layout) = LoadTemplate(invoice.SenderId);
        return _generator.Preview(invoice, sender, template, layout);
    }

    /// <summary>
    /// Finalisiert einen gespeicherten Entwurf: prüfen → PDF/A-3 mit XML erzeugen → schreibgeschützt ablegen
    /// → Hash + Snapshot der Absendefirma speichern → Rechnung sperren.
    /// </summary>
    public FinalizeResult Finalize(long invoiceId)
    {
        var invoice = _invoices.Get(invoiceId) ?? throw new KeyNotFoundException($"Rechnung {invoiceId} nicht gefunden.");
        if (invoice.Status != InvoiceStatus.Draft)
            return FinalizeResult.Failed([new("Status", "Die Rechnung ist bereits finalisiert.")]);

        var issues = Check(invoice);
        if (issues.Count > 0) return FinalizeResult.Failed(issues);

        var sender = _senders.Get(invoice.SenderId)!;
        var (template, layout) = LoadTemplate(invoice.SenderId);

        // Briefbögen aus älteren Versionen (oder direkt gespeicherte) wurden ggf. nie geprüft. Eine finalisierte
        // Rechnung ist unveränderlich – lieber hier abbrechen als ein ungültiges PDF/A ablegen.
        if (template is not null && TemplateInspector.Inspect(template) is { Accepted: false } templateCheck)
            return FinalizeResult.Failed([new("Template",
                "Der Briefbogen der Absendefirma ist für PDF/A-3 nicht geeignet (bitte unter „Absendefirmen“ einen " +
                "geeigneten hochladen oder den Briefbogen entfernen): " + string.Join(" ", templateCheck.Errors))]);

        FinalDocument doc;
        try
        {
            doc = _generator.CreateFinal(invoice, sender, template, layout);
        }
        catch (DocumentGenerationException ex)
        {
            return FinalizeResult.Failed([new("Layout", ex.Message)]);
        }

        var relative = RelativeArchivePath(sender, invoice);
        var path = Path.Combine(ArchiveRoot, relative);
        if (File.Exists(path) && _invoices.PdfPathInUse(relative))
            return FinalizeResult.Failed([new("Number", $"In der Ablage existiert bereits eine finalisierte Rechnung: {path}")]);

        WriteArchiveFile(path, doc.Pdf); // eine verwaiste Datei (Abbruch nach dem Schreiben) wird ersetzt
        try
        {
            // relativ speichern: die Ablage darf später umziehen (anderes Laufwerk/Server)
            _invoices.MarkFinalized(invoiceId, sender, relative, doc.Sha256, _time.GetLocalNow());
        }
        catch (Exception ex)
        {
            TryDelete(path);
            if (ex is DuplicateInvoiceNumberException dup)
                return FinalizeResult.Failed([new("Number", dup.Message)]);
            throw;
        }
        return new FinalizeResult(true, [], path, doc.Warnings);
    }

    /// <summary>Prüft, ob die abgelegte Datei unverändert ist (SHA-256).</summary>
    public bool VerifyArchive(long invoiceId)
    {
        var invoice = _invoices.Get(invoiceId) ?? throw new KeyNotFoundException($"Rechnung {invoiceId} nicht gefunden.");
        var path = ResolveArchivePath(invoice);
        if (path is null || invoice.PdfSha256 is null || !File.Exists(path)) return false;
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        return hash == invoice.PdfSha256;
    }

    /// <summary>Absoluter Pfad der abgelegten PDF einer finalisierten Rechnung (bezogen auf die aktuelle Ablage).</summary>
    public string? ResolveArchivePath(Invoice invoice) =>
        invoice.PdfPath is null ? null : Path.Combine(ArchiveRoot, invoice.PdfPath);

    public string ArchivePath(SenderCompany sender, Invoice invoice) => Path.Combine(ArchiveRoot, RelativeArchivePath(sender, invoice));

    /// <summary>Pfad relativ zur Ablage: Firma\Jahr\Rechnungsnr.pdf</summary>
    public static string RelativeArchivePath(SenderCompany sender, Invoice invoice)
    {
        var company = SafeName(string.IsNullOrWhiteSpace(sender.ShortName) ? sender.Address.Name : sender.ShortName);
        var number = SafeName(invoice.Number ?? throw new InvalidOperationException("Rechnungsnummer fehlt."));
        return Path.Combine(company, invoice.InvoiceDate.Year.ToString(), number + ".pdf");
    }

    /// <summary>Vorschau mit bereits geladenen Stammdaten (spart Datenbankzugriffe, z. B. auf Netzlaufwerken).</summary>
    public RenderResult Preview(Invoice invoice, SenderCompany sender, byte[]? template, LayoutConfig layout, bool watermark = true) =>
        _generator.Preview(invoice, sender, template, layout, watermark);

    /// <summary>
    /// Prüft einen Briefbogen vor dem Speichern: bekannte PDF/A-Hindernisse (<see cref="TemplateInspector"/>) und
    /// eine Probe-Erzeugung des fertigen PDF/A-3 mit der Beispielrechnung. Eine vollständige PDF/A-Validierung
    /// (veraPDF) findet im Programm nicht statt.
    /// </summary>
    public TemplateCheckResult CheckTemplate(byte[] pdf, SenderCompany sender, LayoutConfig layout)
    {
        var result = TemplateInspector.Inspect(pdf);
        if (!result.Accepted || Probe(pdf, sender, layout) is not { } error) return result;

        // Liegt es am Briefbogen? Gegenprobe ohne Briefbogen – sonst sind z. B. die Stammdaten die Ursache.
        return Probe(null, sender, layout) is null
            ? result with { Errors = [$"Mit diesem Briefbogen kann keine Rechnung erzeugt werden ({error.Message})."] }
            : result with { Notes = [.. result.Notes, $"Die Probe-Rechnung war nicht möglich – bitte die Stammdaten der Absendefirma prüfen ({error.Message})."] };
    }

    /// <summary>Erzeugt die Beispielrechnung als PDF/A-3; liefert den Fehler oder <c>null</c>. Überlauf zählt nicht (Layout-Thema).</summary>
    private Exception? Probe(byte[]? template, SenderCompany sender, LayoutConfig layout)
    {
        try
        {
            _generator.CreateFinal(LayoutSample.WorstCase(sender.Id, DateOnly.FromDateTime(_time.GetLocalNow().Date)), sender, template, layout);
            return null;
        }
        catch (DocumentGenerationException) { return null; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return ex; }
    }

    /// <summary>Speichert den Briefbogen nur, wenn die Prüfung keine Fehler ergibt.</summary>
    public TemplateCheckResult SaveTemplate(long senderId, string fileName, byte[] pdf)
    {
        var sender = _senders.Get(senderId) ?? throw new KeyNotFoundException("Absendefirma nicht gefunden.");
        var result = CheckTemplate(pdf, sender, LayoutConfig.FromJson(_senders.GetLayout(senderId)));
        if (result.Accepted) _senders.SetTemplate(senderId, fileName, pdf);
        return result;
    }

    /// <summary>Speichert das Layout einer Absendefirma (vorher <see cref="LayoutConfig.Validate"/> prüfen).</summary>
    public void SaveLayout(long senderId, LayoutConfig layout)
    {
        var problems = layout.Validate();
        if (problems.Count > 0) throw new ArgumentException(string.Join(Environment.NewLine, problems), nameof(layout));
        _senders.SetLayout(senderId, layout.ToJson());
    }

    /// <summary>Zuletzt erstellte Rechnung (beliebiger Status) einer Absendefirma – für die Layout-Vorschau.</summary>
    public Invoice? LatestInvoice(long senderId) =>
        _invoices.List(senderId: senderId, limit: 1) is [var latest] ? _invoices.Get(latest.Id) : null;

    /// <summary>Briefbogen (falls hinterlegt) und Layout einer Absendefirma (Standardlayout, falls keins gespeichert).</summary>
    public (byte[]? Template, LayoutConfig Layout) LoadTemplate(long senderId) =>
        (_senders.GetTemplate(senderId)?.Pdf, LayoutConfig.FromJson(_senders.GetLayout(senderId)));

    private static void WriteArchiveFile(string path, byte[] pdf)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, pdf);
        if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
        File.Move(temp, path, overwrite: true);
        File.SetAttributes(path, FileAttributes.ReadOnly);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
        return cleaned.Length == 0 ? "_" : cleaned;
    }
}
