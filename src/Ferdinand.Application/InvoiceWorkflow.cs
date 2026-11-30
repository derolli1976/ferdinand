using System.Security.Cryptography;
using Ferdinand.Core.Model;
using Ferdinand.Core.Validation;
using Ferdinand.Data;
using Ferdinand.Output;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Pdf;

namespace Ferdinand.Application;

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
        : this(new InvoiceRepository(db), new SenderRepository(db), archiveRoot, generator, time)
    {
    }

    /// <summary>Mit vorhandenen Repositories (z. B. denselben Instanzen wie der Aufrufer).</summary>
    /// <param name="archiveRoot">Ablageordner; Struktur: &lt;Firma&gt;\&lt;Jahr&gt;\&lt;Rechnungsnr&gt;.pdf</param>
    public InvoiceWorkflow(InvoiceRepository invoices, SenderRepository senders, string archiveRoot,
        InvoiceDocumentGenerator? generator = null, TimeProvider? time = null)
    {
        _invoices = invoices;
        _senders = senders;
        _generator = generator ?? new InvoiceDocumentGenerator();
        _time = time ?? TimeProvider.System;
        // leer erlaubt: bei SQL Server mit „nur Datenbank“ wird keine Ablage gebraucht
        ArchiveRoot = string.IsNullOrWhiteSpace(archiveRoot) ? "" : Path.GetFullPath(archiveRoot);
        StorageMode = () => invoices.SupportsPdfStorage ? PdfStorageMode.DatabaseAndFile : PdfStorageMode.File;
    }

    /// <summary>Ablageordner; leer, wenn keiner eingestellt ist.</summary>
    public string ArchiveRoot { get; }

    /// <summary>
    /// PDF-Ablage beim Finalisieren (<see cref="PdfStorage.Mode"/>); Standard: Datenbank und Datei, wenn die Datenbank
    /// PDFs speichern kann, sonst nur Datei.
    /// </summary>
    public Func<PdfStorageMode> StorageMode { get; init; }

    /// <summary>Wirksame PDF-Ablage: ohne PDF-Speicher in der Datenbank immer Datei.</summary>
    private PdfStorageMode EffectiveMode() => _invoices.SupportsPdfStorage ? StorageMode() : PdfStorageMode.File;

    /// <summary>Prüft eine (auch ungespeicherte) Rechnung inkl. Eindeutigkeit der Nummer.</summary>
    public IReadOnlyList<ValidationIssue> Check(Invoice invoice)
    {
        var sender = _senders.Get(invoice.SenderId);
        if (sender is null) return [SenderMissing];
        return Check(invoice, sender, OriginalOf(invoice));
    }

    private static readonly ValidationIssue SenderMissing = new("SenderId", "Bitte eine Absendefirma wählen.");

    /// <summary>Ursprungsrechnung, auf die sich die Rechnung bezieht (<c>null</c> ohne Bezug oder wenn nicht gefunden).</summary>
    private Invoice? OriginalOf(Invoice invoice) => invoice.CorrectedInvoiceId is long originalId ? _invoices.Get(originalId) : null;

    /// <summary><see cref="Check(Invoice)"/> mit bereits geladener Absendefirma und Ursprungsrechnung.</summary>
    private List<ValidationIssue> Check(Invoice invoice, SenderCompany sender, Invoice? original)
    {
        var issues = InvoiceValidator.Validate(invoice, sender, DateOnly.FromDateTime(_time.GetLocalNow().DateTime)).ToList();
        if (NumberIssue(sender, invoice) is { } numberIssue) issues.Add(numberIssue);
        if (invoice.CorrectedInvoiceId is long originalId)
            issues.AddRange(CorrectionRules.Validate(invoice, original, _invoices.FinalCorrectionsOf(originalId)));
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
    /// <param name="expectedFingerprint">
    /// Stand, den die Maske zuletzt gespeichert hat (<see cref="InvoiceRepository.Fingerprint"/>). Weicht der gelesene
    /// Entwurf ab (inzwischen in einer anderen Sitzung geändert), wird nicht finalisiert. <c>null</c> = ohne Vergleich.
    /// </param>
    public FinalizeResult Finalize(long invoiceId, string? expectedFingerprint = null)
    {
        var invoice = _invoices.Get(invoiceId) ?? throw new KeyNotFoundException($"Rechnung {invoiceId} nicht gefunden.");
        var isOffer = invoice.DocumentType == DocumentType.Offer;
        if (invoice.Status != InvoiceStatus.Draft)
            return FinalizeResult.Failed([new("Status", isOffer ? "Das Angebot ist bereits erstellt." : "Die Rechnung ist bereits finalisiert.")]);
        if (expectedFingerprint is not null && InvoiceRepository.Fingerprint(invoice) != expectedFingerprint)
            return FinalizeResult.Failed([new("Status",
                "Der Entwurf wurde inzwischen in einer anderen Sitzung geändert. Bitte prüfen und erneut finalisieren.")]);
        // Der Bezug auf dem PDF und im XML nennt die Nummer des Angebots – die steht erst fest, wenn es erstellt ist
        if (invoice.OfferId is not null && invoice.Offer is null)
            return FinalizeResult.Failed([new("Offer",
                "Das Angebot, aus dem diese Rechnung stammt, ist noch ein Entwurf. Bitte zuerst das Angebot erstellen.")]);

        var sender = _senders.Get(invoice.SenderId);
        if (sender is null) return FinalizeResult.Failed([SenderMissing]);
        if (RequiresReview(sender, invoice) && !InvoiceRepository.IsApproved(invoice))
            return FinalizeResult.Failed([new("Review", InvoiceRepository.NotApprovedMessage)]);
        var original = OriginalOf(invoice);

        // Hinweise (IssueSeverity.Warning) blockieren nicht – sie stehen im Ergebnis bei den Warnungen
        var issues = Check(invoice, sender, original);
        if (issues.Any(i => i.IsError)) return FinalizeResult.Failed(issues.Where(i => i.IsError).ToList());
        var checkWarnings = issues.Where(i => i.IsWarning).Select(i => i.Message).ToList();

        if (CreateDocument(invoice, sender, original, out var doc) is { } renderFailure) return renderFailure;

        // Der relative Pfad wird immer gespeichert (auch „nur Datenbank“): Dateinamen bleiben eindeutig reserviert, und
        // eine spätere Datei (Wechsel der PDF-Ablage, Wiederherstellen) landet an der richtigen Stelle.
        var mode = EffectiveMode();
        var relative = RelativeArchivePath(sender, invoice);
        string? path = null;
        var written = false;
        if (mode == PdfStorageMode.DatabaseOnly)
        {
            if (ArchiveNameConflict(sender, invoice) is { } conflict) return FinalizeResult.Failed([conflict]);
        }
        else
        {
            if (ArchiveRoot.Length == 0) return FinalizeResult.Failed([NoArchive]);
            path = Path.Combine(ArchiveRoot, relative);
            if (Archive(sender, invoice, path, doc, out written) is { } archiveFailure) return archiveFailure;
        }

        if (Lock(invoice, sender, relative, path, doc, written, mode == PdfStorageMode.File ? null : doc.Pdf) is { } lockFailure)
            return lockFailure;
        return new FinalizeResult(true, [], path, [.. checkWarnings, .. doc.Warnings]);
    }

    /// <summary>Muss die Rechnung vor dem Finalisieren freigegeben werden? (Einstellung der Absendefirma, nur Rechnungen)</summary>
    public static bool RequiresReview(SenderCompany sender, Invoice invoice) =>
        sender.RequireReview && invoice.DocumentType == DocumentType.Invoice;

    private static readonly ValidationIssue NoArchive = new("Archive",
        "Es ist keine Ablage für die Rechnungsdateien eingestellt. Bitte unter „Datei → Datenbank und Speicherorte“ eine " +
        "Ablage angeben (oder bei SQL Server die PDF-Ablage „nur Datenbank“ wählen).");

    /// <summary>
    /// Finalisieren, Schritt „Rendern“: prüft den Briefbogen und erzeugt das PDF/A-3 mit XML. Liefert bei einem Fehler
    /// das Ergebnis (es wurde noch nichts abgelegt), sonst <c>null</c>.
    /// </summary>
    private FinalizeResult? CreateDocument(Invoice invoice, SenderCompany sender, Invoice? original, out FinalDocument doc)
    {
        doc = null!;
        var (template, layout) = LoadTemplate(invoice.SenderId, out var layoutProblem);
        // Mit dem Standardlayout statt dem der Firma darf keine unveränderliche Rechnung entstehen
        if (layoutProblem is not null) return FinalizeResult.Failed([new("Layout", LayoutUnusable(layoutProblem))]);

        // Briefbögen aus älteren Versionen (oder direkt gespeicherte) wurden ggf. nie geprüft. Eine finalisierte
        // Rechnung ist unveränderlich – lieber hier abbrechen als ein ungültiges PDF/A ablegen.
        if (template is not null && TemplateInspector.Inspect(template) is { Accepted: false } templateCheck)
            return FinalizeResult.Failed([new("Template",
                "Der Briefbogen der Absendefirma ist für PDF/A-3 nicht geeignet (bitte unter „Absendefirmen“ einen " +
                "geeigneten hochladen oder den Briefbogen entfernen): " + string.Join(" ", templateCheck.Errors))]);

        // Bezug einer Korrektur (BT-25/26) immer aus der Ursprungsrechnung, nicht aus dem Entwurf
        var render = invoice;
        if (invoice.Kind == InvoiceKind.Correction && original is not null)
            render = invoice with { CorrectedInvoiceNumber = original.Number, CorrectedInvoiceDate = original.InvoiceDate };

        try
        {
            doc = _generator.CreateFinal(render, sender, template, layout);
            return null;
        }
        catch (DocumentGenerationException ex)
        {
            return FinalizeResult.Failed([new("Layout", ex.Message)]);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // z. B. Ausnahme der ZUGFeRD-Bibliothek oder beim PDF/A-Erzeugen – es wurde noch nichts abgelegt
            return FinalizeResult.Failed([new("Document",
                $"{(invoice.DocumentType == DocumentType.Offer ? "Das Angebot" : "Die Rechnung")} konnte nicht erzeugt werden ({ex.Message}). Bitte die Eingaben und die Stammdaten der Absendefirma prüfen.")]);
        }
    }

    /// <summary>
    /// Finalisieren, Schritt „Ablegen“: schreibt die PDF schreibgeschützt nach <paramref name="path"/>.
    /// <paramref name="written"/>: in diesem Lauf geschrieben (nicht eine identische vorhandene Datei weiterverwendet).
    /// </summary>
    private FinalizeResult? Archive(SenderCompany sender, Invoice invoice, string path, FinalDocument doc, out bool written)
    {
        written = false;
        // erneut prüfen: Seit Check kann eine andere Sitzung finalisiert haben
        if (ArchiveNameConflict(sender, invoice) is { } conflict)
            return FinalizeResult.Failed([conflict]);
        try
        {
            BeforeArchiveWrite?.Invoke();
            written = WriteArchiveFile(path, doc);
            return null;
        }
        catch (ArchiveFileException ex)
        {
            // Hat eine andere Sitzung den Dateinamen eben erst finalisiert (Wettlauf zwischen Prüfung und Schreiben),
            // ist das die verständlichere Meldung als „in der Datenbank nicht bekannt“
            return FinalizeResult.Failed([NumberIssue(sender, invoice) ?? new(ex.Field, ex.Message)]);
        }
    }

    /// <summary>Nur für Tests: läuft unmittelbar vor dem Schreiben der Ablagedatei (Wettlauf mit einer anderen Sitzung).</summary>
    internal Action? BeforeArchiveWrite { get; init; }

    /// <summary>
    /// Finalisieren, Schritt „Sperren“: speichert Ablagepfad (relativ), Hash und Snapshot der Absendefirma und sperrt die
    /// Rechnung – nur, wenn der Entwurf noch dem geprüften Stand entspricht. Schlägt das fehl, wird eine in diesem Lauf
    /// geschriebene Datei wieder entfernt.
    /// </summary>
    private FinalizeResult? Lock(Invoice invoice, SenderCompany sender, string relative, string? path, FinalDocument doc, bool written,
        byte[]? pdfForDatabase)
    {
        try
        {
            // relativ speichern: die Ablage darf später umziehen (anderes Laufwerk/Server); das PDF in derselben Transaktion
            _invoices.MarkFinalized(invoice.Id, sender, relative, doc.Sha256, _time.GetLocalNow(), InvoiceRepository.Fingerprint(invoice),
                                    pdfForDatabase, requireApproval: RequiresReview(sender, invoice));
            return null;
        }
        catch (Exception ex) when (ex is DuplicateInvoiceNumberException or DuplicatePdfPathException or FinalizeConflictException)
        {
            // Transaktion wurde nicht festgeschrieben
            if (written && path is not null) TryDelete(path);
            return FinalizeResult.Failed([new(ex is FinalizeConflictException ? "Status" : "Number", ex.Message)]);
        }
        catch (Exception)
        {
            // Unklar, ob das Commit noch erfolgt ist (z. B. Netzwerkabbruch): Datei nur löschen, wenn sicher noch Entwurf
            if (written && path is not null && StillDraft(invoice.Id)) TryDelete(path);
            throw;
        }
    }

    /// <summary>
    /// Rechnungsnummer schon vergeben (je Absendefirma) oder ergibt sie denselben Ablagepfad wie eine andere
    /// finalisierte Rechnung? Für die Prüfung vor dem Finalisieren und live in der Maske (Datenbankabfragen).
    /// </summary>
    public ValidationIssue? NumberIssue(SenderCompany sender, Invoice invoice)
    {
        if (string.IsNullOrWhiteSpace(invoice.Number)) return null;
        if (_invoices.NumberExists(invoice.SenderId, invoice.Number, invoice.DocumentType))
            return new("Number", $"Die {CorrectionTexts.NumberName(invoice.DocumentType)} „{invoice.Number.Trim()}“ ist für diese Absendefirma bereits vergeben.");
        return ArchiveNameConflict(sender, invoice);
    }

    /// <summary>
    /// Ablagepfad schon von einer anderen finalisierten Rechnung belegt? Verschiedene Nummern können nach
    /// <see cref="ArchiveNames.SafeName"/> denselben Dateinamen ergeben (z. B. „A/1“ und „A_1“, auch „a-1“ und „A-1“),
    /// ebenso gleiche Nummern zweier Absendefirmen mit demselben Ablageordner.
    /// </summary>
    private ValidationIssue? ArchiveNameConflict(SenderCompany sender, Invoice invoice)
    {
        var relative = RelativeArchivePath(sender, invoice);
        if (_invoices.PdfPathOwner(relative, invoice.Id) is not { } other) return null;
        var number = invoice.Number!.Trim();
        var path = Path.Combine(ArchiveRoot, relative);
        // Der Ablagepfad enthält die Belegart (Angebote im eigenen Ordner): der andere Beleg ist von derselben Art
        var offer = invoice.DocumentType == DocumentType.Offer;
        var numberName = CorrectionTexts.NumberName(invoice.DocumentType);
        return new("Number", string.Equals(other, number, StringComparison.Ordinal)
            ? $"In der Ablage existiert bereits {(offer ? "ein erstelltes Angebot" : "eine finalisierte Rechnung")} „{other}“ unter diesem Dateinamen " +
              $"(andere Absendefirma mit demselben Ablageordner): {path}"
            : $"Die {numberName} „{number}“ ergibt denselben Dateinamen wie {(offer ? "Angebot" : "Rechnung")} „{other}“ in der Ablage ({path}). " +
              $"Bitte eine andere {numberName} wählen.");
    }

    private bool StillDraft(long invoiceId)
    {
        try { return _invoices.Get(invoiceId)?.Status == InvoiceStatus.Draft; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; } // im Zweifel Datei behalten
    }

    /// <summary>
    /// Prüft, ob das maßgebliche PDF unverändert ist (SHA-256): das PDF in der Datenbank, sonst die abgelegte Datei.
    /// </summary>
    public bool VerifyArchive(long invoiceId) => CheckArchive(invoiceId).IsIntact;

    /// <summary>Zustand von PDF in der Datenbank und Datei in der Ablage einer finalisierten Rechnung.</summary>
    public ArchiveCheck CheckArchive(long invoiceId) => Inspect(GetInvoice(invoiceId)).Check;

    /// <summary>
    /// Inhalt des maßgeblichen, unveränderten PDFs zum Öffnen, Drucken oder Versenden: aus der Datenbank, sonst (z. B.
    /// SQLite oder vor dem Speichern in der Datenbank finalisiert) aus der Ablage. <c>null</c>, wenn es fehlt oder
    /// verändert wurde – <see cref="ArchiveCheck.Problem"/> nennt den Grund.
    /// </summary>
    public (byte[]? Pdf, ArchiveCheck Check) LoadPdf(long invoiceId)
    {
        var (check, database, file) = Inspect(GetInvoice(invoiceId));
        return (check.Database == PdfCopyState.Ok ? database
              : check.Database == PdfCopyState.NotStored && check.File == PdfCopyState.Ok ? file
              : null, check);
    }

    /// <summary>
    /// Schreibt die Datei in der Ablage neu aus dem PDF der Datenbank (nichts wird neu erzeugt), wenn sie fehlt oder
    /// verändert wurde. Eine veränderte Datei wird vorher als „…abweichend-&lt;Zeitpunkt&gt;.pdf“ beiseitegelegt.
    /// Liefert den Pfad der wiederhergestellten Datei.
    /// </summary>
    /// <exception cref="InvalidOperationException">Wiederherstellen nicht möglich (siehe Meldung).</exception>
    public string RestoreFile(long invoiceId)
    {
        var (check, database, _) = Inspect(GetInvoice(invoiceId));
        if (check.Database != PdfCopyState.Ok || database is null)
            throw new InvalidOperationException("Die Datei kann nicht wiederhergestellt werden: In der Datenbank liegt kein unverändertes PDF dieser Rechnung.");
        if (check.FilePath is null)
            throw new InvalidOperationException("Die Datei kann nicht wiederhergestellt werden: Es ist keine Ablage eingestellt oder der gespeicherte Ablagepfad ist ungültig.");
        var path = check.FilePath;
        if (check.File == PdfCopyState.Ok) return path;
        if (File.Exists(path))
        {
            var aside = Path.Combine(Path.GetDirectoryName(path)!,
                $"{Path.GetFileNameWithoutExtension(path)}.abweichend-{_time.GetLocalNow():yyyyMMdd-HHmmss}.pdf");
            try
            {
                File.Move(path, aside); // auch schreibgeschützte Dateien lassen sich umbenennen
            }
            catch (UnauthorizedAccessException ex)
            {
                // empfohlene NTFS-Rechte der Ablage: nur Erstellen/Lesen – Umbenennen braucht Löschrecht
                throw new InvalidOperationException(
                    $"Die veränderte Datei kann nicht beiseitegelegt werden (keine Berechtigung zum Umbenennen in der Ablage): {path}. " +
                    "Bitte einen Administrator die Datei umbenennen oder entfernen lassen und danach erneut prüfen.", ex);
            }
        }
        try
        {
            WriteArchiveFile(path, database, HashOf(database));
        }
        catch (ArchiveFileException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
        _invoices.RecordFileRestored(invoiceId, path);
        return path;
    }

    private Invoice GetInvoice(long invoiceId) =>
        _invoices.Get(invoiceId) ?? throw new KeyNotFoundException($"Rechnung {invoiceId} nicht gefunden.");

    private (ArchiveCheck Check, byte[]? Database, byte[]? File) Inspect(Invoice invoice)
    {
        var expected = invoice.PdfSha256;
        var database = _invoices.GetPdf(invoice.Id);
        var databaseState = database is null ? PdfCopyState.NotStored
            : expected is not null && HashOf(database) == expected ? PdfCopyState.Ok : PdfCopyState.Modified;

        byte[]? file = null;
        var path = ResolveArchivePath(invoice);
        PdfCopyState fileState;
        if (string.IsNullOrWhiteSpace(invoice.PdfPath) || ArchiveRoot.Length == 0) fileState = PdfCopyState.NotStored;
        else if (path is null) fileState = PdfCopyState.InvalidPath;
        else if (!File.Exists(path))
            // „nur Datenbank“: eine fehlende Datei ist planmäßig
            fileState = databaseState != PdfCopyState.NotStored && EffectiveMode() == PdfStorageMode.DatabaseOnly
                ? PdfCopyState.NotStored : PdfCopyState.Missing;
        else
        {
            file = File.ReadAllBytes(path);
            fileState = expected is not null && HashOf(file) == expected ? PdfCopyState.Ok : PdfCopyState.Modified;
        }
        return (new ArchiveCheck(databaseState, fileState, path), database, file);
    }

    /// <summary>
    /// Absoluter Pfad der abgelegten PDF einer finalisierten Rechnung (bezogen auf die aktuelle Ablage).
    /// <c>null</c>, wenn der gespeicherte Pfad absolut ist, aus der Ablage herausführt (<c>..</c>) oder keine PDF ist –
    /// der Pfad wird z. B. per Shell geöffnet und darf daher nur auf eine PDF in der Ablage zeigen.
    /// </summary>
    public string? ResolveArchivePath(Invoice invoice)
    {
        if (ArchiveRoot.Length == 0 || string.IsNullOrWhiteSpace(invoice.PdfPath) || Path.IsPathRooted(invoice.PdfPath)) return null;
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(ArchiveRoot, invoice.PdfPath));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
        var root = Path.TrimEndingDirectorySeparator(ArchiveRoot) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
            ? full
            : null;
    }

    /// <summary>
    /// Pfad relativ zur Ablage: Firma\Jahr\Rechnungsnr.pdf, Angebote unter Firma\Angebote\Jahr\Angebotsnr.pdf (eigener
    /// Nummernkreis – gleiche Nummern beider Belegarten dürfen sich nicht überschreiben).
    /// </summary>
    public static string RelativeArchivePath(SenderCompany sender, Invoice invoice)
    {
        var company = ArchiveNames.SenderFolder(sender);
        var number = ArchiveNames.SafeName(invoice.Number
            ?? throw new InvalidOperationException($"{CorrectionTexts.NumberName(invoice.DocumentType)} fehlt."));
        var year = invoice.InvoiceDate.Year.ToString();
        return invoice.DocumentType == DocumentType.Offer
            ? Path.Combine(company, OfferFolder, year, number + ".pdf")
            : Path.Combine(company, year, number + ".pdf");
    }

    /// <summary>Unterordner der Angebote je Absendefirma in der Ablage.</summary>
    public const string OfferFolder = "Angebote";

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

    /// <summary>
    /// Erzeugt die Beispielrechnung als PDF/A-3; liefert den Fehler oder <c>null</c>. Überlauf und Überlappung zählen
    /// nicht (Layout-Thema): Dann wird mit dem Standardlayout erneut geprobt, damit die PDF/A-Erzeugung mit diesem
    /// Briefbogen trotzdem geprüft ist.
    /// </summary>
    private Exception? Probe(byte[]? template, SenderCompany sender, LayoutConfig layout)
    {
        var sample = LayoutSample.WorstCase(sender.Id, DateOnly.FromDateTime(_time.GetLocalNow().Date));
        try
        {
            try
            {
                _generator.CreateFinal(sample, sender, template, layout);
            }
            catch (DocumentGenerationException)
            {
                _generator.CreateFinal(sample, sender, template, LayoutConfig.Default);
            }
            return null;
        }
        catch (DocumentGenerationException) { return null; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return ex; }
    }

    /// <summary>Speichert den Briefbogen nur, wenn die Prüfung keine Fehler ergibt (ohne Konfliktprüfung).</summary>
    public TemplateCheckResult SaveTemplate(long senderId, string fileName, byte[] pdf) =>
        SaveTemplate(senderId, fileName, pdf, null, out _);

    /// <summary>
    /// Speichert den Briefbogen nur, wenn die Prüfung keine Fehler ergibt. Mit <paramref name="expectedRowVersion"/>
    /// nur, wenn die Firma seit dem Laden unverändert ist (<see cref="SenderRepository.SetTemplate"/>).
    /// </summary>
    /// <param name="rowVersion">Neuer Bearbeitungsstand der Firma, wenn gespeichert wurde; sonst <c>null</c>.</param>
    /// <exception cref="ConcurrencyConflictException">Die Firma wurde inzwischen geändert; nichts gespeichert.</exception>
    /// <exception cref="RecordDeletedException">Die Firma existiert nicht (mehr).</exception>
    public TemplateCheckResult SaveTemplate(long senderId, string fileName, byte[] pdf, string? expectedRowVersion, out string? rowVersion)
    {
        var sender = _senders.Get(senderId)
                     ?? throw new RecordDeletedException("Die Absendefirma existiert nicht mehr (z. B. in einer anderen Sitzung gelöscht).");
        var result = CheckTemplate(pdf, sender, LayoutConfig.FromJson(_senders.GetLayout(senderId)));
        rowVersion = result.Accepted ? _senders.SetTemplate(senderId, fileName, pdf, expectedRowVersion) : null;
        return result;
    }

    /// <summary>
    /// Speichert das Layout einer Absendefirma (vorher <see cref="LayoutConfig.Validate"/> prüfen). Mit
    /// <paramref name="expectedRowVersion"/> nur, wenn die Firma seit dem Laden unverändert ist.
    /// </summary>
    /// <returns>Neuer Bearbeitungsstand der Firma.</returns>
    /// <exception cref="ConcurrencyConflictException">Die Firma wurde inzwischen geändert; nichts gespeichert.</exception>
    /// <exception cref="RecordDeletedException">Die Firma existiert nicht (mehr).</exception>
    public string SaveLayout(long senderId, LayoutConfig layout, string? expectedRowVersion = null)
    {
        var problems = layout.Validate();
        if (problems.Count > 0) throw new ArgumentException(string.Join(Environment.NewLine, problems), nameof(layout));
        return _senders.SetLayout(senderId, layout.ToJson(), expectedRowVersion, LayoutConfig.Normalize);
    }

    /// <summary>Zuletzt erstellte Rechnung (beliebiger Status) einer Absendefirma – für die Layout-Vorschau.</summary>
    public Invoice? LatestInvoice(long senderId) =>
        _invoices.List(senderId: senderId, limit: 1) is [var latest] ? _invoices.Get(latest.Id) : null;

    /// <summary>Briefbogen (falls hinterlegt) und Layout einer Absendefirma (Standardlayout, falls keins gespeichert).</summary>
    public (byte[]? Template, LayoutConfig Layout) LoadTemplate(long senderId) => LoadTemplate(senderId, out _);

    /// <summary>
    /// Wie <see cref="LoadTemplate(long)"/>; <paramref name="layoutProblem"/> nennt den Grund, wenn das gespeicherte
    /// Layout nicht verwendbar ist und deshalb das Standardlayout geliefert wird (<see cref="LayoutConfig.FromJson(string?, out string?)"/>).
    /// </summary>
    public (byte[]? Template, LayoutConfig Layout) LoadTemplate(long senderId, out string? layoutProblem) =>
        (_senders.GetTemplate(senderId)?.Pdf, LayoutConfig.FromJson(_senders.GetLayout(senderId), out layoutProblem));

    /// <summary>Meldung zu einem nicht verwendbaren gespeicherten Layout (verhindert das Finalisieren).</summary>
    public static string LayoutUnusable(string problem) =>
        $"Das gespeicherte Layout der Absendefirma kann nicht verwendet werden: {problem} Bitte unter „Absendefirmen“ mit " +
        "„Layout bearbeiten…“ öffnen und neu speichern. Wurde es mit einer neueren Programmversion gespeichert, bitte " +
        "FERDInAND aktualisieren.";

    /// <summary>Die Ablage-Datei kann nicht (sicher) geschrieben werden; wird als Prüfmeldung zurückgegeben.</summary>
    private sealed class ArchiveFileException(string field, string message) : IOException(message)
    {
        public string Field { get; } = field;
    }

    /// <summary>
    /// Legt die PDF schreibgeschützt ab, ohne je eine vorhandene Datei zu überschreiben. <c>true</c>, wenn die Datei in
    /// diesem Lauf geschrieben wurde; <c>false</c>, wenn eine identische Datei (Rest eines abgebrochenen Laufs)
    /// weiterverwendet wird.
    /// </summary>
    private static bool WriteArchiveFile(string path, FinalDocument doc) => WriteArchiveFile(path, doc.Pdf, doc.Sha256);

    private static bool WriteArchiveFile(string path, byte[] pdf, string sha256)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) return ReuseExisting(path, sha256);

        // Eigene, eindeutige Zwischendatei je Schreibvorgang: Zwei Sitzungen, die gleichzeitig auf denselben Zielpfad
        // finalisieren, kommen sich so nie in die Quere. Fremde Zwischendateien werden nie angefasst; Reste nach einem
        // Absturz bleiben liegen (harmlos, nie als Rechnung verwendet).
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(pdf);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: false);
        }
        catch (IOException) when (File.Exists(path))
        {
            TryDelete(temp);
            return ReuseExisting(path, sha256); // gleichzeitig entstanden
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
        File.SetAttributes(path, FileAttributes.ReadOnly);

        // Nachweis, dass die abgelegte Datei dem gespeicherten Hash entspricht (z. B. Abbruch auf dem Netzlaufwerk)
        if (HashOf(path) != sha256)
        {
            TryDelete(path);
            throw new ArchiveFileException("Archive",
                $"Die abgelegte Datei stimmt nicht mit dem erzeugten Dokument überein (Schreibfehler in der Ablage?): {path}. Bitte erneut finalisieren.");
        }
        return true;
    }

    private static bool ReuseExisting(string path, string sha256)
    {
        if (HashOf(path) == sha256)
        {
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            return false;
        }
        throw new ArchiveFileException("Number",
            $"In der Ablage liegt bereits eine Datei mit diesem Namen, die in der Datenbank nicht bekannt ist: {path}. " +
            "Das kann z. B. nach dem Zurückspielen einer älteren Datenbank passieren. Die Datei wird nicht überschrieben – " +
            "bitte manuell prüfen (ggf. eine andere Rechnungsnummer verwenden). Stammt die Datei von einem abgebrochenen " +
            "Finalisieren genau dieser Rechnung (sie ist noch Entwurf), darf ein Administrator die Datei löschen; danach " +
            "erneut finalisieren.");
    }

    private static string HashOf(string path) => HashOf(File.ReadAllBytes(path));

    private static string HashOf(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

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
}

