using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Data;

namespace DuplicateFinder.App.ViewModels;

/// <summary>The grid and its group items share the same prepared display order.</summary>
internal sealed class ResultListView : ListCollectionView
{
    private readonly SortedSet<ResultRow> _ordered;
    private readonly VisibleRows _visible;
    private ObservableCollection<object> _groups;
    private ReadOnlyObservableCollection<object> _groupView;

    internal sealed class Display
    {
        internal VisibleRows Rows { get; } = [];
        internal ObservableCollection<object> Groups { get; } = [];
    }

    internal ResultListView(SortedSet<ResultRow> ordered, Display display) : base(display.Rows)
    {
        _ordered = ordered;
        _visible = display.Rows;
        _groups = display.Groups;
        _groupView = new(_groups);
    }

    public override ReadOnlyObservableCollection<object> Groups => _groupView;

    internal static Display Prepare(IEnumerable<ResultRow> ordered, Predicate<ResultRow> matches, CancellationToken token)
    {
        var display = new Display();
        RowGroup? group = null;
        foreach (var row in ordered)
        {
            token.ThrowIfCancellationRequested();
            if (!matches(row)) continue;
            if (group is null || group.Name != row.Group)
            {
                group = new(row.Group!);
                display.Groups.Add(group);
            }
            group.InsertRow(group.ItemCount, row);
            display.Rows.Add(row);
        }
        return display;
    }

    internal void Refilter(Predicate<ResultRow> matches)
    {
        var display = Prepare(_ordered, matches, CancellationToken.None);
        _groups = display.Groups;
        _groupView = new(_groups);
        _visible.ResetTo(display.Rows);
    }

    // A recycle error can introduce or remove a filtered row. Keep the surviving group containers and selection.
    internal void SetVisible(ResultRow row, bool visible)
    {
        var order = _ordered.Comparer;
        var flatIndex = LowerBound(_visible, item => order.Compare(item, row));
        var present = flatIndex < _visible.Count && ReferenceEquals(_visible[flatIndex], row);
        if (present == visible) return;
        var groupIndex = LowerBound(_groups, item => row.CurrentGroup.CompareTo(((RowGroup)item).Number));
        var group = groupIndex < _groups.Count ? (RowGroup)_groups[groupIndex] : null;
        if (group is null || group.Name != row.Group)
        {
            group = new(row.Group!);
            _groups.Insert(groupIndex, group);
        }
        var localIndex = LowerBound(group.Items, item => order.Compare((ResultRow)item, row));
        if (visible)
        {
            group.InsertRow(localIndex, row);
            _visible.Insert(flatIndex, row);
        }
        else
        {
            group.RemoveRow(localIndex);
            if (group.ItemCount == 0) _groups.RemoveAt(groupIndex);
            _visible.RemoveAt(flatIndex);
        }
    }

    private static int LowerBound<T>(IList<T> items, Func<T, int> compareToTarget)
    {
        var low = 0;
        var high = items.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (compareToTarget(items[middle]) < 0) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    internal sealed class VisibleRows : ObservableCollection<ResultRow>
    {
        internal void ResetTo(IEnumerable<ResultRow> rows)
        {
            Items.Clear();
            foreach (var row in rows) Items.Add(row);
            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(NotifyCollectionChangedAction.Reset));
        }
    }

    private sealed class RowGroup(ResultGroup header) : CollectionViewGroup(header)
    {
        internal int Number => ((ResultGroup)Name).Number;
        public override bool IsBottomLevel => true;

        internal void InsertRow(int index, ResultRow row)
        {
            ProtectedItems.Insert(index, row);
            ProtectedItemCount++;
        }

        internal void RemoveRow(int index)
        {
            ProtectedItems.RemoveAt(index);
            ProtectedItemCount--;
        }
    }
}
