using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.Output.Layout;
using Ferdinand.TestSupport;

namespace Ferdinand.Integration.Tests;

/// <summary>Ende-zu-Ende: Entwurf → Vorschau → Finalisieren → Ablage → Sperre → Versendet.</summary>
public sealed class WorkflowTests : IDisposable
{
    private readonly TempDirectory _temp = new("ferdinand-it");
    private readonly string _dir;
    private readonly SqliteDatabase _db;
    private readonly InvoiceRepository _invoices;
    private readonly SenderRepository _senders;
    private readonly InvoiceWorkflow _workflow;
    private readonly long _senderId;

    public WorkflowTests()
    {
        _dir = _temp.Path;
        _db = new SqliteDatabase(Path.Combine(_dir, "daten.db"));
        _db.EnsureCreated();
        _invoices = new InvoiceRepository(_db);
        _senders = new SenderRepository(_db);
        _workflow = new InvoiceWorkflow(_db, Path.Combine(_dir, "Ablage"));

        _senderId = _senders.Insert(Samples.Sender() with { Id = 0 });
        var template = File.ReadAllBytes(RepoPaths.Letterhead("etiketten"));
        _senders.SetTemplate(_senderId, "briefbogen-muster-etiketten.pdf", template);
    }

    public void Dispose() => _temp.Dispose();

    private long Draft(string? number = "RE-2026-0001", Invoice? from = null) =>
        _invoices.CreateDraft((from ?? Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice) with { SenderId = _senderId, Number = number });

