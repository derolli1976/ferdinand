namespace ERechnung.Core.Model;

/// <summary>
/// Regeln zur Kundennummer: automatisch vergebene Nummern sind rein numerisch ab <see cref="First"/> (höchste
/// vorhandene Zahl + 1); eigene Nummern sind freier Text bis <see cref="MaxLength"/> Zeichen.
/// </summary>
public static class CustomerNumbers
{
    /// <summary>Erste automatisch vergebene Nummer.</summary>
    public const long First = 10001;

    /// <summary>Höchstlänge (passt einzeilig in den Infoblock der Rechnung).</summary>
    public const int MaxLength = 20;

    /// <summary>Nur Nummern bis zu dieser Länge zählen für die automatische Vergabe (kein Zahlenüberlauf).</summary>
    public const int MaxAutoDigits = 9;

    /// <summary>Bereinigt die Eingabe (Steuerzeichen, Leerraum); leer → <c>null</c> (= automatisch vergeben).</summary>
    public static string? Normalize(string? input)
    {
        var text = (TextCleaner.Clean(input) ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>Fehlermeldung zu einer (bereinigten) eigenen Nummer oder <c>null</c>, wenn sie zulässig ist.</summary>
    public static string? Problem(string? number) =>
        number is { Length: > MaxLength } ? $"Kundennummer ist zu lang (höchstens {MaxLength} Zeichen)." : null;

    /// <summary>Gleiche Kundennummer (ohne Groß-/Kleinschreibung, wie der eindeutige Index).</summary>
    public static bool Same(string? a, string? b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <c>true</c>, wenn sich ein Kundenname deutlich geändert hat (also vermutlich ein anderer Kunde gemeint ist) –
    /// nicht bei Groß-/Kleinschreibung, Leerraum oder einem Tippfehler (höchstens 2 Zeichen bzw. ein Viertel des
    /// Namens unterschiedlich).
    /// </summary>
    public static bool NameChangedSignificantly(string? before, string? after)
    {
        var a = Simplify(before);
        var b = Simplify(after);
        if (a == b) return false;
        var allowed = Math.Max(2, Math.Max(a.Length, b.Length) / 4);
        return Distance(a, b) > allowed;
    }

    private static string Simplify(string? s) =>
        string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    /// <summary>Levenshtein-Abstand (Einfügen, Löschen, Ersetzen).</summary>
    private static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) previous[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }
}
