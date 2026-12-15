using System.Collections.ObjectModel;
using System.ComponentModel;

namespace FileScope.UI.Infrastructure;

public class ColumnChoice(string id, string label, Localization.LocalizationService strings, bool localize = true,
    bool canHide = true) : ObservableObject
{
    public string Id { get; } = id;
    public string Label => localize ? strings[label] : label;
    public bool CanHide { get; } = canHide;
    public bool IsShown { get; set => SetProperty(ref field, !CanHide || value); } = true;
    public bool IsShownIn(string[]? hidden) => !CanHide || hidden?.Contains(Id) != true;
    public void RefreshLanguage() => OnPropertyChanged(nameof(Label));
}

/// <summary>Grid settings shared by the two apps, independent of analysis and export.</summary>
public interface IColumnLayout : INotifyPropertyChanged
{
    event EventHandler? ColumnOrderChanged;
    event EventHandler? FitRequested;
    IEnumerable<ColumnChoice> Columns { get; }
    bool PathAutoWidth { get; }
    void SetColumnOrder(IEnumerable<string>? ids);
}

/// <summary>Keeps the full order, including hidden columns, while preserving the selected item.</summary>
public abstract class ColumnLayout<TColumn> : ObservableObject, IColumnLayout where TColumn : ColumnChoice
{
    private readonly IReadOnlyList<TColumn> _defaults;
    private readonly ObservableCollection<TColumn> _columns;
    private TColumn? _selectedColumn;

    protected ColumnLayout(IReadOnlyList<TColumn> defaults, IEnumerable<string>? order, string[]? hidden)
    {
        _defaults = defaults;
        _columns = new ObservableCollection<TColumn>(NormalizeOrder(order));
        Columns = new ReadOnlyObservableCollection<TColumn>(_columns);
        SetHiddenColumns(hidden);
        _selectedColumn = Columns.FirstOrDefault();
    }

    public event EventHandler? ColumnOrderChanged;
    public event EventHandler? FitRequested;
    public ReadOnlyObservableCollection<TColumn> Columns { get; }
    IEnumerable<ColumnChoice> IColumnLayout.Columns => Columns;
    public IEnumerable<string> ColumnOrder => Columns.Select(column => column.Id);
    // A move alone must not look like a visibility edit when multiple windows save settings.
    protected string[] HiddenColumns => _defaults.Where(column => !column.IsShown).Select(column => column.Id).ToArray();
    public abstract bool PathAutoWidth { get; set; }

    public RelayCommand MoveUpCommand => field ??= new(() => MoveSelected(SelectedIndex - 1), () => CanMoveUp);
    public RelayCommand MoveDownCommand => field ??= new(() => MoveSelected(SelectedIndex + 1), () => CanMoveDown);
    public RelayCommand MoveFirstCommand => field ??= new(() => MoveSelected(0), () => CanMoveUp);
    public RelayCommand MoveLastCommand => field ??= new(() => MoveSelected(Columns.Count - 1), () => CanMoveDown);

    public RelayCommand ResetOrderCommand => field ??= new(ResetColumnOrder);
    public RelayCommand FitColumnsCommand => field ??= new(RequestColumnSizing);

    public void RequestColumnSizing() => FitRequested?.Invoke(this, EventArgs.Empty);

    protected void SetHiddenColumns(string[]? hidden)
    {
        foreach (var column in Columns) column.IsShown = column.IsShownIn(hidden);
    }

    public TColumn? SelectedColumn
    {
        get => _selectedColumn;
        set
        {
            if (SetProperty(ref _selectedColumn, value)) NotifyMoveCommands();
        }
    }

    private int SelectedIndex => SelectedColumn is null ? -1 : _columns.IndexOf(SelectedColumn);

    public void SetColumnOrder(IEnumerable<string>? ids)
    {
        var ordered = NormalizeOrder(ids).ToArray();
        if (_columns.SequenceEqual(ordered)) return;
        var selected = SelectedColumn;
        for (var index = 0; index < ordered.Length; index++)
        {
            var oldIndex = _columns.IndexOf(ordered[index]);
            if (oldIndex != index) _columns.Move(oldIndex, index);
        }
        FinishMove(selected);
    }

    private void FinishMove(TColumn? selected)
    {
        SelectedColumn = selected;
        NotifyMoveCommands();
        // Notify the view once, after the entire permutation is valid.
        ColumnOrderChanged?.Invoke(this, EventArgs.Empty);
    }

    protected IEnumerable<TColumn> NormalizeOrder(IEnumerable<string>? ids)
    {
        var available = _defaults.ToDictionary(column => column.Id, StringComparer.Ordinal);
        foreach (var id in ids ?? [])
            if (id is not null && available.Remove(id, out var column)) yield return column;
        foreach (var column in _defaults)
            if (available.ContainsKey(column.Id)) yield return column;
    }

    private bool CanMoveUp => SelectedIndex > 0;
    private bool CanMoveDown => SelectedIndex >= 0 && SelectedIndex < Columns.Count - 1;

    private void ResetColumnOrder() => SetColumnOrder(_defaults.Select(column => column.Id));

    private void MoveSelected(int target)
    {
        var index = SelectedIndex;
        if (index < 0 || target < 0 || target >= Columns.Count || index == target) return;
        var selected = SelectedColumn;
        _columns.Move(index, target);
        FinishMove(selected);
    }

    private void NotifyMoveCommands()
    {
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        MoveFirstCommand.NotifyCanExecuteChanged();
        MoveLastCommand.NotifyCanExecuteChanged();
    }
}
