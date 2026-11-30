using Ferdinand.Core.Model;

namespace Ferdinand.App.ViewModels;

/// <summary>Eintrag einer Auswahlliste: Wert und angezeigter Text.</summary>
public sealed record Option<T>(T Value, string Label);

/// <summary>
/// Statusfilter der Rechnungsliste: Status, bei Entwürfen wahlweise der Prüfstatus, bei erstellten Angeboten wahlweise
/// deren Stand (angenommen, abgelehnt, abgerechnet).
/// </summary>
public sealed record StatusChoice(InvoiceStatus? Status, ReviewStatus? Review = null, Ferdinand.Data.OfferListState? Offer = null);

/// <summary>
/// Eintrag der Empfängerauswahl in der Rechnungsliste: angezeigt „Kundennummer – Name“, Tastatursuche über den Namen
/// (<see cref="Name"/>, <c>TextSearch.TextPath</c>).
/// </summary>
public sealed record RecipientFilterOption(long? Value, string Label, string Name)
{
    public static RecipientFilterOption All { get; } = new(null, "Alle Empfänger", "");

    /// <summary>Für Bildschirmleser (UI Automation liest den Eintrag über <c>ToString</c>).</summary>
    public override string ToString() => Label;

    public static RecipientFilterOption From(Ferdinand.Core.Model.Recipient r) =>
        new(r.Id, string.IsNullOrWhiteSpace(r.CustomerNumber) ? r.Address.Name : $"{r.CustomerNumber} – {r.Address.Name}", r.Address.Name);
}
