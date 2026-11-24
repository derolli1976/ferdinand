namespace Ferdinand.Core.Model;

/// <summary>
/// Vorschlag einer neuen Rechnungsnummer, wenn die eingegebene schon vergeben ist (Rechnungsnummern werden von Hand
/// vergeben; im Mehrbenutzerbetrieb können zwei Personen dieselbe Nummer eintragen).
/// </summary>
public static class InvoiceNumbers
{
    /// <summary>Höchstzahl der Versuche in <see cref="Suggest"/> (danach kein Vorschlag).</summary>
    public const int MaxTries = 1000;

    /// <summary>
    /// Zählt die Ziffern am Ende der Nummer um eins hoch; Breite und führende Nullen bleiben erhalten, ein Übertrag
    /// verlängert die Zahl („RE-2026-041“ → „RE-2026-042“, „RE-099“ → „RE-100“, „RE-999“ → „RE-1000“).
    /// </summary>
    /// <returns>Nächste Nummer oder <c>null</c>, wenn die Nummer nicht auf Ziffern endet.</returns>
    public static string? Increment(string? number)
    {
        var text = (number ?? "").Trim();
        var end = text.Length;
        var start = end;
        while (start > 0 && char.IsAsciiDigit(text[start - 1])) start--;
        if (start == end) return null;

        // als Text rechnen: beliebig lange Ziffernfolgen ohne Zahlenüberlauf
        var digits = text[start..end].ToCharArray();
        var i = digits.Length - 1;
        while (i >= 0 && digits[i] == '9') digits[i--] = '0';
        if (i < 0) return text[..start] + "1" + new string(digits); // Übertrag über alle Stellen: 999 → 1000
        digits[i]++;
        return text[..start] + new string(digits);
    }

    /// <summary>
    /// Erste noch nicht vergebene Nummer nach <paramref name="number"/> (so oft hochgezählt, bis
    /// <paramref name="taken"/> <c>false</c> liefert).
    /// </summary>
    /// <returns>Vorschlag oder <c>null</c> ohne Ziffern am Ende bzw. nach <see cref="MaxTries"/> Versuchen.</returns>
    public static string? Suggest(string? number, Func<string, bool> taken)
    {
        var candidate = Increment(number);
        for (var tries = 0; candidate is not null && tries < MaxTries; tries++)
        {
            if (!taken(candidate)) return candidate;
            candidate = Increment(candidate);
        }
        return null;
    }
}
