using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Data;

namespace DuplicateFinder.App.ViewModels;

/// <summary>The grid and its group items share the same prepared display order.</summary>
internal sealed class ResultListView : ListCollectionView
{
    private readonly SortedSet<ResultRow> _ordered;
    private readonly VisibleRows _visible;
    private HashSet<ResultRow> _comparisonCopies = [];
    private int? _visibleMarks;
    private ObservableCollection<object> _groups;
    private ReadOnlyObservableCollection<object> _groupView;

    internal sealed class Display
    {
        internal VisibleRows Rows { get; } = [];
        internal ObservableCollection<object> Groups { get; } = [];
        internal HashSet<ResultRow> ComparisonCopies { get; } = [];
    }

    internal ResultListView(SortedSet<ResultRow> ordered, Display display) : base(display.Rows)
    {
        _ordered = ordered;
        _visible = display.Rows;
        UpdateComparisonCopies(display.ComparisonCopies);
        _groups = display.Groups;
        _groupView = new(_groups);
    }

    public override ReadOnlyObservableCollection<object> Groups => _groupView;

    internal int VisibleMarks => _visibleMarks ??= _visible.Count(row => row.Marked);
    internal void ResetMarkCount() => _visibleMarks = null;
    internal int ComparisonCount => _comparisonCopies.Count;

    internal void MarkChanged(ResultRow row)
    {
        if (_visibleMarks == null) return;
        var index = LowerBound(_visible, item => _ordered.Comparer.Compare(item, row));
        if (index < _visible.Count && ReferenceEquals(_visible[index], row))
        {
            _visibleMarks += row.Marked ? 1 : -1;
        }
    }

    internal static Display Prepare(ResultRow.SearchEntry[] ordered, Predicate<ResultRow.SearchEntry> matches,
        bool wholeGroups, CancellationToken token)
    {
        var display = new Display();
        // Evaluate the combined predicate once per row. Group zero is only a heading for unrelated files.
        var hits = wholeGroups ? new bool[ordered.Length] : null;
        var matchingGroups = new HashSet<ResultGroup>();
        if (hits != null)
        {
            for (var i = 0; i < ordered.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var entry = ordered[i];
                hits[i] = matches(entry);
                if (hits[i] && entry.Group.Number > 0) matchingGroups.Add(entry.Group);
            }
        }

        RowGroup? group = null;
        for (var i = 0; i < ordered.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = ordered[i];
            if (!(hits?[i] ?? matches(row)))
            {
                if (!matchingGroups.Contains(row.Group)) continue;
                display.ComparisonCopies.Add(row.Row);
            }
            if (group is null || group.Name != row.Group)
            {
                group = new(row.Group);
                display.Groups.Add(group);
            }
            group.InsertRow(group.ItemCount, row.Row);
            display.Rows.Add(row.Row);
        }
        return display;
    }

    internal void Apply(Display display)
    {
        UpdateComparisonCopies(display.ComparisonCopies);
        _visibleMarks = null;
        _groups = display.Groups;
        _groupView = new(_groups);
        _visible.ResetTo(display.Rows);
    }

    // Only the published search may update bound rows, never the background match pass.
    private void UpdateComparisonCopies(HashSet<ResultRow> copies)
    {
        foreach (var row in _comparisonCopies)
        {
            if (!copies.Contains(row)) row.IsComparisonCopy = false;
        }
        foreach (var row in copies) row.IsComparisonCopy = true;
        _comparisonCopies = copies;
    }

    // A recycle error can introduce or remove a filtered row. Keep the surviving group containers and selection.
    internal void SetVisible(ResultRow row, bool visible, bool comparisonCopy = false)
    {
        if (comparisonCopy) _comparisonCopies.Add(row);
        else _comparisonCopies.Remove(row);
        row.IsComparisonCopy = comparisonCopy;
        var order = _ordered.Comparer;
        var flatIndex = LowerBound(_visible, item => order.Compare(item, row));
        var present = flatIndex < _visible.Count && ReferenceEquals(_visible[flatIndex], row);
        if (present == visible) return;
        if (row.Marked) _visibleMarks += visible ? 1 : -1;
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
        internal void ResetTo(VisibleRows rows)
        {
            var items = (List<ResultRow>)Items;
            items.Clear();
            items.AddRange(rows);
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
