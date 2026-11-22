using System.Text.RegularExpressions;

namespace ERechnung.Core.Model;

/// <summary>
/// Format der USt-IdNr. (BT-31/BT-48): Länderpräfix + 2–12 Buchstaben/Ziffern (BR-CO-09). Geprüft wird nur die Form,
/// nicht die Gültigkeit beim Bundeszentralamt für Steuern.
/// </summary>
public static partial class VatIdFormat
{
    /// <summary>Entfernt alle Leerzeichen/Umbrüche und schreibt groß („de 123 456 789“ → „DE123456789“).</summary>
    public static string Normalize(string vatId) =>
        new string(vatId.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();

    /// <summary><c>true</c>, wenn die normalisierte USt-IdNr. dem Muster <c>^[A-Z]{2}[A-Z0-9]{2,12}$</c> entspricht.</summary>
    public static bool IsValid(string? vatId) => !string.IsNullOrWhiteSpace(vatId) && Pattern().IsMatch(Normalize(vatId));

    [GeneratedRegex(@"^[A-Z]{2}[A-Z0-9]{2,12}\z")]
    private static partial Regex Pattern();
}