/// <summary>Zustand einer Kopie des Rechnungs-PDFs (in der Datenbank bzw. als Datei in der Ablage).</summary>
public enum PdfCopyState
{
    /// <summary>Diese Kopie gibt es planmäßig nicht (z. B. SQLite: kein PDF in der Datenbank; „nur Datenbank“: keine Datei).</summary>
    NotStored,
    /// <summary>Vorhanden und unverändert (SHA-256 stimmt).</summary>
    Ok,
    /// <summary>Vorhanden, aber verändert.</summary>
    Modified,
    /// <summary>Die Datei fehlt in der Ablage.</summary>
    Missing,
    /// <summary>Der gespeicherte Ablagepfad ist ungültig (absolut, außerhalb der Ablage, keine PDF).</summary>
    InvalidPath,
}

/// <summary>Ergebnis von <see cref="InvoiceWorkflow.CheckArchive"/>: PDF in der Datenbank und Datei in der Ablage.</summary>
/// <param name="FilePath">Absoluter Pfad der Datei; <c>null</c> ohne Ablage oder bei ungültigem Pfad.</param>
public sealed record ArchiveCheck(PdfCopyState Database, PdfCopyState File, string? FilePath)
{
    /// <summary>Das maßgebliche PDF ist unverändert: das in der Datenbank, sonst die Datei.</summary>
    public bool IsIntact => Database == PdfCopyState.Ok || (Database == PdfCopyState.NotStored && File == PdfCopyState.Ok);

