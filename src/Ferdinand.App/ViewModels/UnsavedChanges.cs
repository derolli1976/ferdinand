using Ferdinand.App.Services;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Rückfrage bei ungespeicherten Stammdaten (wie in der Rechnungsmaske): Ja = speichern, Nein = verwerfen,
/// Abbrechen = beim Datensatz bleiben.
/// </summary>
internal sealed class UnsavedChanges(IUiService ui, Func<bool> isDirty, Action<bool> setDirty, Func<string> label)
{
    /// <summary>Felder werden gerade aus einem Datensatz gefüllt (zählt nicht als Änderung).</summary>
    public bool Filling { get; private set; }

    public IDisposable Fill()
    {
        Filling = true;
        return new Scope(this);
    }

    private void EndFill()
    {
        Filling = false;
        setDirty(false);
    }

    /// <summary><c>true</c>, wenn der aktuelle Datensatz verlassen werden darf.</summary>
    public bool ConfirmLeave(Func<bool> save)
    {
        if (!isDirty()) return true;
        var name = label().Trim();
        var subject = name.Length > 0 ? $"an „{name}“ " : "";
        switch (ui.AskYesNoCancel($"Die Änderungen {subject}sind noch nicht gespeichert. Jetzt speichern?"))
        {
            case true: return save();
            case false: setDirty(false); return true;
            default: return false;
        }
    }

    /// <summary>
    /// Auswahl/Suche in der Oberfläche auf den bisherigen Wert zurücksetzen. Verzögert, weil WPF eine Änderung
    /// während der eigenen Aktualisierung (z. B. der ListBox-Auswahl) nicht übernimmt.
    /// </summary>
    public void Revert(Action notify)
    {
        if (SynchronizationContext.Current is { } context) context.Post(_ => notify(), null);
        else notify();
    }

    private sealed class Scope(UnsavedChanges owner) : IDisposable
    {
        public void Dispose() => owner.EndFill();
    }
}
