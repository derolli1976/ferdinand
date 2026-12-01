using Ferdinand.Data;

namespace Ferdinand.App.ViewModels;

/// <summary>Ein Eintrag der Bearbeitungshistorie für die Anzeige.</summary>
public sealed record HistoryItem(string Time, string User, string? Machine, string Action, IReadOnlyList<string> Changes)
{
    /// <summary>Benutzer mit Rechner, z. B. „DOMÄNE\mmuster (TS-CLIENT-7)“.</summary>
    public string Who => Machine is { Length: > 0 } m ? $"{User} ({m})" : User;
    public bool HasChanges => Changes.Count > 0;
}

/// <summary>
/// „Zuletzt bearbeitet von …“ und die Bearbeitungshistorie eines Datensatzes (Rechnungsmaske, Absendefirmen,
/// Empfänger): neueste Einträge zuerst, Änderungen als „Feld: alt → neu“.
/// </summary>
public sealed class HistoryViewModel
{
    /// <summary>Noch nicht gespeicherter Datensatz.</summary>
    public static HistoryViewModel Unsaved { get; } = new([], "Noch nicht gespeichert.", "Noch keine Einträge – erst nach dem Speichern.");

    private HistoryViewModel(IReadOnlyList<HistoryItem> items, string lastEdited, string emptyText)
    {
        Items = items;
        LastEdited = lastEdited;
        EmptyText = emptyText;
    }

    /// <summary>Lädt die Historie; <paramref name="id"/> <c>null</c> = noch nicht gespeichert.</summary>
    /// <param name="senderName">Löst die Id einer Absendefirma in Änderungen auf (Kurzname).</param>
    /// <param name="offer">Historie eines Angebots (Texte „erstellt“, „Angebotsnummer“ …).</param>
    public static HistoryViewModel Load(AuditRepository audit, AuditEntity entity, long? id, Func<long, string?>? senderName = null,
        bool offer = false)
    {
        if (id is not { } existing) return Unsaved;
        return From(audit.ForEntity(entity, existing), senderName, offer);
    }

    /// <summary>Aus schon gelesenen Einträgen (älteste zuerst).</summary>
    public static HistoryViewModel From(IReadOnlyList<AuditEntry> entries, Func<long, string?>? senderName = null, bool offer = false)
    {
        var items = entries.Reverse()
            .Select(e => new HistoryItem(AuditTexts.Time(e.At), e.UserName, e.Machine, AuditTexts.Action(e.Action, offer),
                e.Changes.Select(c => AuditTexts.Change(c, senderName, offer)).ToList()))
            .ToList();
        return items.Count == 0
            ? new HistoryViewModel(items, "Keine Angaben – vor Einführung des Protokolls angelegt.",
                "Keine Einträge – vor Einführung des Protokolls angelegt.")
            : new HistoryViewModel(items, $"Zuletzt bearbeitet von {items[0].User} am {items[0].Time}", "");
    }

    public IReadOnlyList<HistoryItem> Items { get; }
    public string LastEdited { get; }
    public string EmptyText { get; }
    public bool IsEmpty => Items.Count == 0;
    public string Header => $"Bearbeitungshistorie ({Items.Count} {(Items.Count == 1 ? "Eintrag" : "Einträge")})";
}