    /// <summary>Die Datei lässt sich aus der Datenbank wiederherstellen (fehlt oder wurde verändert).</summary>
    public bool CanRestoreFile => Database == PdfCopyState.Ok && FilePath is not null && File is PdfCopyState.Missing or PdfCopyState.Modified;

    /// <summary>Beschreibung des Zustands für Meldungen (ein Satz je vorhandener oder erwarteter Kopie).</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (Database != PdfCopyState.NotStored)
            parts.Add(Database == PdfCopyState.Ok
                ? "Das PDF in der Datenbank ist unverändert (SHA-256 stimmt überein)."
                : "Das PDF in der Datenbank wurde verändert!");
        parts.Add(File switch
        {
            PdfCopyState.Ok => $"Die Datei in der Ablage ist unverändert:\n{FilePath}",
            PdfCopyState.Modified => $"Die Datei in der Ablage wurde verändert!\n{FilePath}",
            PdfCopyState.Missing => $"Die Datei in der Ablage fehlt:\n{FilePath}",
            PdfCopyState.InvalidPath => "Der gespeicherte Ablagepfad ist ungültig (liegt nicht in der Ablage oder ist keine PDF-Datei).",
            _ => Database == PdfCopyState.NotStored ? "Es ist weder ein PDF in der Datenbank noch eine Datei in der Ablage vorhanden."
                : "Eine Datei in der Ablage ist nicht vorgesehen (PDF-Ablage „nur Datenbank“ oder keine Ablage eingestellt).",
        });
        return string.Join("\n\n", parts);
    }
}
