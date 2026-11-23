namespace Ferdinand.Core.Model;

/// <summary>
/// Mengeneinheit, wie sie in der Eingabemaske gewählt wird.
/// </summary>
/// <param name="Key">Interner, stabiler Schlüssel (wird gespeichert).</param>
/// <param name="Label">Anzeige auf der Rechnung.</param>
/// <param name="UneceCode">Einheitencode nach UN/ECE Rec. 20 für das XML.</param>
/// <param name="Factor">
/// Anzahl abgerechneter UN/ECE-Einheiten je erfasster Einheit.
/// Beispiel „1000 Stück“: Menge 25 → 25 000 Stück (H87), Preis gilt je 1000 (BT-149 = 1000).
/// </param>
public sealed record UnitOfMeasure(string Key, string Label, string UneceCode, decimal Factor);

public static class Units
{
    public static readonly UnitOfMeasure Piece = new("STK", "Stk", "H87", 1m);
    public static readonly UnitOfMeasure Thousand = new("TSD", "Tsd. Stk", "H87", 1000m);
    public static readonly UnitOfMeasure Hour = new("STD", "Std", "HUR", 1m);
    public static readonly UnitOfMeasure Day = new("TAG", "Tag", "DAY", 1m);
    public static readonly UnitOfMeasure Kilogram = new("KG", "kg", "KGM", 1m);
    public static readonly UnitOfMeasure Meter = new("M", "m", "MTR", 1m);
    public static readonly UnitOfMeasure SquareMeter = new("M2", "m²", "MTK", 1m);
    public static readonly UnitOfMeasure Liter = new("L", "l", "LTR", 1m);
    public static readonly UnitOfMeasure LumpSum = new("PAU", "pauschal", "LS", 1m);

    public static IReadOnlyList<UnitOfMeasure> All { get; } =
        [Piece, Thousand, Hour, Day, Kilogram, Meter, SquareMeter, Liter, LumpSum];

    public static UnitOfMeasure? Find(string? key) => All.FirstOrDefault(u => u.Key == key);

    public static UnitOfMeasure Get(string key) =>
        Find(key) ?? throw new ArgumentException($"Unbekannte Einheit '{key}'.", nameof(key));
}
