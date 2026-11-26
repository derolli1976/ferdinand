using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Ferdinand.App.Services;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Stammdatenfenster mit Liste und Bearbeitungsfeldern: Auswahl mit Rückfrage bei ungespeicherten Änderungen,
/// Änderungsverfolgung der Bearbeitungsfelder und Rückfrage beim Schließen.
/// </summary>
/// <typeparam name="TItem">Datensatz der Liste.</typeparam>
public abstract partial class MasterDetailViewModel<TItem> : ObservableObject where TItem : class
{
    private readonly IReadOnlySet<string> _editFields;
    private readonly Func<TItem, long> _idOf;
    private TItem? _selected;
    // Liste wird neu geladen: die Auswahl folgt ohne Rückfrage
    private bool _reloading;

    /// <param name="ui">Dialoge.</param>
    /// <param name="editFields">Eigenschaften, deren Änderung als ungespeicherte Änderung zählt.</param>
    /// <param name="idOf">Kennung eines Datensatzes (zum Wiederfinden nach dem Neuladen).</param>
    protected MasterDetailViewModel(IUiService ui, IReadOnlySet<string> editFields, Func<TItem, long> idOf)
    {
        Ui = ui;
        _editFields = editFields;
        _idOf = idOf;
        Guard = new UnsavedChanges(ui, () => IsDirty, v => IsDirty = v, () => GuardLabel);
    }

    protected IUiService Ui { get; }

    /// <summary>Rückfrage bei ungespeicherten Änderungen; <see cref="UnsavedChanges.Fill"/> beim Füllen der Felder.</summary>
    private protected UnsavedChanges Guard { get; }

    /// <summary>Bezeichnung des Datensatzes in der Rückfrage (z. B. Kurzname oder Name).</summary>
    protected abstract string GuardLabel { get; }

    public ObservableCollection<TItem> Items { get; } = [];

    /// <summary>Bearbeitungsfelder wurden seit dem Laden geändert.</summary>
    [ObservableProperty] public partial bool IsDirty { get; set; }

    /// <summary>Die Felder gehören zu einem neuen, noch nicht gespeicherten Datensatz.</summary>
    protected bool IsNew { get; set; }

    /// <summary>Auswahl; bei ungespeicherten Änderungen wird vorher gefragt (Ja = speichern, Nein = verwerfen, Abbrechen = bleiben).</summary>
    public TItem? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value)) return;
            if (!_reloading && !Guard.ConfirmLeave(TrySave)) { Guard.Revert(() => OnPropertyChanged(nameof(Selected))); return; }
            // Nach dem Speichern ist die Liste neu geladen – das gewünschte Element dort wiederfinden
            if (value is not null && !Items.Contains(value)) value = Items.FirstOrDefault(i => _idOf(i) == _idOf(value)) ?? value;
            if (!SetProperty(ref _selected, value)) return;
            OnSelectedChanged(value);
            RefreshHistory();
        }
    }

    /// <summary>„Zuletzt bearbeitet von …“ und Bearbeitungshistorie des ausgewählten Datensatzes.</summary>
    [ObservableProperty] public partial HistoryViewModel History { get; private set; } = HistoryViewModel.Unsaved;

    /// <summary>Historie des Datensatzes; neue (noch nicht gespeicherte) Datensätze haben keine.</summary>
    protected abstract HistoryViewModel LoadHistory(TItem item);

    /// <summary>Historie neu laden (nach Auswahl und nach Änderungen ohne neues Laden der Liste, z. B. Briefbogen).</summary>
    protected void RefreshHistory() =>
        History = _selected is null || IsNew || _idOf(_selected) == 0 ? HistoryViewModel.Unsaved : LoadHistory(_selected);

    /// <summary>Neue Auswahl übernehmen (Bearbeitungsfelder füllen).</summary>
    protected abstract void OnSelectedChanged(TItem? value);

    /// <summary>Speichert den Datensatz; <c>false</c> bei Eingabefehlern.</summary>
    public abstract bool TrySave();

    /// <summary>Beim Schließen des Fensters: <c>true</c>, wenn keine ungespeicherten Änderungen verloren gehen.</summary>
    public bool ConfirmClose() => Guard.ConfirmLeave(TrySave);

    /// <summary>Liste neu füllen und die Auswahl ohne Rückfrage setzen.</summary>
    protected void Reload(IEnumerable<TItem> items, Func<TItem?> select)
    {
        _reloading = true;
        try
        {
            Items.Clear();
            foreach (var item in items) Items.Add(item);
            Selected = select();
        }
        finally { _reloading = false; }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && _editFields.Contains(name) && !Guard.Filling) IsDirty = true;
    }
}