    [Fact]
    public void Finalize_ArchivesValidPdf_LocksInvoice_AndAllowsSentMarker()
    {
        var id = Draft();
        var result = _workflow.Finalize(id);

        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));
        Assert.Equal(Path.Combine(_dir, "Ablage", "Etiketten", "2026", "RE-2026-0001.pdf"), result.PdfPath);
        Assert.True(File.GetAttributes(result.PdfPath!).HasFlag(FileAttributes.ReadOnly));
        Assert.True(_workflow.VerifyArchive(id));
        Assert.True(Mustang.Validate(result.PdfPath!).Passed);

        var inv = _invoices.Get(id)!;
        Assert.Equal(InvoiceStatus.Finalized, inv.Status);
        Assert.NotNull(inv.SenderSnapshot);
        Assert.Throws<InvoiceLockedException>(() => _invoices.UpdateDraft(inv with { FreeText = "x" }));
        Assert.False(_workflow.Finalize(id).Success);

        _invoices.MarkSent(id, DateTimeOffset.Now);
        Assert.Equal(InvoiceStatus.Sent, _invoices.Get(id)!.Status);
    }

    [Fact]
    public void Finalize_InvalidInvoice_ReturnsIssues_AndWritesNothing()
    {
        var id = Draft(number: null);
        var result = _workflow.Finalize(id);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Number");
        Assert.False(Directory.Exists(Path.Combine(_dir, "Ablage")));
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(id)!.Status);
    }

    [Fact]
    public void Finalize_WithStaleFingerprint_WritesNothing()
    {
        var id = Draft();
        var seen = InvoiceRepository.Fingerprint(_invoices.Get(id)!);
        _invoices.UpdateDraft(_invoices.Get(id)! with { FreeText = "andere Sitzung" }); // ändert nach dem letzten Speichern der Maske

        var result = _workflow.Finalize(id, seen);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Status" && i.Message.Contains("anderen Sitzung"));
        Assert.False(Directory.Exists(Path.Combine(_dir, "Ablage")));
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(id)!.Status);
        Assert.True(_workflow.Finalize(id, InvoiceRepository.Fingerprint(_invoices.Get(id)!)).Success);
    }

    [Fact]
    public void Finalize_DuplicateNumber_IsRejected()
    {
        Assert.True(_workflow.Finalize(Draft("RE-1")).Success);
        var second = Draft("RE-1");

        var result = _workflow.Finalize(second);
        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Number");
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(second)!.Status);
    }

    [Fact]
    public void Finalize_Overflow_IsRejected()
    {
        var longText = string.Join("\n", Enumerable.Repeat("Langer Freitext, der die Seite sprengt.", 80));
        var id = _invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, FreeText = longText });

        var result = _workflow.Finalize(id);
        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Layout");
    }

    [Fact]
    public void Finalize_ForeignArchiveFile_IsNeverOverwritten()
    {
        // z. B. nach Rücksicherung einer älteren Datenbank: Datei liegt in der Ablage, die Datenbank kennt sie nicht
        var id = Draft("RE-ORPHAN");
        var path = ArchivePath(_workflow, _senders.Get(_senderId)!, _invoices.Get(id)!);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "fremde Rechnung");

        var result = _workflow.Finalize(id);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Number" && i.Message.Contains(path) && i.Message.Contains("manuell prüfen")
                                            && i.Message.Contains("darf ein Administrator die Datei löschen"));
        Assert.Equal("fremde Rechnung", File.ReadAllText(path));
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(id)!.Status);
    }

    [Fact]
    public void Finalize_IdenticalLeftoverFile_IsReused()
    {
        // Rest eines abgebrochenen Laufs mit identischem Inhalt (fester Writer → reproduzierbarer Hash)
        var workflow = new InvoiceWorkflow(_db, Path.Combine(_dir, "Ablage"), new Ferdinand.Output.InvoiceDocumentGenerator(new FixedWriter()));
        var id = Draft("RE-REST");
        var path = ArchivePath(workflow, _senders.Get(_senderId)!, _invoices.Get(id)!);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, FixedWriter.Pdf);
        File.WriteAllText(path + ".tmp", "alte Temp-Datei");

        var result = workflow.Finalize(id);

        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));
        Assert.True(workflow.VerifyArchive(id));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void Finalize_ForeignTempFiles_AreLeftUntouched_EvenWhileOpen()
    {
        // Zwischendateien einer anderen Sitzung, die gerade auf denselben Zielpfad schreibt (geöffnet), und Reste
        // eines Absturzes: Finalisieren nutzt eine eigene Zwischendatei und fasst fremde nie an
        var id = Draft("RE-TMP");
        var path = ArchivePath(_workflow, _senders.Get(_senderId)!, _invoices.Get(id)!);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", "Rest");
        File.SetAttributes(path + ".tmp", FileAttributes.ReadOnly);
        var otherSession = path + ".0123456789abcdef0123456789abcdef.tmp";

        using (var open = new FileStream(otherSession, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var result = _workflow.Finalize(id);
            Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));
        }

        Assert.True(_workflow.VerifyArchive(id));
        Assert.Equal("Rest", File.ReadAllText(path + ".tmp"));
        Assert.True(File.Exists(otherSession));
        // keine eigene Zwischendatei übrig
        Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp").Length);
    }

    [Fact]
    public void Finalize_SameNumberFinalizedElsewhereJustBeforeWriting_ReportsNumberTaken()
    {
        // Wettlauf: Zwei Entwürfe mit derselben Nummer; die andere Sitzung finalisiert zwischen der Prüfung und dem
        // Schreiben der Ablagedatei. Erwartet: die verständliche Meldung „bereits vergeben“, nicht „in der Datenbank
        // nicht bekannt“; die Datei der anderen Sitzung bleibt unverändert.
        var mine = Draft("RE-WETTLAUF");
        var other = Draft("RE-WETTLAUF");
        var workflow = new InvoiceWorkflow(_db, Path.Combine(_dir, "Ablage"))
        {
            BeforeArchiveWrite = () => Assert.True(_workflow.Finalize(other).Success),
        };

        var result = workflow.Finalize(mine);

        Assert.False(result.Success);
        Assert.Contains("bereits vergeben", Assert.Single(result.Issues).Message);
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(mine)!.Status);
        Assert.True(_workflow.VerifyArchive(other));
    }

    [Fact]
    public void Finalize_PathInUse_IsRejected_EvenIfFileIsMissing()
    {
        var first = Draft("RE-PATH");
        var path = _workflow.Finalize(first).PdfPath!;
        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path); // Datei fehlt, die Datenbank kennt den Pfad aber

        // anderer Absender-Datensatz mit gleichem Kürzel → gleicher Ablagepfad
        var other = _senders.Insert(Samples.Sender() with { Id = 0 });
        var second = _invoices.CreateDraft(_invoices.Get(first)! with { Id = 0, SenderId = other, Status = InvoiceStatus.Draft });

        var result = _workflow.Finalize(second);
        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Number" && i.Message.Contains("bereits eine finalisierte"));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("A/1", "A_1")]
    [InlineData("re-7", "RE-7")] // Windows unterscheidet Groß-/Kleinschreibung im Dateinamen nicht
    public void Check_NumberWithSameArchiveFileName_IsReportedClearly(string first, string second)
    {
        Assert.True(_workflow.Finalize(Draft(first)).Success);
        var id = Draft(second);

        var issue = Assert.Single(_workflow.Check(_invoices.Get(id)!), i => i.Field == "Number");
        Assert.Contains($"„{second}“ ergibt denselben Dateinamen wie Rechnung „{first}“ in der Ablage", issue.Message);
        Assert.DoesNotContain("bereits vergeben", issue.Message);

        var result = _workflow.Finalize(id);
        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Message == issue.Message);
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(id)!.Status);
    }

    [Fact]
    public void Check_SameNumberAsOwnSender_ReportsOnlyDuplicateNumber()
    {
        Assert.True(_workflow.Finalize(Draft("RE-DUP")).Success);
        var issue = Assert.Single(_workflow.Check(_invoices.Get(Draft("RE-DUP"))!), i => i.Field == "Number");
        Assert.Contains("bereits vergeben", issue.Message);
    }

    [Fact]
    public void Finalize_ExceptionDuringGeneration_IsReturnedAsIssue_AndWritesNothing()
    {
        var workflow = new InvoiceWorkflow(_db, Path.Combine(_dir, "Ablage"), new Ferdinand.Output.InvoiceDocumentGenerator(new FailingWriter()));
        var id = Draft();

        var result = workflow.Finalize(id);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Document" && i.Message.Contains("Stammdaten kaputt"));
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(id)!.Status);
        Assert.False(Directory.Exists(workflow.ArchiveRoot) && Directory.EnumerateFiles(workflow.ArchiveRoot, "*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public void Finalize_DraftChangedWhileRendering_IsRejected_AndFileRemoved()
    {
        var id = Draft("RE-RACE");
        var writer = new Ferdinand.Output.Xml.ZugferdCsharpWriter();
        var racing = new CallbackWriter(writer, () => _invoices.UpdateDraft(_invoices.Get(id)! with { FreeText = "andere Sitzung" }));
        var workflow = new InvoiceWorkflow(_db, Path.Combine(_dir, "Ablage"), new Ferdinand.Output.InvoiceDocumentGenerator(racing));

        var result = workflow.Finalize(id);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Status" && i.Message.Contains("geändert"));
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(id)!.Status);
        Assert.False(File.Exists(ArchivePath(workflow, _senders.Get(_senderId)!, _invoices.Get(id)!)));
    }

    [Fact]
    public void VerifyArchive_DetectsTampering()
    {
        var id = Draft();
        var path = _workflow.Finalize(id).PdfPath!;
        File.SetAttributes(path, FileAttributes.Normal);
        File.AppendAllText(path, "manipuliert");

        Assert.False(_workflow.VerifyArchive(id));
    }

    [Fact]
    public void Preview_WorksForUnsavedDraft_WithoutNumber()
    {
        var draft = Samples.All().First().Invoice with { SenderId = _senderId, Number = null };
        var preview = _workflow.Preview(draft);
        Assert.True(preview.Pdf.Length > 0);
        Assert.False(preview.Overflow);
    }

    [Fact]
    public void Correction_CanBeFinalized_AfterOriginal()
    {
        var original = Draft("RE-10");
        Assert.True(_workflow.Finalize(original).Success);

        var corr = _invoices.CreateCorrection(original, new DateOnly(2026, 12, 1));
        _invoices.UpdateDraft(_invoices.Get(corr)! with { Number = "RK-10" });
        var result = _workflow.Finalize(corr);

        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));
        Assert.True(Mustang.Validate(result.PdfPath!).Passed);
    }

    // ------------------------------------------------------------------ Angebot

    private long OfferDraft(string? number = "AN-2026-0001") => Draft(number, Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with
    {
        DocumentType = DocumentType.Offer, ServiceDate = null, DueDate = null, ValidUntil = new DateOnly(2026, 12, 21),
        IntroText = "Gern bieten wir Ihnen an:",
    });

    [Fact]
    public void Offer_IsArchivedInItsOwnFolder_AsPdfA3WithoutXml_AndLocked()
    {
        var id = OfferDraft();
        var result = _workflow.Finalize(id);

        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));
        Assert.Equal(Path.Combine(_dir, "Ablage", "Etiketten", "Angebote", "2026", "AN-2026-0001.pdf"), result.PdfPath);
        Assert.True(File.GetAttributes(result.PdfPath!).HasFlag(FileAttributes.ReadOnly));
        Assert.True(_workflow.VerifyArchive(id));
        var offer = _invoices.Get(id)!;
        Assert.Equal((InvoiceStatus.Finalized, DocumentType.Offer), (offer.Status, offer.DocumentType));
        Assert.Throws<InvoiceLockedException>(() => _invoices.UpdateDraft(offer with { FreeText = "x" }));
        Assert.Equal("Das Angebot ist bereits erstellt.", Assert.Single(_workflow.Finalize(id).Issues).Message);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(result.PdfPath!)!, "*.xml")); // PDF/A selbst prüft ValidatorTests

        // eigener Nummernkreis und eigener Ordner: dieselbe Nummer als Rechnung stört nicht
        var invoice = Draft("AN-2026-0001");
        Assert.True(_workflow.Finalize(invoice).Success);
        Assert.Equal("Die Angebotsnummer „AN-2026-0001“ ist für diese Absendefirma bereits vergeben.",
            Assert.Single(_workflow.Finalize(OfferDraft())!.Issues).Message);
        // keine Prüfung vor dem Erstellen, auch wenn die Firma Rechnungen prüfen lässt
        Assert.False(InvoiceWorkflow.RequiresReview(Samples.Sender() with { RequireReview = true }, offer));
    }

    [Fact]
    public void InvoiceFromOffer_NamesTheOffer_AndPassesMustang()
    {
        var offer = OfferDraft("AN-2026-0002");
        // der Bezug nennt die Nummer des Angebots – solange es Entwurf ist, lässt sich die Rechnung nicht finalisieren
        var early = Draft("RE-2026-0020", Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with { OfferId = offer });
        Assert.Equal("Offer", Assert.Single(_workflow.Finalize(early).Issues).Field);

        Assert.True(_workflow.Finalize(offer).Success);
        var id = _invoices.CreateInvoiceFromOffer(offer, new DateOnly(2026, 12, 1));
        _invoices.UpdateDraft(_invoices.Get(id)! with { Number = "RE-2026-0021" });
        var result = _workflow.Finalize(id);

        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));
        var mustang = Mustang.Validate(result.PdfPath!);
        Assert.True(mustang.Passed, $"PDF/A: {mustang.PdfACompliant}, XML gültig: {mustang.XmlValid}, Meldungen: {string.Join(" | ", mustang.Messages)}");
        Assert.True(_invoices.IsOfferBilled(offer));
    }

    [Fact]
    public void Archive_CanBeRelocated_PathIsStoredRelative()
    {
        var id = Draft("RE-MOVE");
        Assert.True(_workflow.Finalize(id).Success);
        Assert.Equal(Path.Combine("Etiketten", "2026", "RE-MOVE.pdf"), _invoices.Get(id)!.PdfPath);

        // Ablage auf neues "Laufwerk" kopieren und dort pruefen
        var newRoot = Path.Combine(_dir, "NeuerServer", "Ablage");
        foreach (var file in Directory.GetFiles(Path.Combine(_dir, "Ablage"), "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(newRoot, Path.GetRelativePath(Path.Combine(_dir, "Ablage"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        var moved = new InvoiceWorkflow(_db, newRoot);
        Assert.True(moved.VerifyArchive(id));
        Assert.Equal(Path.Combine(newRoot, "Etiketten", "2026", "RE-MOVE.pdf"), moved.ResolveArchivePath(_invoices.Get(id)!));
    }

    [Fact]
    public void Finalize_UnknownCountry_ReturnsIssue_InsteadOfCrash()
    {
        var inv = Samples.All().First().Invoice;
        var id = _invoices.CreateDraft(inv with
        {
            SenderId = _senderId,
            Recipient = inv.Recipient with { Address = inv.Recipient.Address with { CountryCode = "UK" } },
        });

        var result = _workflow.Finalize(id);
        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Recipient.Address.CountryCode");
    }

    [Fact]
    public void SaveTemplate_RejectedTemplate_IsNotStored()
    {
        var before = _senders.GetTemplate(_senderId)!.Value;
        var result = _workflow.SaveTemplate(_senderId, "cmyk.pdf", TestTemplates.Create("cmyk_fuellung"));

        Assert.False(result.Accepted);
        Assert.Equal(before.FileName, _senders.GetTemplate(_senderId)!.Value.FileName);
    }

    [Fact]
    public void SaveTemplate_GoodTemplate_IsStored_LayoutKept()
    {
        var layout = LayoutConfig.Default with { FontSize = 10 };
        _workflow.SaveLayout(_senderId, layout);

        var result = _workflow.SaveTemplate(_senderId, "rgb.pdf", TestTemplates.Create("rgb_sauber"));

        Assert.True(result.Accepted, string.Join(" | ", result.Errors));
        Assert.Equal("rgb.pdf", _senders.GetTemplate(_senderId)!.Value.FileName);
        Assert.Equal(layout, _workflow.LoadTemplate(_senderId).Layout);
    }

    [Fact]
    public void SaveLayout_WithoutTemplate_IsUsed()
    {
        _senders.RemoveTemplate(_senderId);
        var layout = LayoutConfig.Default with { Info = new Block(120, 45, 70) };
        _workflow.SaveLayout(_senderId, layout);

        var (template, loaded) = _workflow.LoadTemplate(_senderId);
        Assert.Null(template);
        Assert.Equal(layout, loaded);
    }

    [Fact]
    public void SaveTemplateAndLayout_CheckExpectedRowVersion_AndReturnNewOne()
    {
        var loaded = _senders.RowVersionOf(_senderId)!;
        Assert.True(_workflow.SaveTemplate(_senderId, "rgb.pdf", TestTemplates.Create("rgb_sauber"), loaded, out var afterTemplate).Accepted);
        Assert.Equal(_senders.RowVersionOf(_senderId), afterTemplate);

        // abgelehnter Briefbogen: nichts gespeichert, kein neuer Stand
        Assert.False(_workflow.SaveTemplate(_senderId, "cmyk.pdf", TestTemplates.Create("cmyk_fuellung"), afterTemplate, out var rejected).Accepted);
        Assert.Null(rejected);

        var afterLayout = _workflow.SaveLayout(_senderId, LayoutConfig.Default with { FontSize = 10 }, afterTemplate);
        Assert.Equal(_senders.RowVersionOf(_senderId), afterLayout);

        // veralteter Stand (in einer anderen Sitzung geändert): nichts gespeichert
        Assert.Throws<ConcurrencyConflictException>(() => _workflow.SaveLayout(_senderId, LayoutConfig.Default, loaded));
        Assert.Throws<ConcurrencyConflictException>(() => _workflow.SaveTemplate(_senderId, "x.pdf", TestTemplates.Create("rgb_sauber"), loaded, out _));
        Assert.Equal(10, _workflow.LoadTemplate(_senderId).Layout.FontSize);
        Assert.Equal("rgb.pdf", _senders.GetTemplate(_senderId)!.Value.FileName);

        Assert.Throws<RecordDeletedException>(() => _workflow.SaveTemplate(9999, "x.pdf", TestTemplates.Create("rgb_sauber"), null, out _));
    }

    [Fact]
    public void SaveLayout_InvalidLayout_Throws() =>
        Assert.Throws<ArgumentException>(() => _workflow.SaveLayout(_senderId, LayoutConfig.Default with { FontSize = 30 }));

    [Fact]
    public void LatestInvoice_ReturnsNewestOfSender()
    {
        Assert.Null(_workflow.LatestInvoice(_senderId));
        Draft("A-1");
        var id = Draft("A-2");
        Assert.Equal(id, _workflow.LatestInvoice(_senderId)!.Id);
    }

    [Fact]
    public void Finalize_UncheckedUnsuitableTemplate_IsBlocked()
    {
        // z. B. ein Briefbogen, der gespeichert wurde, bevor das Programm Briefbögen beim Hochladen prüfte
        _senders.SetTemplate(_senderId, "alt.pdf", TestTemplates.Create("cmyk_fuellung"));
        var id = Draft();

        var result = _workflow.Finalize(id);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "Template" && i.Message.Contains("CMYK"));
        Assert.Equal(InvoiceStatus.Draft, _invoices.Get(id)!.Status);
        Assert.False(Directory.Exists(_workflow.ArchiveRoot) && Directory.EnumerateFiles(_workflow.ArchiveRoot, "*.pdf", SearchOption.AllDirectories).Any());
    }

    private sealed class FailingWriter : Ferdinand.Output.Xml.IEInvoiceWriter
    {
        public byte[] CreateXml(Invoice i, SenderCompany s, Ferdinand.Core.Calculation.InvoiceCalculation c) => throw new InvalidOperationException("Stammdaten kaputt");
        public byte[] CreatePdfA3(byte[] v, Invoice i, SenderCompany s, Ferdinand.Core.Calculation.InvoiceCalculation c) => throw new InvalidOperationException("Stammdaten kaputt");
    }

    [Fact]
    public void CheckTemplate_ProbeFailsAlsoWithoutTemplate_DoesNotBlameTemplate()
    {
        var workflow = new InvoiceWorkflow(_db, Path.Combine(_dir, "Ablage"), new Ferdinand.Output.InvoiceDocumentGenerator(new FailingWriter()));
        var result = workflow.CheckTemplate(TestTemplates.Create("rgb_sauber"), Samples.Sender(), LayoutConfig.Default);

        Assert.True(result.Accepted);
        Assert.Contains(result.Notes, n => n.Contains("Stammdaten") && n.Contains("kaputt"));
    }

    [Fact]
    public void CheckTemplate_OverlappingLayout_StillProbesPdfA()
    {
        // Überlappung blockiert die Erzeugung – die Probe muss dann mit dem Standardlayout weiterlaufen,
        // sonst bliebe die PDF/A-Erzeugung mit dem Briefbogen ungeprüft.
        var overlapping = LayoutConfig.Default with { Body = LayoutConfig.Default.Body with { Y = 55 } };
        var workflow = new InvoiceWorkflow(_db, Path.Combine(_dir, "Ablage"), new Ferdinand.Output.InvoiceDocumentGenerator(new FailingWriter()));
        var result = workflow.CheckTemplate(TestTemplates.Create("rgb_sauber"), Samples.Sender(), overlapping);

        Assert.Contains(result.Notes, n => n.Contains("kaputt"));
    }

    private long FinalizedOriginal()
    {
        var id = Draft("RE-ORIG");
        Assert.True(_workflow.Finalize(id).Success);
        return id;
    }

    private FinalizeResult FinalizeAs(long draftId, string number)
    {
        _invoices.UpdateDraft(_invoices.Get(draftId)! with { Number = number });
        return _workflow.Finalize(draftId);
    }

    [Fact]
    public void Storno_FinalizesValid_AndBlocksSecondStorno()
    {
        var original = FinalizedOriginal();
        var first = _invoices.CreateCorrection(original, new DateOnly(2026, 11, 23), cancellation: true);
        var second = _invoices.CreateCorrection(original, new DateOnly(2026, 11, 23), cancellation: true); // zweiter Entwurf

        var result = FinalizeAs(first, "ST-1");
        Assert.True(result.Success, string.Join("; ", result.Issues.Select(i => i.Message)));
        Assert.True(Mustang.Validate(result.PdfPath!).Passed);
        Assert.Equal(CorrectionState.Cancelled, _invoices.CorrectionStateOf(original));

        var again = FinalizeAs(second, "ST-2");
        Assert.False(again.Success);
        Assert.Contains(again.Issues, i => i.Message.Contains("bereits storniert"));
    }

    [Fact]
    public void Storno_WithManipulatedLines_IsBlocked()
    {
        var original = FinalizedOriginal();
        var storno = _invoices.CreateCorrection(original, new DateOnly(2026, 11, 23), cancellation: true);
        var inv = _invoices.Get(storno)!;
        _invoices.UpdateDraft(inv with { Lines = [inv.Lines[0] with { Quantity = 1 }] });

        Assert.Contains(FinalizeAs(storno, "ST-1").Issues, i => i.Message.Contains("unverändert"));
    }

    [Fact]
    public void PartialCorrection_LimitedToRemainingAmount()
    {
        var original = FinalizedOriginal();
        var lines = _invoices.Get(original)!.Lines;

        var first = _invoices.CreateCorrection(original, new DateOnly(2026, 11, 23));
        _invoices.UpdateDraft(_invoices.Get(first)! with { Lines = [lines[0] with { Quantity = lines[0].Quantity - 1 }] });
        Assert.True(FinalizeAs(first, "KO-1").Success);

        // Zweite Korrektur über die ganze erste Position übersteigt den Rest
        var second = _invoices.CreateCorrection(original, new DateOnly(2026, 11, 23));
        _invoices.UpdateDraft(_invoices.Get(second)! with { Lines = [lines[0]] });
        var result = FinalizeAs(second, "KO-2");
        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Message.Contains("übersteigt den noch nicht korrigierten Betrag"));

        // Der Rest (genau 1 Einheit) ist erlaubt
        _invoices.UpdateDraft(_invoices.Get(second)! with { Lines = [lines[0] with { Quantity = 1 }] });
        Assert.True(_workflow.Finalize(second).Success);
        Assert.Equal(CorrectionState.Partial, _invoices.CorrectionStateOf(original)); // weitere Positionen offen
    }

    [Fact]
    public void Correction_WithWrongReference_IsBlocked()
    {
        var original = Draft("RE-11");
        Assert.True(_workflow.Finalize(original).Success);
        var corr = _invoices.CreateCorrection(original, new DateOnly(2026, 12, 1));
        _invoices.UpdateDraft(_invoices.Get(corr)! with { Number = "RK-11", CorrectedInvoiceNumber = "RE-99" });

        var result = _workflow.Finalize(corr);
        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Field == "CorrectedInvoiceNumber");
    }

    /// <summary>Liefert immer dieselben Bytes (reproduzierbarer Hash).</summary>
    private sealed class FixedWriter : Ferdinand.Output.Xml.IEInvoiceWriter
    {
        public static readonly byte[] Pdf = "%PDF-1.7 feste Testdatei"u8.ToArray();
        public byte[] CreateXml(Invoice i, SenderCompany s, Ferdinand.Core.Calculation.InvoiceCalculation c) => "<x/>"u8.ToArray();
        public byte[] CreatePdfA3(byte[] v, Invoice i, SenderCompany s, Ferdinand.Core.Calculation.InvoiceCalculation c) => Pdf;
    }

    /// <summary>Echter Writer, der während der Erzeugung eine Aktion ausführt (z. B. Änderung aus einer anderen Sitzung).</summary>
    private sealed class CallbackWriter(Ferdinand.Output.Xml.IEInvoiceWriter inner, Action during) : Ferdinand.Output.Xml.IEInvoiceWriter
    {
        public byte[] CreateXml(Invoice i, SenderCompany s, Ferdinand.Core.Calculation.InvoiceCalculation c) => inner.CreateXml(i, s, c);
        public byte[] CreatePdfA3(byte[] v, Invoice i, SenderCompany s, Ferdinand.Core.Calculation.InvoiceCalculation c)
        {
            during();
            return inner.CreatePdfA3(v, i, s, c);
        }
    }

    // ------------------------------------------------------------------ Prüfung mit der Uhr des Ablaufs

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    /// <summary>Eigene Datenbank ohne Briefbogen und ein Ablauf, dessen Uhr auf <paramref name="now"/> steht.</summary>
    private (InvoiceWorkflow Workflow, InvoiceRepository Invoices, Invoice Invoice) WithClock(Func<Invoice, DateTimeOffset> now)
    {
        var db = new SqliteDatabase(_temp.Combine("uhr", "daten.db"));
        db.EnsureCreated();
        var senderId = new SenderRepository(db).Insert(Samples.Sender() with { Id = 0 });
        var invoice = Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with { SenderId = senderId, Number = "RE-2026-0001" };
        return (new InvoiceWorkflow(db, _temp.Combine("uhr", "Ablage"), time: new FixedTime(now(invoice))), new InvoiceRepository(db), invoice);
    }

    [Fact]
    public void Check_UsesWorkflowClock_ForDateWarning_AndFinalizeReportsIt()
    {
        var (workflow, invoices, invoice) = WithClock(i => new DateTimeOffset(i.InvoiceDate.AddYears(2).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));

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
        var (workflow, _, invoice) = WithClock(i => new DateTimeOffset(i.InvoiceDate.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero));
        Assert.Empty(workflow.Check(invoice));
    }

    /// <summary>Absoluter Ablagepfad, unter dem <paramref name="workflow"/> die Rechnung ablegt.</summary>
    private static string ArchivePath(InvoiceWorkflow workflow, SenderCompany sender, Invoice invoice) =>
        Path.Combine(workflow.ArchiveRoot, InvoiceWorkflow.RelativeArchivePath(sender, invoice));
}
