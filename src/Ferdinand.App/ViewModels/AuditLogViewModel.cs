using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Data;
using Ferdinand.Output.Lists;

namespace Ferdinand.App.ViewModels;

/// <summary>Zeile im Fenster „Protokoll“.</summary>
public sealed record AuditLogRow(AuditEntry Entry, string Time, string Entity, string Action, IReadOnlyList<string> Changes)
{
    public string User => Entry.UserName;
    public string? Machine => Entry.Machine;
    public string Label => Entry.Label ?? "";
    /// <summary>Änderungen in einer Zeile (Liste); vollständig unten im Fenster.</summary>
    public string Summary => Changes.Count switch
    {
        0 => "",
        1 => OneLine(Changes[0]),
        _ => $"{OneLine(Changes[0])} (+{Changes.Count - 1} weitere)",
    };

    private static string OneLine(string text) => text.ReplaceLineEndings(" / ");
}

/// <summary>
/// Fenster „Datei → Protokoll“: das gesamte Bearbeitungsprotokoll mit Filtern (Zeitraum, Benutzer, Art, Text), neueste
/// Einträge zuerst, Änderungen des markierten Eintrags und Excel-Export der gefilterten Einträge. Nur lesend, ohne PIN.
/// </summary>
public sealed partial class AuditLogViewModel : ObservableObject
{
    /// <summary>Höchstzahl angezeigter bzw. exportierter Einträge.</summary>
    public const int Limit = 5000;

    private readonly AppServices _services;
    private readonly IUiService _ui;
    private readonly Dictionary<long, string> _senderNames;

    public AuditLogViewModel(AppServices services, IUiService ui, DateTime? today = null)
    {
        _services = services;
        _ui = ui;
        _senderNames = services.Senders.List().ToDictionary(s => s.Id, s => s.ShortName);
        var day = (today ?? DateTime.Today).Date;
        _from = day.AddDays(-30);
        _to = day;
        UserOptions = [new(null, "Alle Benutzer"), .. services.Audit.Users().Select(u => new Option<string?>(u, u))];
        _user = UserOptions[0];
        EntityOptions =
        [
            new(null, "Alle"),
            .. Enum.GetValues<AuditEntity>().Select(e => new Option<AuditEntity?>(e,
                e == AuditEntity.Invoice ? "Rechnung oder Angebot" : AuditTexts.Entity(e))),
        ];
        _entity = EntityOptions[0];
        Load();
    }

    [ObservableProperty] private DateTime? _from;
    [ObservableProperty] private DateTime? _to;
    [ObservableProperty] private Option<string?> _user;
    [ObservableProperty] private Option<AuditEntity?> _entity;
    [ObservableProperty] private string _text = "";
    [ObservableProperty] private AuditLogRow? _selected;
    [ObservableProperty] private string _countText = "";

    public IReadOnlyList<Option<string?>> UserOptions { get; }
    public IReadOnlyList<Option<AuditEntity?>> EntityOptions { get; }
    public ObservableCollection<AuditLogRow> Entries { get; } = [];

    partial void OnFromChanged(DateTime? value) => Load();
    partial void OnToChanged(DateTime? value) => Load();
    partial void OnUserChanged(Option<string?> value) => Load();
    partial void OnEntityChanged(Option<AuditEntity?> value) => Load();
    partial void OnTextChanged(string value) => Load();

    /// <summary>Aktueller Filter; „bis“ schließt den ganzen Tag ein.</summary>
    internal AuditFilter Filter => new(
        From is { } from ? new DateTimeOffset(from.Date) : null,
        To is { } to ? new DateTimeOffset(to.Date.AddDays(1)) : null,
        User?.Value, Entity?.Value, string.IsNullOrWhiteSpace(Text) ? null : Text.Trim());

    [RelayCommand]
    private void Load()
    {
        var entries = _services.Audit.Search(Filter, Limit);
        var offers = _services.Invoices.OfferIds();
        Entries.Clear();
        foreach (var e in entries)
        {
            var offer = IsOffer(e, offers);
            Entries.Add(new AuditLogRow(e, AuditTexts.Time(e.At), AuditTexts.Entity(e.Entity, offer), AuditTexts.Action(e.Action, offer),
                e.Changes.Select(c => AuditTexts.Change(c, SenderName, offer)).ToList()));
        }
        Selected = Entries.FirstOrDefault();
        CountText = entries.Count >= Limit
            ? $"Die neuesten {Limit:N0} Einträge – bitte den Zeitraum eingrenzen."
            : entries.Count == 1 ? "1 Eintrag" : $"{entries.Count:N0} Einträge";
    }

    private string? SenderName(long id) => _senderNames.GetValueOrDefault(id);

    /// <summary>
    /// Eintrag zu einem Angebot: die Belegart in der Datenbank, bei gelöschten Angebotsentwürfen die Belegart im Eintrag
    /// selbst (Anlegen und Löschen führen alle Felder).
    /// </summary>
    private static bool IsOffer(AuditEntry e, IReadOnlySet<long> offers) =>
        e.Entity == AuditEntity.Invoice && (e.EntityId is { } id && offers.Contains(id)
            || e.Changes.Any(c => c.Field == "DocumentType" && (c.New ?? c.Old) == nameof(Core.Model.DocumentType.Offer)));

    /// <summary>Gefilterte Einträge als Excel-Datei.</summary>
    [RelayCommand]
    private void ExportExcel()
    {
        var path = _ui.PickSaveFile("Protokoll als Excel exportieren", "Excel-Arbeitsmappe (*.xlsx)|*.xlsx",
            $"Protokoll {DateTime.Now:yyyy-MM-dd}.xlsx");
        if (path is null) return;
        var lines = Entries.Select(r => new AuditLogLine(r.Entry.At.LocalDateTime, r.User, r.Machine, r.Entity, r.Entry.Label, r.Action,
            string.Join("\n", r.Changes))).ToList();
        var range = $"{(From is { } f ? De.Date(DateOnly.FromDateTime(f)) : "Anfang")} – {(To is { } t ? De.Date(DateOnly.FromDateTime(t)) : "heute")}";
        var subtitle = $"{range} · {User?.Label} · {Entity?.Label}" + (string.IsNullOrWhiteSpace(Text) ? "" : $" · „{Text.Trim()}“")
                       + $" · Stand: {DateTime.Now.ToString("dd.MM.yyyy HH:mm", De.Culture)} Uhr";
        try
        {
            File.WriteAllBytes(path, AuditLogExcel.Create(lines, "Bearbeitungsprotokoll", subtitle));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ui.Error($"Die Datei konnte nicht gespeichert werden (ist sie noch geöffnet?):\n{path}\n\n{ex.Message}");
            return;
        }
        if (_ui.Confirm($"Gespeichert:\n{path}\n\nDatei jetzt öffnen?"))
        {
            try { _ui.OpenFile(path); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { _ui.Error($"Die Datei konnte nicht geöffnet werden: {ex.Message}"); }
        }
    }
}
