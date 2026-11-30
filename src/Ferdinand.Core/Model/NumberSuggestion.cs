using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Ferdinand.Core.Model;

/// <summary>Vorschlag für die nächste Belegnummer eines manuell geführten Nummernkreises („letzte + 1“).</summary>
public static partial class NumberSuggestion
{
    [GeneratedRegex(@"\d+", RegexOptions.RightToLeft)]
    private static partial Regex LastDigits();

    /// <summary>
    /// Erhöht die letzte Zifferngruppe von <paramref name="last"/> um 1 und behält ihre Stellenzahl
    /// („AN-2026-0041“ → „AN-2026-0042“, „A-99“ → „A-100“, „2026-17/B“ → „2026-18/B“). Ohne Ziffern oder ohne
    /// bisherige Nummer: <c>null</c> (kein Vorschlag).
    /// </summary>
    public static string? Next(string? last)
    {
        if (string.IsNullOrWhiteSpace(last)) return null;
        last = last.Trim();
        var match = LastDigits().Match(last);
        if (!match.Success) return null;
        var next = (BigInteger.Parse(match.Value, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture)
            .PadLeft(match.Length, '0');
        return last[..match.Index] + next + last[(match.Index + match.Length)..];
    }
}
