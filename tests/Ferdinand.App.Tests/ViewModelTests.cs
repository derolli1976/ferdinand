using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Tests;
using Microsoft.Data.Sqlite;

namespace Ferdinand.App.Tests;

/// <summary>Protokollierende Dialog-Attrappe.</summary>
internal sealed class FakeUi : IUiService
{
    public List<string> Messages { get; } = [];
    public bool ConfirmAnswer { get; set; } = true;
    public List<InvoiceEditorViewModel> OpenedEditors { get; } = [];
    public List<string> OpenedFiles { get; } = [];

    public void Info(string message) => Messages.Add("INFO: " + message);
    public void Error(string message) => Messages.Add("ERROR: " + message);
    public bool Confirm(string message) { Messages.Add("CONFIRM: " + message); return ConfirmAnswer; }
    /// <summary>Antwort auf Ja/Nein/Abbrechen (<c>null</c> = Abbrechen).</summary>
    public bool? AskAnswer { get; set; }
    public bool? AskYesNoCancel(string message) { Messages.Add("ASK: " + message); return AskAnswer; }
    /// <summary>Simuliert einen Fehler beim Öffnen einer Datei (z. B. kein PDF-Programm).</summary>
    public bool FailOpenFile { get; set; }
    public bool? ShowEditor(InvoiceEditorViewModel editor) { OpenedEditors.Add(editor); return false; }
    public List<LayoutEditorViewModel> OpenedLayoutEditors { get; } = [];
    public string? PickFile { get; set; }

    public bool? ShowLayoutEditor(LayoutEditorViewModel editor) { OpenedLayoutEditors.Add(editor); return false; }
    public string? PickPdfFile() => PickFile;
    public void OpenFile(string path)
    {
        if (FailOpenFile) throw new System.ComponentModel.Win32Exception("Keine Anwendung zugeordnet.");
        OpenedFiles.Add(path);
    }
    public void OpenFolder(string path) { }
    public List<object> OpenedWindows { get; } = [];
    /// <summary>Ergebnis des Dialogs „Speicherorte“ (<c>null</c> = Abbrechen).</summary>
    public AppSettings? SettingsResult { get; set; }
    public void ShowSenders(SendersViewModel senders) => OpenedWindows.Add(senders);
    public void ShowRecipients(RecipientsViewModel recipients) => OpenedWindows.Add(recipients);
    public AppSettings? EditSettings(AppSettings current) { OpenedWindows.Add(current); return SettingsResult; }
    public void ShowAbout(AboutViewModel about) => OpenedWindows.Add(about);
    /// <summary>Antworten auf PIN-Abfragen in Reihenfolge (<c>null</c> = Abbrechen); leer = Abbrechen.</summary>
    public Queue<string?> PinAnswers { get; } = new();
    public string? AskPin(string title, string message, bool confirm = false)
    {
        Messages.Add($"PIN: {title}: {message}");
        return PinAnswers.Count > 0 ? PinAnswers.Dequeue() : null;
    }
    /// <summary>Antwort auf die Datumsabfrage (<c>null</c> = Abbrechen); Standard: das vorgeschlagene Datum.</summary>
    public Func<DateOnly, DateOnly, DateOnly, DateOnly?> DateAnswer { get; set; } = (initial, _, _) => initial;
    public DateOnly? AskDate(string title, string message, DateOnly initial, DateOnly min, DateOnly max)
    {
        Messages.Add($"DATE: {title}: {message} [{min:yyyy-MM-dd}..{max:yyyy-MM-dd}]");
        return DateAnswer(initial, min, max);
    }
    public List<string> PrintedFiles { get; } = [];
    public void ShowPrint(string pdfPath, string title)
    {
        PrintedFiles.Add(pdfPath);
        PrintedContents.Add(File.ReadAllBytes(pdfPath)); // Datei ist nach dem Druckfenster evtl. gelöscht
    }
    public List<byte[]> PrintedContents { get; } = [];
    /// <summary>Ziel des Speichern-Dialogs (<c>null</c> = Abbrechen).</summary>
    public string? SaveFile { get; set; }
    public string? PickSaveFile(string title, string filter, string defaultFileName)
    {
        Messages.Add($"SAVE: {title}: {defaultFileName}");
        return SaveFile;
    }
}

