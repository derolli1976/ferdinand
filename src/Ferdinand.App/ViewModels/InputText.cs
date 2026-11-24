using Ferdinand.Core.Model;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Eingaben aus den Masken für das Modell aufbereiten: Steuerzeichen (z. B. aus Word kopiert, im XML nicht zulässig)
/// still entfernen und Leerraum am Rand abschneiden.
/// </summary>
internal static class InputText
{
    /// <summary>Bereinigter Text; leer statt <c>null</c>.</summary>
    public static string Text(string? s) => (TextCleaner.Clean(s) ?? "").Trim();

    /// <summary>Bereinigter Text; leer → <c>null</c> (optionale Angabe).</summary>
    public static string? OrNull(string? s) => Text(s) is { Length: > 0 } t ? t : null;

    /// <summary>USt-IdNr. in Normalform („de 123 456 789“ → „DE123456789“), leer → <c>null</c>.</summary>
    public static string? VatIdOrNull(string? s) => OrNull(s) is { } v ? VatIdFormat.Normalize(v) : null;

    public const string VatIdHint = "USt-IdNr. ist ungültig: Länderkürzel und 2–12 Buchstaben/Ziffern (z. B. DE123456789).";
}
