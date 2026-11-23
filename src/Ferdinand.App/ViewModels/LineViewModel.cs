using CommunityToolkit.Mvvm.ComponentModel;
using Ferdinand.App.Services;
using Ferdinand.Core.Model;
using Ferdinand.Data;

namespace Ferdinand.App.ViewModels;

/// <summary>Ein Positionsplatz der Maske (1–3). Leere Plätze werden ignoriert.</summary>
public sealed partial class LineViewModel : ObservableObject
{
    public LineViewModel(int position) => Position = position;

    public int Position { get; }

    public string Header => $"Position {Position}";

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Description { get; set; } = "";
    [ObservableProperty] public partial string Quantity { get; set; } = "";
    [ObservableProperty] public partial string UnitKey { get; set; } = Units.Piece.Key;
    [ObservableProperty] public partial string GrossPrice { get; set; } = "";
    [ObservableProperty] public partial TaxCategory TaxCategory { get; set; } = TaxCategory.S;
    [ObservableProperty] public partial string TaxRate { get; set; } = "19";
    [ObservableProperty] public partial string ExemptionReason { get; set; } = "";
    /// <summary>Berechneter Positionswert (brutto), vom Editor gesetzt.</summary>
    [ObservableProperty] public partial string LineTotal { get; set; } = "";

    /// <summary>Auswahl aus früheren Positionen; wird sofort übernommen und zurückgesetzt.</summary>
    [ObservableProperty] public partial LineSuggestion? Suggestion { get; set; }

    partial void OnSuggestionChanged(LineSuggestion? value)
    {
        if (value is null) return;
        Apply(value);
        Suggestion = null;
    }

    public bool IsTaxable => TaxCategory == TaxCategory.S;

    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Description) &&
        string.IsNullOrWhiteSpace(Quantity) && string.IsNullOrWhiteSpace(GrossPrice);

    partial void OnTaxCategoryChanged(TaxCategory oldValue, TaxCategory newValue)
    {
        OnPropertyChanged(nameof(IsTaxable));
        // Steuersatz und Vorbelegung des Hinweistextes anpassen; eigene Texte nicht überschreiben
        TaxRate = newValue == TaxCategory.S ? (TaxRate is "0" or "" ? "19" : TaxRate) : "0";
        if (string.IsNullOrWhiteSpace(ExemptionReason) || ExemptionReason == TaxTexts.DefaultExemptionReason(oldValue))
            ExemptionReason = TaxTexts.DefaultExemptionReason(newValue) ?? "";
    }

    /// <summary>Wandelt den Platz in eine Position; Eingabefehler landen in <paramref name="errors"/>.</summary>
    public InvoiceLine? ToModel(List<string> errors)
    {
        if (IsEmpty) return null;
        var label = $"Position {Position}";
        if (!De.TryDecimal(Quantity, out var qty)) errors.Add(De.InvalidNumber($"{label}: Menge", Quantity));
        if (!De.TryDecimal(GrossPrice, out var price)) errors.Add(De.InvalidNumber($"{label}: Einzelpreis", GrossPrice));
        decimal rate = 0m;
        if (TaxCategory == TaxCategory.S && !De.TryDecimal(TaxRate, out rate)) errors.Add(De.InvalidNumber($"{label}: Steuersatz", TaxRate));

        // Steuerzeichen (z. B. aus Word kopiert) still bereinigen – sie sind im XML nicht zulässig
        var description = TextCleaner.Clean(Description) ?? "";
        return new InvoiceLine
        {
            Name = (TextCleaner.Clean(Name) ?? "").Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.TrimEnd(),
            Quantity = qty,
            UnitKey = UnitKey,
            GrossUnitPrice = price,
            TaxCategory = TaxCategory,
            TaxRate = TaxCategory == TaxCategory.S ? rate : 0m,
            ExemptionReason = TaxCategory == TaxCategory.S ? null : (TextCleaner.Clean(ExemptionReason) ?? "").Trim(),
        };
    }

    public void Load(InvoiceLine line)
    {
        Name = line.Name;
        Description = line.Description ?? "";
        Quantity = De.Number(line.Quantity);
        UnitKey = line.UnitKey;
        GrossPrice = De.Price(line.GrossUnitPrice);
        TaxCategory = line.TaxCategory;
        TaxRate = De.Number(line.TaxRate);
        ExemptionReason = line.ExemptionReason ?? "";
    }

    /// <summary>Übernimmt eine früher verwendete Position (Menge bleibt erhalten bzw. 1).</summary>
    public void Apply(LineSuggestion s)
    {
        Name = s.Name;
        Description = s.Description ?? "";
        UnitKey = s.UnitKey;
        GrossPrice = De.Price(s.GrossUnitPrice);
        TaxCategory = s.TaxCategory;
        TaxRate = De.Number(s.TaxRate);
        ExemptionReason = s.ExemptionReason ?? "";
        if (string.IsNullOrWhiteSpace(Quantity)) Quantity = "1";
    }

    public void Clear()
    {
        Name = Description = Quantity = GrossPrice = ExemptionReason = LineTotal = "";
        UnitKey = Units.Piece.Key;
        TaxCategory = TaxCategory.S;
        TaxRate = "19";
    }
}
