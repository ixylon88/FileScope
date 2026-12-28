using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Data;

namespace DuplicateFinder.App.ViewModels;

/// <summary>The grid and its group items share the same prepared display order.</summary>
internal sealed class ResultListView : ListCollectionView
{
    private readonly IComparer<ResultTable.SortKey> _order;
    private int Compare(ResultRow left, ResultRow right) => _order.Compare(new(left), new(right));
    private readonly VisibleRows _visible;
    private Dictionary<ResultRow, SearchHit> _hints = [];
    private int? _visibleMarks;
    private GroupList _groups;
    private ReadOnlyObservableCollection<object> _groupView;

    internal sealed class Display
    {
        internal VisibleRows Rows { get; } = [];
        internal GroupList Groups { get; } = new();
        internal Dictionary<ResultRow, SearchHit> Hints { get; } = [];
    }

    internal ResultListView(IComparer<ResultTable.SortKey> order, Display display) : base(display.Rows)
    {
        _order = order;
        _visible = display.Rows;
        PublishHints(display.Hints);
        _groups = display.Groups;
        _groupView = new(_groups.Roots);
    }

    public override ReadOnlyObservableCollection<object> Groups => _groupView;
    internal ReadOnlyCollection<object> FileGroups => _groups.Headers;

    internal int VisibleMarks => _visibleMarks ??= _visible.Count(row => row.Marked);
    internal void SetVisibleMarks(int count) => _visibleMarks = count;
    internal int ComparisonCount => _hints.Values.Count(hit => hit == SearchHit.Comparison);

    internal void MarkChanged(ResultRow row)
    {
        if (_visibleMarks == null) return;
        var index = LowerBound(_visible, item => Compare(item, row));
        if (index < _visible.Count && ReferenceEquals(_visible[index], row))
        {
            _visibleMarks += row.Marked ? 1 : -1;
        }
    }

    internal static Display Prepare(ResultRow.SearchEntry[] ordered, Func<ResultRow.SearchEntry, SearchHit?> find,
        bool wholeGroups, CancellationToken token)
    {
        var display = new Display();
        // Evaluate the combined predicate once per row. Group zero is only a heading for unrelated files.
        var hits = wholeGroups ? new SearchHit?[ordered.Length] : null;
        var matchingGroups = new HashSet<ResultGroup>();
        if (hits != null)
        {
            for (var i = 0; i < ordered.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var entry = ordered[i];
                hits[i] = find(entry);
                if (hits[i] != null && entry.Group.Number > 0) matchingGroups.Add(entry.Group);
            }
        }

        RowGroup? group = null;
        for (var i = 0; i < ordered.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = ordered[i];
            var hit = hits == null ? find(row) : hits[i];
            if (hit == null)
            {
                if (!matchingGroups.Contains(row.Group)) continue;
                hit = SearchHit.Comparison;
            }
            if (hit != SearchHit.Direct) display.Hints.Add(row.Row, hit);
            if (group is null || group.Name != row.Group)
            {
                group = new(row.Group);
                display.Groups.Append(group);
            }
            group.InsertRow(group.ItemCount, row.Row);
            display.Rows.Add(row.Row);
        }
        return display;
    }

    internal void Apply(Display display)
    {
        PublishHints(display.Hints);
        Reset(display, null);
    }

    // A prepared update already includes every hint in its new row values.
    // Avoid a second pass over the old and new matches on the dispatcher.
    internal void ApplyPrepared(Display display, int visibleMarks)
    {
        _hints = display.Hints;
        Reset(display, visibleMarks);
    }

    private void Reset(Display display, int? visibleMarks)
    {
        _visibleMarks = visibleMarks;
        _groups = display.Groups;
        _groupView = new(_groups.Roots);
        _visible.ResetTo(display.Rows);
    }

    // Only the published search may update bound rows, never the background match pass.
    private void PublishHints(Dictionary<ResultRow, SearchHit> hints)
    {
        foreach (var row in _hints.Keys)
        {
            if (!hints.ContainsKey(row)) row.MatchHint = null;
        }
        foreach (var (row, hit) in hints) row.MatchHint = hit;
        _hints = hints;
    }