public sealed class ViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-app-tests", Guid.NewGuid().ToString("N"));
    private readonly AppServices _services;
    private readonly FakeUi _ui = new();
    private readonly long _senderId;

    public ViewModelTests()
    {
        _services = new AppServices(new AppSettings { DataDirectory = _dir });
        _senderId = _services.Senders.Insert(Samples.Sender() with { Id = 0 });
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir))
            foreach (var f in Directory.GetFiles(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private InvoiceEditorViewModel NewEditor() => new(_services, _ui);

    private static void FillValid(InvoiceEditorViewModel vm, string number = "RE-1")
    {
        vm.Number = number;
        vm.RecipientName = "Kunde AG";
        vm.RecipientStreet = "Kundenweg 5";
        vm.RecipientPostcode = "54321";
        vm.RecipientCity = "Kundenstadt";
        vm.Lines[0].Name = "Etiketten";
        vm.Lines[0].Description = "Format 50x30 mm\nweiß";
        vm.Lines[0].Quantity = "25";
        vm.Lines[0].UnitKey = "TSD";
        vm.Lines[0].Price = "12,50";
    }

    // ------------------------------------------------------------------ Positionen

    [Theory]
    [InlineData("1.234,5", 1234.5)]
    [InlineData("12,50 €", 12.50)]
    [InlineData("0,0279", 0.0279)]
    [InlineData("25", 25)]
    public void Line_ParsesGermanNumbers(string input, double expected)
    {
        var line = new LineViewModel(1) { Name = "x", Quantity = "1", Price = input };
        var errors = new List<string>();
        var model = line.ToModel(errors);
        Assert.Empty(errors);
        Assert.Equal((decimal)expected, model!.UnitPrice);
    }

    [Fact]
    public void Line_InvalidNumber_IsReported()
    {
        var errors = new List<string>();
        new LineViewModel(2) { Name = "x", Quantity = "abc", Price = "1" }.ToModel(errors);
        Assert.Contains(errors, e => e.StartsWith("Position 2: Menge"));
    }

    [Fact]
    public void Line_Empty_IsIgnored() => Assert.Null(new LineViewModel(1).ToModel([]));

    [Fact]
    public void Line_TaxCategoryChange_SetsRateAndDefaultReason_ButKeepsOwnText()
    {
        var line = new LineViewModel(1) { TaxRate = "7" };
        line.TaxCategory = TaxCategory.AE;
        Assert.Equal("0", line.TaxRate);
        Assert.Equal(TaxTexts.DefaultExemptionReason(TaxCategory.AE), line.ExemptionReason);
        Assert.False(line.IsTaxable);

        line.TaxCategory = TaxCategory.K; // Vorbelegung folgt
        Assert.Equal(TaxTexts.DefaultExemptionReason(TaxCategory.K), line.ExemptionReason);

        line.ExemptionReason = "Eigener Text";
        line.TaxCategory = TaxCategory.E; // eigener Text bleibt
        Assert.Equal("Eigener Text", line.ExemptionReason);

        line.TaxCategory = TaxCategory.S;
        Assert.Equal("19", line.TaxRate);
    }

    // ------------------------------------------------------------------ Maske: rechnen und prüfen

    [Fact]
    public void Editor_LiveTotals_AndLineTotal()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].Price = "12,00"; // 25 Tsd. × 12,00 = 300,00 (ohne Rundungsdifferenz)

        Assert.Equal("300,00 €", vm.Lines[0].LineTotal);
        Assert.Contains(vm.Totals, t => t.Label == "Gesamtbetrag" && t.Amount == "300,00 €" && t.Bold);
        Assert.Contains(vm.Totals, t => t.Label == "darin enthalten 19 % USt" && t.Amount == "47,90 €");
        Assert.DoesNotContain(vm.Totals, t => t.Label == "Rundungsdifferenz");
    }

    [Fact]
    public void Editor_RoundingCase_ShowsRoundingRow()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].Quantity = "1";
        vm.Lines[0].UnitKey = "STK";
        vm.Lines[0].Price = "1,22";

        Assert.Contains(vm.Totals, t => t.Label == "Rundungsdifferenz" && t.Amount == "-0,01 €");
        Assert.Contains(vm.Totals, t => t.Label == "Zahlbetrag" && t.Amount == "1,22 €");
        // dieselben Zeilen wie im PDF (InvoicePdfRenderer): Netto, USt, Summe, Rundung, Zahlbetrag
        Assert.Equal(["Nettobetrag", "zzgl. 19 % USt", "Summe", "Rundungsdifferenz", "Zahlbetrag"], vm.Totals.Select(t => t.Label));
        Assert.Contains(vm.Totals, t => t.Label == "Summe" && t.Amount == "1,23 €");
    }

    [Fact]
    public void Editor_ShowsIssues_UntilComplete()
    {
        var vm = NewEditor();
        Assert.True(vm.HasIssues);
        Assert.Contains(vm.Issues, i => i.Contains("Rechnungsnummer"));

        FillValid(vm);
        Assert.False(vm.HasIssues, string.Join("; ", vm.Issues));
        Assert.Equal("Bereit zum Finalisieren", vm.StatusText);
    }

    [Fact]
    public void Editor_RaisesPreviewRequest_OnChange()
    {
        var vm = NewEditor();
        int count = 0;
        vm.PreviewRequested += (_, _) => count++;
        vm.Lines[1].Name = "Neu";
        vm.FreeText = "Danke";
        Assert.True(count >= 2);
        Assert.True(vm.IsDirty);
    }

    [Fact]
    public void Editor_PickRecentText_AppliesAndResets()
    {
        var vm = NewEditor();
        vm.PickPaymentTerms = "Sofort fällig";
        Assert.Equal("Sofort fällig", vm.PaymentTerms);
        Assert.Null(vm.PickPaymentTerms);
    }

    // ------------------------------------------------------------------ Speichern, Laden, Finalisieren

    [Fact]
    public void Editor_Save_CreatesDraft_AndRecipientOnce()
    {
        var vm = NewEditor();
        FillValid(vm);
        Assert.True(vm.TrySave());
        vm.RecipientVatId = "DE123456789";
        Assert.True(vm.TrySave());

        var recipients = _services.Recipients.Search(null);
        var r = Assert.Single(recipients);
        Assert.Equal("DE123456789", r.VatId);

        var stored = _services.Invoices.Get(vm.InvoiceId!.Value)!;
        Assert.Equal(InvoiceStatus.Draft, stored.Status);
        Assert.Equal(r.Id, stored.RecipientId);
        Assert.Equal(25m, Assert.Single(stored.Lines).Quantity);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void Editor_DuplicateWithOtherCustomer_DoesNotOverwriteOriginalRecipient()
    {
        var first = NewEditor();
        FillValid(first);
        first.RecipientVatId = "DE123456789";
        Assert.True(first.TrySave());
        var kundeId = first.RecipientId!.Value;

        // Duplizieren und anderen Kunden eintragen
        var copyId = _services.Invoices.Duplicate(first.InvoiceId!.Value, new DateOnly(2026, 12, 1));
        var copy = new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(copyId));
        copy.RecipientName = "Andere GmbH";
        copy.RecipientStreet = "Andere Straße 1";
        copy.RecipientVatId = "DE999000111";
        _ui.AskAnswer = false; // Rückfrage „deutlich anderer Name“: Nein = als neuen Kunden anlegen
        Assert.True(copy.TrySave());
        Assert.Contains(_ui.Messages, m => m.StartsWith("ASK: Der Name von Kunde 10001"));

        var kunde = _services.Recipients.Get(kundeId)!;
        Assert.Equal("Kunde AG", kunde.Address.Name);
        Assert.Equal("DE123456789", kunde.VatId);
        Assert.Equal(2, _services.Recipients.Search(null).Count);
        Assert.NotEqual(kundeId, copy.RecipientId);

        // Gleicher Kunde mit geänderter Anschrift -> Stammsatz wird aktualisiert, kein neuer
        var again = new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(first.InvoiceId!.Value));
        again.RecipientStreet = "Neuer Weg 9";
        Assert.True(again.TrySave());
        Assert.Equal("Neuer Weg 9", _services.Recipients.Get(kundeId)!.Address.Street);
        Assert.Equal(2, _services.Recipients.Search(null).Count);
    }

    [Fact]
    public void Editor_NumberTaken_IsReported()
    {
        var a = _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-9" });
        Assert.True(_services.Workflow.Finalize(a).Success);

        var vm = NewEditor();
        FillValid(vm, "RE-9");
        vm.CheckNumber(); // entprellt durch das Fenster
        Assert.Contains(vm.Issues, i => i.Contains("bereits vergeben"));
        vm.Number = "RE-10";
        vm.CheckNumber();
        Assert.DoesNotContain(vm.Issues, i => i.Contains("bereits vergeben"));
    }

    [Fact]
    public void Editor_Save_WithInvalidNumber_IsRejected()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].Price = "zwölf";
        Assert.False(vm.TrySave());
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR") && m.Contains("Einzelpreis"));
        Assert.Null(vm.InvoiceId);
    }

    [Fact]
    public void Editor_LoadExisting_RoundTrips()
    {
        var original = Samples.All().Single(c => c.Name == "gemischt_tsd").Invoice with { SenderId = _senderId };
        var id = _services.Invoices.CreateDraft(original);

        var vm = new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(id));
        Assert.False(vm.IsDirty);
        var rebuilt = vm.BuildInvoice([]);

        Assert.Equal(original.Lines, rebuilt.Lines);
        Assert.Equal(original.Recipient.Address, rebuilt.Recipient.Address);
        Assert.Equal(original.Number, rebuilt.Number);
        Assert.Equal(original.DueDate, rebuilt.DueDate);
    }

    [Fact]
    public void Editor_Finalize_CreatesArchivedInvoice_AndCloses()
    {
        var vm = NewEditor();
        FillValid(vm);
        bool? closed = null;
        vm.CloseRequested += (_, saved) => closed = saved;

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.True(closed);
        var stored = _services.Invoices.Get(vm.InvoiceId!.Value)!;
        Assert.Equal(InvoiceStatus.Finalized, stored.Status);
        Assert.True(_services.Workflow.VerifyArchive(stored.Id));
        Assert.Single(_ui.OpenedFiles); // "PDF jetzt öffnen?" bejaht
    }

    [Fact]
    public void Editor_Finalize_Declined_KeepsDraft()
    {
        var vm = NewEditor();
        FillValid(vm);
        _ui.ConfirmAnswer = false;
        vm.FinalizeInvoiceCommand.Execute(null);
        Assert.Equal(InvoiceStatus.Draft, _services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void Editor_PreviewFile_IsWritten()
    {
        var vm = NewEditor();
        FillValid(vm);
        var path = vm.WritePreviewFile();
        Assert.True(File.Exists(path));
        File.Delete(path!);
    }

    // ------------------------------------------------------------------ Phase 5b: Eingabe und Layout

    [Theory]
    [InlineData("9.99")]
    [InlineData("7.0")]
    [InlineData("1.5")]
    [InlineData("1.23,4")]
    [InlineData("12.345.6")]
    public void Line_DotAsDecimalSeparator_IsRejected_WithHint(string input)
    {
        var errors = new List<string>();
        new LineViewModel(1) { Name = "x", Quantity = "1", Price = input, TaxRate = input }.ToModel(errors);
        Assert.Contains(errors, e => e.StartsWith("Position 1: Einzelpreis") && e.Contains(De.CommaHint));
        Assert.Contains(errors, e => e.StartsWith("Position 1: Steuersatz") && e.Contains(De.CommaHint));
    }

    [Theory]
    [InlineData("1.234", 1234)]
    [InlineData("1.234.567,89", 1234567.89)]
    [InlineData("-1.000,5", -1000.5)]
    [InlineData("1.234 €", 1234)]
    public void Line_ThousandsDots_AreAccepted(string input, double expected)
    {
        var errors = new List<string>();
        var model = new LineViewModel(1) { Name = "x", Quantity = "1", Price = input }.ToModel(errors);
        Assert.Empty(errors);
        Assert.Equal((decimal)expected, model!.UnitPrice);
    }

    [Fact]
    public void Line_InvalidNumber_WithoutDot_HasNoCommaHint()
    {
        var errors = new List<string>();
        new LineViewModel(1) { Name = "x", Quantity = "abc", Price = "1" }.ToModel(errors);
        Assert.Equal(["Position 1: Menge ist keine gültige Zahl."], errors);
    }

    [Fact]
    public void Editor_ControlCharacters_AreCleanedSilently()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.RecipientName = "Kunde\tAG";
        vm.FreeText = "Zeile 1\vZeile 2\u0001";
        vm.ContactPerson = "Frau\u0007 Muster";
        vm.Lines[0].Description = "Format\f50x30";
        vm.Lines[0].Name = "Etiketten\u001F";

        var inv = vm.BuildInvoice([]);
        Assert.Equal("Kunde AG", inv.Recipient.Address.Name);
        Assert.Equal("Zeile 1\nZeile 2", inv.FreeText);
        Assert.Equal("Frau Muster", inv.ContactPerson);
        Assert.Equal("Format\n50x30", inv.Lines[0].Description);
        Assert.Equal("Etiketten", inv.Lines[0].Name);
        Assert.False(vm.HasIssues, string.Join("; ", vm.Issues));
    }

    [Fact]
    public void Editor_HugeAmount_ShowsIssue_InsteadOfException()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].Quantity = "99999999999999999999";
        vm.Lines[0].Price = "99999999999999999999";

        Assert.Contains(InvoiceEditorViewModel.AmountTooLarge, vm.Issues);
        Assert.NotEqual("Bereit zum Finalisieren", vm.StatusText);
        Assert.Empty(vm.Totals);

        // Speichern/Finalisieren: Meldung statt OverflowException im Repository
        Assert.False(vm.TrySave());
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Speichern nicht möglich") && m.Contains("Betrag zu groß"));
        vm.FinalizeInvoiceCommand.Execute(null);
        Assert.Null(vm.InvoiceId);

        vm.Lines[0].Quantity = "1";
        vm.Lines[0].Price = "1";
        Assert.False(vm.HasIssues, string.Join("; ", vm.Issues));
    }

    [Fact]
    public void Editor_LayoutOverlap_IsShown_AndBlocksFinalize()
    {
        // Rechnungsinhalt beginnt im Informationsblock
        _services.Workflow.SaveLayout(_senderId, LayoutConfig.Default with { Body = LayoutConfig.Default.Body with { Y = 55 } });
        var vm = NewEditor();
        FillValid(vm);
        Assert.Equal("Bereit zum Finalisieren", vm.StatusText); // Vorschau noch nicht gerendert

        var preview = vm.RenderPreview(writeFile: false)!;
        Assert.Null(preview.Path);
        vm.ApplyLayoutProblems(preview.LayoutProblems);
        Assert.Contains(vm.Issues, i => i.Contains("Informationsblock"));
        Assert.NotEqual("Bereit zum Finalisieren", vm.StatusText);

        // Prüfung bleibt beim Tippen erhalten (Issues werden bei jeder Änderung neu aufgebaut)
        vm.OrderNumber = "B-1";
        Assert.Contains(vm.Issues, i => i.Contains("Informationsblock"));
    }

    [Fact]
    public void Editor_Finalize_ChecksLayout_EvenWithoutPreview()
    {
        _services.Workflow.SaveLayout(_senderId, LayoutConfig.Default with { Body = LayoutConfig.Default.Body with { Y = 55 } });
        var vm = NewEditor();
        FillValid(vm);

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Rechnung RE-1 kann noch nicht finalisiert werden") && m.Contains("Informationsblock"));
        Assert.Equal(InvoiceStatus.Draft, _services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void Editor_Overflow_IsShownFromPreview()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.FreeText = string.Join("\n", Enumerable.Repeat("Langer Freitext, der die Seite sprengt.", 80));
        vm.ApplyLayoutProblems(vm.RenderPreview(writeFile: false)!.LayoutProblems);
        Assert.Contains(vm.Issues, i => i.Contains("unteren Rand"));

        vm.FreeText = "";
        vm.ApplyLayoutProblems(vm.RenderPreview(writeFile: false)!.LayoutProblems);
        Assert.False(vm.HasIssues, string.Join("; ", vm.Issues));
    }

    // ------------------------------------------------------------------ R2: Fehler der Vorschau sichtbar

    /// <summary>Editor mit defektem Briefbogen (an der Prüfung beim Hochladen vorbei gespeichert).</summary>
    private InvoiceEditorViewModel EditorWithBrokenTemplate()
    {
        _services.Senders.SetTemplate(_senderId, "kaputt.pdf", "kein PDF"u8.ToArray());
        var vm = NewEditor();
        FillValid(vm);
        return vm;
    }

    [Fact]
    public void Editor_Finalize_BrokenTemplate_ShowsPreviewIssue_SaveStillWorks()
    {
        var vm = EditorWithBrokenTemplate();

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Contains(vm.Issues, i => i.StartsWith(InvoiceEditorViewModel.PreviewFailedPrefix));
        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Rechnung RE-1 kann noch nicht finalisiert werden")
                                           && m.Contains(InvoiceEditorViewModel.PreviewFailedPrefix));
        Assert.Equal(InvoiceStatus.Draft, _services.Invoices.Get(vm.InvoiceId!.Value)!.Status); // gespeichert, nicht finalisiert
        Assert.True(vm.TrySave());

        // Briefbogen entfernt → nächste Vorschau gelingt, die Meldung verschwindet
        _services.Senders.RemoveTemplate(_senderId);
        vm.SelectedSender = null;
        vm.SelectedSender = vm.Senders.Single(s => s.Id == _senderId);
        vm.ApplyLayoutProblems(vm.RenderPreview(writeFile: false)!.LayoutProblems);
        Assert.DoesNotContain(vm.Issues, i => i.StartsWith(InvoiceEditorViewModel.PreviewFailedPrefix));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Editor_Finalize_TruncatedTemplate_ShowsPreviewIssue(int fraction)
    {
        // abgeschnittene, echte PDF: Lesefehler (ggf. IOException) dürfen nicht als Temp-Datei-Problem verschluckt werden
        var pdf = TestTemplates.Create("rgb_sauber");
        _services.Senders.SetTemplate(_senderId, "halb.pdf", pdf[..(pdf.Length / fraction)]);
        var vm = NewEditor();
        FillValid(vm);

        vm.FinalizeInvoiceCommand.Execute(null);

        Assert.Contains(vm.Issues, i => i.StartsWith(InvoiceEditorViewModel.PreviewFailedPrefix));
        Assert.Equal(InvoiceStatus.Draft, _services.Invoices.Get(vm.InvoiceId!.Value)!.Status);
    }

    [Fact]
    public void Editor_OpenPreviewExternal_BrokenTemplate_ShowsMessage()
    {
        var vm = EditorWithBrokenTemplate();

        vm.OpenPreviewExternalCommand.Execute(null);

        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: " + InvoiceEditorViewModel.PreviewFailedPrefix));
        Assert.Contains(vm.Issues, i => i.StartsWith(InvoiceEditorViewModel.PreviewFailedPrefix));
        Assert.Empty(_ui.OpenedFiles);
    }

    [Fact]
    public void Editor_OpenPreviewExternal_HugeAmount_ShowsAmountMessage()
    {
        var vm = NewEditor();
        FillValid(vm);
        vm.Lines[0].Quantity = "99999999999999999999";
        vm.Lines[0].Price = "99999999999999999999";

        vm.OpenPreviewExternalCommand.Execute(null);

        Assert.Contains(_ui.Messages, m => m == "ERROR: " + InvoiceEditorViewModel.PreviewFailedPrefix + InvoiceEditorViewModel.AmountTooLarge);
        Assert.Single(vm.Issues, InvoiceEditorViewModel.AmountTooLarge); // keine zweite Meldung über die Vorschau
    }

    [Fact]
    public void Editor_OpenPreviewExternal_OpenFails_ShowsMessage()
    {
        var vm = NewEditor();
        FillValid(vm);
        _ui.FailOpenFile = true;

        vm.OpenPreviewExternalCommand.Execute(null);

        Assert.Contains(_ui.Messages, m => m.StartsWith("ERROR: Die Vorschau konnte nicht geöffnet werden"));
    }

    // ------------------------------------------------------------------ Phase 5b: Kundenwechsel

    private (Recipient A, Recipient B) TwoRecipients()
    {
        Recipient Make(string name, string contact) => new()
        {
            Address = new Address { Name = name, Street = "Weg 1", Postcode = "12345", City = "Stadt" },
            DefaultContact = contact,
        };
        var a = _services.Recipients.Insert(Make("Kunde A", "Herr A"));
        var b = _services.Recipients.Insert(Make("Kunde B", "Frau B"));
        return (_services.Recipients.Get(a)!, _services.Recipients.Get(b)!);
    }

    [Fact]
    public void Editor_RecipientChange_ReplacesDefaultContact_AndResetsDelivery()
    {
        TwoRecipients();
        var vm = NewEditor();
        vm.SelectedRecipient = vm.Recipients.Single(r => r.Address.Name == "Kunde A");
        Assert.Equal("Herr A", vm.ContactPerson);
        vm.HasDeliveryAddress = true;
        vm.DeliveryName = "Lager A";
        vm.DeliveryCity = "Lagerstadt";
        vm.DeliveryCountry = "AT";

        vm.SelectedRecipient = vm.Recipients.Single(r => r.Address.Name == "Kunde B");
        Assert.Equal("Kunde B", vm.RecipientName);
        Assert.Equal("Frau B", vm.ContactPerson);
        Assert.False(vm.HasDeliveryAddress);
        Assert.Equal("", vm.DeliveryName);
        Assert.Equal("", vm.DeliveryCity);
        Assert.Equal("DE", vm.DeliveryCountry);
    }

    [Fact]
    public void Editor_RecipientChange_KeepsOwnContact()
    {
        TwoRecipients();
        var vm = NewEditor();
        vm.SelectedRecipient = vm.Recipients.Single(r => r.Address.Name == "Kunde A");
        vm.ContactPerson = "Einkauf, Frau X";

        vm.SelectedRecipient = vm.Recipients.Single(r => r.Address.Name == "Kunde B");
        Assert.Equal("Einkauf, Frau X", vm.ContactPerson);
    }

    [Fact]
    public void Editor_RecipientChange_AfterLoadingDraft_UsesStoredRecipient()
    {
        var (a, _) = TwoRecipients();
        var id = _services.Invoices.CreateDraft(Samples.All().First().Invoice with
        {
            SenderId = _senderId, RecipientId = a.Id, Recipient = a, ContactPerson = "Herr A",
            DeliveryAddress = new Address { Name = "Lager A", Street = "Hof 2", Postcode = "11111", City = "Lagerstadt" },
        });
        var vm = new InvoiceEditorViewModel(_services, _ui, _services.Invoices.Get(id));
        Assert.True(vm.HasDeliveryAddress);

        vm.SelectedRecipient = vm.Recipients.Single(r => r.Address.Name == "Kunde B");
        Assert.Equal("Frau B", vm.ContactPerson);
        Assert.False(vm.HasDeliveryAddress);
    }

    // ------------------------------------------------------------------ Phase 5b: Stammdaten

    [Fact]
    public void Recipients_Save_CleansControlCharacters()
    {
        var vm = new RecipientsViewModel(_services, _ui);
        vm.NewCommand.Execute(null);
        vm.Name = "Kunde\vAbteilung";
        vm.Street = "Weg\t1";
        vm.DefaultContact = "Frau\u0001 X";
        vm.SaveCommand.Execute(null);

        var stored = _services.Recipients.Search(null).Single();
        Assert.Equal("Kunde\nAbteilung", stored.Address.Name);
        Assert.Equal("Weg 1", stored.Address.Street);
        Assert.Equal("Frau X", stored.DefaultContact);
    }

    [Fact]
    public void MasterData_Save_ValidatesAndNormalizesVatId()
    {
        var vm = new RecipientsViewModel(_services, _ui);
        vm.NewCommand.Execute(null);
        vm.Name = "Kunde AG"; vm.Street = "Weg 1"; vm.Postcode = "12345"; vm.City = "Ort"; vm.CountryCode = "AT";
        vm.VatId = "123456789";
        vm.SaveCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.Contains("USt-IdNr. ist ungültig"));
        Assert.Empty(_services.Recipients.Search(null));

        vm.VatId = "at u12 345 678";
        vm.SaveCommand.Execute(null);
        Assert.Equal("ATU12345678", _services.Recipients.Search(null).Single().VatId);

        var page = new SendersViewModel(_services, _ui);
        page.NewCommand.Execute(null);
        page.ShortName = "Service"; page.Name = "Muster Service GmbH";
        page.Iban = "DE89 3704 0044 0532 0130 00";
        page.VatId = "888888888";
        var before = _services.Senders.List().Count;
        page.SaveCommand.Execute(null);
        Assert.Equal(before, _services.Senders.List().Count);
    }

    [Fact]
    public void Senders_Save_RejectsDuplicateAndTooLongShortName()
    {
        var existing = _services.Senders.List().First().ShortName;
        var page = new SendersViewModel(_services, _ui);
        page.NewCommand.Execute(null);
        page.Name = "Muster Service GmbH";
        page.VatId = "DE888888888";
        page.Iban = "DE89 3704 0044 0532 0130 00";
        var before = _services.Senders.List().Count;

        page.ShortName = existing.ToUpperInvariant();
        page.SaveCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.Contains("schon von einer anderen Absendefirma"));

        page.ShortName = new string('x', SenderRules.MaxShortNameLength + 1);
        page.SaveCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.Contains("zu lang"));
        Assert.Equal(before, _services.Senders.List().Count);
    }

    // ------------------------------------------------------------------ Hauptliste

    [Fact]
    public void Main_ListFiltersAndActions()
    {
        var a = _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-A" });
        Assert.True(_services.Workflow.Finalize(a).Success);
        _services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = _senderId, Number = "RE-B" });

        var main = new MainViewModel(_services, _ui);
        Assert.Equal(2, main.Invoices.Count);

        main.StatusFilter = main.StatusOptions.Single(o => o.Value == InvoiceStatus.Draft);
        Assert.Equal("RE-B", Assert.Single(main.Invoices).Number);

        main.StatusFilter = main.StatusOptions[0];
        main.Selected = main.Invoices.Single(r => r.Number == "RE-A");
        Assert.True(main.MarkSentCommand.CanExecute(null));
        Assert.False(main.DeleteDraftCommand.CanExecute(null));
        main.MarkSentCommand.Execute(null);
        Assert.Equal("Versendet", main.Invoices.Single(r => r.Number == "RE-A").Status);

        main.Selected = main.Invoices.Single(r => r.Number == "RE-A");
        main.CorrectionCommand.Execute(null);
        var editor = Assert.Single(_ui.OpenedEditors);
        Assert.True(editor.IsCorrection);
        Assert.Equal("RE-A", editor.CorrectedInvoiceNumber);
        Assert.Equal(3, main.Invoices.Count);

        main.Search = "RE-B";
        Assert.Single(main.Invoices);
    }

    [Fact]
    public void Main_New_WithoutSenders_ShowsHint()
    {
        var empty = new AppServices(new AppSettings { DataDirectory = Path.Combine(_dir, "leer") });
        new MainViewModel(empty, _ui).NewCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.Contains("Absendefirmen"));
        Assert.Empty(_ui.OpenedEditors);
    }

    [Fact]
    public void Senders_Save_ValidatesIban()
    {
        var page = new SendersViewModel(_services, _ui);
        page.NewCommand.Execute(null);
        page.ShortName = "Service";
        page.Name = "Muster Service GmbH";
        page.VatId = "DE888888888";
        page.Iban = "DE00 1234";
        page.SaveCommand.Execute(null);
        Assert.Contains(_ui.Messages, m => m.Contains("IBAN"));
        Assert.Single(_services.Senders.List());

        page.Iban = "DE89 3704 0044 0532 0130 00";
        page.SaveCommand.Execute(null);
        Assert.Equal(2, _services.Senders.List().Count);
    }
}

