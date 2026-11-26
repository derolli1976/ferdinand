using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ferdinand.App.ViewModels;

/// <summary>Dialog „Spalten auswählen“: Spalten der Rechnungsliste ein-/ausblenden und ihre Reihenfolge ändern.</summary>
public sealed partial class ColumnsViewModel : ObservableObject
{
    /// <summary>Eine Zeile im Dialog. Die Breite wird unverändert durchgereicht.</summary>
    public sealed partial class Item(InvoiceListColumns.Column column, bool visible, double? width) : ObservableObject
    {
        public string Key => column.Key;
        public string Header => column.Header;
        public bool IsRequired => column.Required;
        public bool CanToggle => !column.Required;
        public double? Width { get; } = width;
        [ObservableProperty] public partial bool IsVisible { get; set; } = visible || column.Required;
    }

    public ColumnsViewModel(IReadOnlyList<ColumnSetting> current) => Load(InvoiceListColumns.Normalize(current));

    public ObservableCollection<Item> Items { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    public partial Item? Selected { get; set; }

    /// <summary>Ergebnis in der angezeigten Reihenfolge.</summary>
    public IReadOnlyList<ColumnSetting> Result => Items.Select(i => new ColumnSetting(i.Key, i.IsVisible, i.Width)).ToList();

    private void Load(IReadOnlyList<ColumnSetting> columns)
    {
        Items.Clear();
        foreach (var c in columns) Items.Add(new Item(InvoiceListColumns.Get(c.Key), c.Visible, c.Width));
    }

    private bool CanMoveUp() => Selected is not null && Items.IndexOf(Selected) > 0;
    private bool CanMoveDown() => Selected is not null && Items.IndexOf(Selected) < Items.Count - 1;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Move(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Move(1);

    private void Move(int delta)
    {
        if (Selected is not { } item) return;
        var index = Items.IndexOf(item);
        Items.Move(index, index + delta);
        Selected = item;
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Standard: Reihenfolge, Sichtbarkeit und Breiten wie bei Auslieferung.</summary>
    [RelayCommand]
    private void Reset()
    {
        Load(InvoiceListColumns.Default);
        Selected = null;
    }
}
