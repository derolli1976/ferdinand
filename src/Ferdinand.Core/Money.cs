namespace Ferdinand.Core;

/// <summary>Kaufmännische Rundung und Hilfen für Dezimalstellen.</summary>
public static class Money
{
    public static decimal Round2(decimal value) => Round(value, 2);

    public static decimal Round(decimal value, int decimals) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero);

    /// <summary>Anzahl signifikanter Nachkommastellen (1,2300 → 2).</summary>
    public static int DecimalPlaces(decimal value)
    {
        value = Math.Abs(value);
        int places = 0;
        while (value != Math.Truncate(value))
        {
            value *= 10m;
            places++;
        }
        return places;
    }
}