public sealed class StartupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ferdinand-start-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void SessionLock_SecondSessionIsBlocked_UntilFirstEnds()
    {
        Assert.True(SessionLock.TryAcquire(_dir, out var first, out _));
        Assert.False(SessionLock.TryAcquire(_dir, out var second, out var holder));
        Assert.Null(second);
        Assert.Equal(Environment.UserName, holder!.User);

        first!.Dispose();
        Assert.True(SessionLock.TryAcquire(_dir, out var third, out _));
        third!.Dispose();
    }

    [Fact]
    public void Settings_CommonFile_AppliesToAllUsers_ButAppFileWins()
    {
        var app = Path.Combine(_dir, "app");
        var common = Path.Combine(_dir, "common");
        Directory.CreateDirectory(app);
        Directory.CreateDirectory(common);
        var store = new SettingsStore(app, Path.Combine(_dir, "user"), common);
        store.Save(new AppSettings { DataDirectory = @"\\server\user" });

        File.WriteAllText(Path.Combine(common, "ferdinand.settings.json"), """{ "DataDirectory": "\\\\server\\alle" }""");
        Assert.Equal(@"\\server\alle", store.Load().DataDirectory);

        File.WriteAllText(Path.Combine(app, "ferdinand.settings.json"), """{ "DataDirectory": "\\\\server\\programm" }""");
        Assert.Equal(@"\\server\programm", store.Load().DataDirectory);
    }

    [Fact]
    public void Settings_MachineFileWins_SaveGoesToUserFile()
    {
        var app = Path.Combine(_dir, "app");
        var user = Path.Combine(_dir, "user");
        Directory.CreateDirectory(app);
        var store = new SettingsStore(app, user, Path.Combine(_dir, "common"));
        Assert.False(store.Load().IsConfigured);

        store.Save(new AppSettings { DataDirectory = @"\\server\user" });
        Assert.Equal(@"\\server\user", store.Load().DataDirectory);

        File.WriteAllText(Path.Combine(app, "ferdinand.settings.json"), """{ "DataDirectory": "\\\\server\\zentral" }""");
        Assert.Equal(@"\\server\zentral", store.Load().DataDirectory);
        Assert.Equal(Path.Combine(@"\\server\zentral", "Ablage"), store.Load().EffectiveArchiveDirectory);
    }
}
