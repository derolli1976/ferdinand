using Ferdinand.Core.Model;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Preisart, in der der Einzelpreis jeder Position eingegeben (bzw. gespeichert) wurde. Weicht sie nach einem Wechsel
/// der Absendefirma von der Preisart der Rechnung ab, erscheint die Preisart-Warnung – bis der Preis neu eingegeben,
/// die Position geleert oder zur ursprünglichen Preisart zurückgewechselt wird.
/// </summary>
internal sealed class PriceEntryModes
{
    private readonly Dictionary<LineViewModel, PriceMode> _enteredIn = [];

    /// <summary>Der Preis der Position gilt als in <paramref name="mode"/> eingegeben (leerer Preis: keine Angabe).</summary>
    public void Note(LineViewModel line, PriceMode mode)
    {
        if (string.IsNullOrWhiteSpace(line.Price)) _enteredIn.Remove(line);
        else _enteredIn[line] = mode;
    }

    /// <summary>Mindestens ein erfasster Preis wurde in einer anderen Preisart als <paramref name="mode"/> eingegeben.</summary>
    public bool AnyDifferentFrom(PriceMode mode) =>
        _enteredIn.Any(p => p.Value != mode && !string.IsNullOrWhiteSpace(p.Key.Price));

    /// <summary>
    /// Positionen ab <paramref name="from"/> rücken um einen Platz nach (<paramref name="copy"/>: Inhalt von der
    /// zweiten in die erste Position übernehmen); die Preisart wandert mit – ein kopierter Preis ist kein neu
    /// eingegebener.
    /// </summary>
    public void ShiftUp(IReadOnlyList<LineViewModel> lines, int from, Action<LineViewModel, LineViewModel> copy)
    {
        var modes = lines.Select(l => _enteredIn.TryGetValue(l, out var m) ? m : (PriceMode?)null).ToList();
        for (int i = from; i < lines.Count - 1; i++)
        {
            copy(lines[i], lines[i + 1]);
            if (modes[i + 1] is { } mode) _enteredIn[lines[i]] = mode;
            else _enteredIn.Remove(lines[i]);
        }
    }
}
