using CommunityToolkit.Mvvm.ComponentModel;
using Ferdinand.Core.Model;
using Ferdinand.Output.Layout;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Eine Beschriftung im Layout-Editor: Bezeichnung, Vorgabetext und eingegebener Text. Ein Text gleich der Vorgabe wird
/// nicht gespeichert (<c>null</c>), damit spätere Änderungen der Vorgabe wirken.
/// </summary>
public sealed partial class LabelRow(string key, string name, string defaultText, string? hint = null) : ObservableObject
{
    public string Key { get; } = key;
    public string Name { get; } = name;
    public string Default { get; } = defaultText;
    /// <summary>Erläuterung als Tooltip.</summary>
    public string ToolTip { get; } = hint is null ? $"Vorgabe: „{defaultText}“" : $"Vorgabe: „{defaultText}“\n{hint}";

    [ObservableProperty] public partial string Text { get; set; } = defaultText;

    private string? Value => Text == Default ? null : Text;

    private const string Rate = "{Satz} steht für den Steuersatz.";

    /// <summary>Alle Beschriftungen in der Reihenfolge des Editors; die Vorgaben hängen von der Preisart ab.</summary>
    public static IEnumerable<LabelRow> All(PriceMode mode) =>
    [
        new(nameof(LayoutLabels.OrderNumber), "Bestellnummer", LayoutLabels.DefaultOrderNumber,
            "Auch in der Rechnungsmaske. Im XML bleibt es die Bestellnummer des Kunden (BT-13)."),
        new(nameof(LayoutLabels.BuyerReference), "Referenz", LayoutLabels.DefaultBuyerReference,
            "Auch in der Rechnungsmaske. Im XML bleibt es die Käuferreferenz (BT-10, bei Behörden die Leitweg-ID)."),
        new(nameof(LayoutLabels.ServiceDate), "Leistungsdatum", LayoutLabels.DefaultServiceDate, "Auch in der Rechnungsmaske."),
        new(nameof(LayoutLabels.SellerOrderReference), "Unsere Auftragsnr.", LayoutLabels.DefaultSellerOrderReference,
            "Eigene Auftrags-, Job- oder Vorgangsnummer. Auch in der Rechnungsmaske; im XML die Auftragsbestätigung (BT-14)."),
        new(nameof(LayoutLabels.OfferReference), "Unser Angebot", LayoutLabels.DefaultOfferReference,
            "Auf Rechnungen, die aus einem Angebot entstanden sind: die Nummer des Angebots."),
        new(nameof(LayoutLabels.SellerVatId), "Eigene USt-IdNr.", LayoutLabels.DefaultSellerVatId),
        new(nameof(LayoutLabels.ContactPrefix), "Zu Händen", LayoutLabels.DefaultContactPrefix,
            "Vor dem Ansprechpartner im Anschriftfeld; leer = nur der Name."),
        new(nameof(LayoutLabels.PositionHeader), "Spalte Position", LayoutLabels.DefaultPositionHeader),
        new(nameof(LayoutLabels.NameHeader), "Spalte Bezeichnung", LayoutLabels.DefaultNameHeader,
            "Leer = ohne Überschrift; die Überschrift der Position darf dann breiter sein."),
        new(nameof(LayoutLabels.QuantityHeader), "Spalte Menge", LayoutLabels.DefaultQuantityHeader),
        new(nameof(LayoutLabels.TaxHeader), "Spalte USt", LayoutLabels.DefaultTaxHeader),
        new(nameof(LayoutLabels.UnitPriceHeader), "Spalte Einzelpreis", PriceTexts.UnitPriceHeader(mode)),
        new(nameof(LayoutLabels.TotalHeader), "Spalte Gesamt", LayoutLabels.DefaultTotalHeader),
        new(nameof(LayoutLabels.GrandTotal), "Endbetrag", "Gesamtbetrag",
            Rate + " Gilt nur bei Rechnungen mit einem Steuersatz und ohne Rundungsdifferenz; Korrekturen und Stornos behalten ihre Bezeichnung."),
        new(nameof(LayoutLabels.NetTotal), "Nettobetrag", LayoutLabels.DefaultNetTotal),
        new(nameof(LayoutLabels.TaxLine), "Steuerzeile", mode == PriceMode.Net ? "zzgl. {Satz} % USt" : "darin enthalten {Satz} % USt", Rate),
    ];

    public static LayoutLabels ToLabels(IEnumerable<LabelRow> rows)
    {
        var v = rows.ToDictionary(r => r.Key, r => r.Value);
        return new LayoutLabels
        {
            OrderNumber = v[nameof(LayoutLabels.OrderNumber)],
            BuyerReference = v[nameof(LayoutLabels.BuyerReference)],
            ServiceDate = v[nameof(LayoutLabels.ServiceDate)],
            SellerOrderReference = v[nameof(LayoutLabels.SellerOrderReference)],
            OfferReference = v[nameof(LayoutLabels.OfferReference)],
            SellerVatId = v[nameof(LayoutLabels.SellerVatId)],
            ContactPrefix = v[nameof(LayoutLabels.ContactPrefix)],
            PositionHeader = v[nameof(LayoutLabels.PositionHeader)],
            NameHeader = v[nameof(LayoutLabels.NameHeader)],
            QuantityHeader = v[nameof(LayoutLabels.QuantityHeader)],
            TaxHeader = v[nameof(LayoutLabels.TaxHeader)],
            UnitPriceHeader = v[nameof(LayoutLabels.UnitPriceHeader)],
            TotalHeader = v[nameof(LayoutLabels.TotalHeader)],
            GrandTotal = v[nameof(LayoutLabels.GrandTotal)],
            NetTotal = v[nameof(LayoutLabels.NetTotal)],
            TaxLine = v[nameof(LayoutLabels.TaxLine)],
        };
    }

    public static void Apply(IEnumerable<LabelRow> rows, LayoutLabels labels)
    {
        foreach (var row in rows)
        {
            var value = row.Key switch
            {
                nameof(LayoutLabels.OrderNumber) => labels.OrderNumber,
                nameof(LayoutLabels.BuyerReference) => labels.BuyerReference,
                nameof(LayoutLabels.ServiceDate) => labels.ServiceDate,
                nameof(LayoutLabels.SellerOrderReference) => labels.SellerOrderReference,
                nameof(LayoutLabels.OfferReference) => labels.OfferReference,
                nameof(LayoutLabels.SellerVatId) => labels.SellerVatId,
                nameof(LayoutLabels.ContactPrefix) => labels.ContactPrefix,
                nameof(LayoutLabels.PositionHeader) => labels.PositionHeader,
                nameof(LayoutLabels.NameHeader) => labels.NameHeader,
                nameof(LayoutLabels.QuantityHeader) => labels.QuantityHeader,
                nameof(LayoutLabels.TaxHeader) => labels.TaxHeader,
                nameof(LayoutLabels.UnitPriceHeader) => labels.UnitPriceHeader,
                nameof(LayoutLabels.TotalHeader) => labels.TotalHeader,
                nameof(LayoutLabels.GrandTotal) => labels.GrandTotal,
                nameof(LayoutLabels.NetTotal) => labels.NetTotal,
                nameof(LayoutLabels.TaxLine) => labels.TaxLine,
                _ => throw new InvalidOperationException(row.Key),
            };
            row.Text = value ?? row.Default;
        }
    }
}