    // A recycle error can introduce or remove a filtered row. Keep the surviving group containers and selection.
    internal void SetMatch(ResultRow row, SearchHit? hit)
    {
        var visible = hit != null;
        var hint = hit == SearchHit.Direct ? null : hit;
        if (hint == null) _hints.Remove(row);
        else _hints[row] = hint;
        row.MatchHint = hint;
        var flatIndex = LowerBound(_visible, item => Compare(item, row));
        var present = flatIndex < _visible.Count && ReferenceEquals(_visible[flatIndex], row);
        if (present == visible) return;
        if (row.Marked) _visibleMarks += visible ? 1 : -1;
        var groupIndex = LowerBound(FileGroups, item => row.CurrentGroup.CompareTo(((RowGroup)item).Number));
        var group = groupIndex < FileGroups.Count ? (RowGroup)FileGroups[groupIndex] : null;
        if (group is null || group.Name != row.Group)
        {
            group = new(row.Group!);
            _groups.Insert(groupIndex, group);
        }
        var localIndex = LowerBound(group.Items, item => Compare((ResultRow)item, row));
        if (visible)
        {
            group.InsertRow(localIndex, row);
            _visible.Insert(flatIndex, row);
        }
        else
        {
            group.RemoveRow(localIndex);
            if (group.ItemCount == 0) _groups.RemoveAt(groupIndex, group);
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

    // WPF's ContainerFromIndex walks sibling group counts for each selected
    // row, including unrealized rows. Give the generator short lists while
    // commands and keyboard navigation keep the original sequence of headers.
    internal sealed class GroupList
    {
        private const int BlockSize = 512;
        private readonly ObservableCollection<object> _headers = [];
        private ObservableCollection<object>? _blocks;

        internal GroupList()
        {
            Headers = new(_headers);
        }

        internal ReadOnlyCollection<object> Headers { get; }
        internal ObservableCollection<object> Roots => _blocks ?? _headers;

        // Build the hierarchy in the same pass that prepares the display.
        internal void Append(RowGroup group)
        {
            if (_headers.Count == BlockSize)
            {
                _blocks = [];
                foreach (var header in _headers.Cast<RowGroup>()) AppendToBlock(_blocks, header);
            }
            if (_blocks != null) AppendToBlock(_blocks, group);
            _headers.Add(group);
        }

        private static void AppendToBlock(ObservableCollection<object> blocks, RowGroup group)
        {
            var key = group.Number / BlockSize;
            var block = blocks.Count == 0 ? null : (GroupBlock)blocks[^1];
            if (block is null || block.Key != key)
            {
                block = new(key);
                blocks.Add(block);
            }
            block.Insert(block.Items.Count, group);
        }

        // A filtered group can disappear and reappear. Stable number ranges
        // keep it in the same block without moving the neighboring headers.
        internal void Insert(int index, RowGroup group)
        {
            if (_blocks != null)
            {
                var key = group.Number / BlockSize;
                var position = LowerBound(_blocks, item => key.CompareTo(((GroupBlock)item).Key));
                var block = position < _blocks.Count ? (GroupBlock)_blocks[position] : null;
                if (block is null || block.Key != key)
                {
                    block = new(key);
                    _blocks.Insert(position, block);
                }
                var local = LowerBound(block.Items, item => group.Number.CompareTo(((RowGroup)item).Number));
                block.Insert(local, group);
            }
            _headers.Insert(index, group);
        }

        internal void RemoveAt(int index, RowGroup group)
        {
            if (group.Block is { } block)
            {
                block.Remove(group);
                if (block.Items.Count == 0) _blocks!.Remove(block);
            }
            _headers.RemoveAt(index);
        }
    }

    internal sealed class GroupBlock(int key) : CollectionViewGroup(key)
    {
        internal int Key => (int)Name;
        public override bool IsBottomLevel => false;

        internal void Insert(int index, RowGroup group)
        {
            group.Block = this;
            ProtectedItemCount += group.ItemCount;
            ProtectedItems.Insert(index, group);
        }

        internal void Remove(RowGroup group)
        {
            // The final row was already removed from both counts.
            ProtectedItems.Remove(group);
            group.Block = null;
        }

        internal void ChangeCount(int delta) => ProtectedItemCount += delta;
    }

    internal sealed class RowGroup(ResultGroup header) : CollectionViewGroup(header)
    {
        internal GroupBlock? Block { get; set; }
        internal int Number => ((ResultGroup)Name).Number;
        public override bool IsBottomLevel => true;

        internal void InsertRow(int index, ResultRow row)
        {
            ProtectedItems.Insert(index, row);
            ProtectedItemCount++;
            Block?.ChangeCount(1);
        }

        internal void RemoveRow(int index)
        {
            ProtectedItems.RemoveAt(index);
            ProtectedItemCount--;
            Block?.ChangeCount(-1);
        }
    }
}
