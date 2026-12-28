using System.Globalization;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

/// <summary>Rows in scan order and display order, ready to publish together.</summary>
internal sealed partial class ResultTable
{
    internal List<ResultRow> Rows { get; private set; }
    internal FolderPriorities Priorities { get; private set; }

    // Never use live priorities or group membership as keys in the worker's tree.
    internal readonly record struct SortKey(ResultRow Row, int Group, int Priority)
    {
        internal SortKey(ResultRow row) : this(row, row.CurrentGroup, row.PrioritySource.Priority) { }
    }

    private SortedSet<SortKey> _ordered;
    internal IComparer<SortKey> Order => _ordered.Comparer;
    private readonly ResultRow.Presentation _state;
    internal HashFormat Format
    {
        get => _state.Format;
        set
        {
            if (_state.Format == value) return;
            _state.Format = value;
            InvalidateSearchRows();
        }
    }

    internal ResultRow.SearchEntry[]? CachedSearchRows { get; private set; }
    internal ResultRow.SearchEntry[] GetSearchRows() => CachedSearchRows ??= _ordered.Select(key => key.Row.ForSearch()).ToArray();
    internal void InvalidateSearchRows() => CachedSearchRows = null;
    internal Dictionary<int, ResultGroup> Groups { get; private set; } = [];
    internal MarkedRows Marks { get; }
    internal IEnumerable<ResultRow> InDisplayOrder => _ordered.Select(key => key.Row);
    internal Dictionary<FoundFile, ResultRow> ByFile { get; private set; } = [];
    // A completed scan installs a new table. A cancelled scan keeps this comparison and its exclusions.
    internal HashSet<string> ExcludedPaths { get; private set; } = new(StringComparer.Ordinal);
    internal HashSet<string> UnavailableCopies { get; private set; } = new(StringComparer.Ordinal);
    internal HashSet<string> UnconfirmedTransfers { get; private set; } = new(StringComparer.Ordinal);
    private Dictionary<int, HashSet<ResultRow>> _members = [];
    internal IReadOnlyCollection<ResultRow> Members(int number) => _members.TryGetValue(number, out var rows) ? rows : [];

    // A fresh comparison starts empty. When preparing results for the same session, match by
    // the scanner's exact path, even if an overlapping root supplied a new FoundFile instance.
    internal static ResultTable FromFiles(IEnumerable<FoundFile> files, HashFormat format, CultureInfo? culture,
        CancellationToken token, IReadOnlySet<string>? excludedPaths = null, FolderPriorities? priorities = null)
    {
        var rows = new List<ResultRow>();
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            if (excludedPaths?.Contains(file.Path) == true) continue;
            rows.Add(new(file, format));
        }
        var table = new ResultTable(rows, culture, token, priorities) { Format = format };
        if (excludedPaths != null) table.ExcludedPaths.UnionWith(excludedPaths);
        return table;
    }

    internal ResultTable(List<ResultRow> rows, CultureInfo? culture, CancellationToken token, FolderPriorities? priorities = null)
    {
        Rows = rows;
        Priorities = priorities ?? FolderPriorities.Default;
        _state = new(rows.Count);
        Marks = new(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            row.ScanIndex = i;
            _state.Items[i].Source = Priorities.Resolve(row.File);
            row.State = _state;
            ByFile.Add(row.File, row);
            if (row.File.NotFound?.Path is { } missing) UnavailableCopies.Add(missing);
            AddMember(_members, row, row.File.Group);
        }

        var paths = StringComparer.Create(culture ?? CultureInfo.InvariantCulture, ignoreCase: false);
        _ordered = new(Comparer<SortKey>.Create((left, right) =>
        {
            var group = right.Group.CompareTo(left.Group);
            if (group != 0) return group;
            var priority = right.Priority.CompareTo(left.Priority);
            if (priority != 0) return priority;
            var path = paths.Compare(left.Row.File.Path, right.Row.File.Path);
            return path != 0 ? path : left.Row.ScanIndex.CompareTo(right.Row.ScanIndex);
        }));
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            var number = _members.TryGetValue(row.File.Group, out var members) && members.Count > 1 ? row.File.Group : 0;
            row.Group = Header(number, row.File.Size);
            row.Marks = Marks;
            _ordered.Add(new(row));
        }
    }

    private static void AddMember(Dictionary<int, HashSet<ResultRow>> groups, ResultRow row, int number)
    {
        if (number == 0) return;
        if (!groups.TryGetValue(number, out var members)) groups.Add(number, members = []);
        members.Add(row);
    }

    private ResultGroup Header(int number, long? size)
    {
        if (!Groups.TryGetValue(number, out var header))
        {
            Groups.Add(number, header = new(number, size) { Marks = Marks });
            if (number > 0) UpdateMixedGroup(number, _members[number]);
        }
        return header;
    }

    private void UpdateMixedGroup(int number, HashSet<ResultRow> members)
    {
        var priority = members.First().PrioritySource.Priority;
        if (members.Any(row => row.PrioritySource.Priority != priority)) _state.MixedGroups.Add(number);
        else _state.MixedGroups.Remove(number);
    }

    internal sealed record PriorityUpdate(FolderPriorities Priorities, ResultRow.Presentation State,
        SortedSet<SortKey> Ordered, ResultRow.SearchEntry[] SearchRows);

    internal static PriorityUpdate PreparePriorities(ResultRow.SearchEntry[] snapshot, FolderPriorities priorities,
        IComparer<SortKey> order, CancellationToken token)
    {
        // The snapshot is in scan order, possibly with gaps after session removals.
        var capacity = snapshot.Length == 0 ? 0 : snapshot[^1].Row.ScanIndex + 1;
        var state = new ResultRow.Presentation(capacity);
        var positions = new int[capacity];
        var ordered = new SortedSet<SortKey>(order);
        for (var i = 0; i < snapshot.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var entry = snapshot[i];
            var row = entry.Row;
            var source = priorities.Resolve(row.File);
            state.Items[row.ScanIndex].Source = source;
            positions[row.ScanIndex] = i;
            ordered.Add(new(row, entry.Group.Number, source.Priority));
        }

        // Equal group numbers are adjacent in display order. A change of priority
        // inside a group makes every member eligible for the mixed-priority filter.
        var sorted = new ResultRow.SearchEntry[snapshot.Length];
        var index = 0;
        SortKey previous = default;
        foreach (var key in ordered)
        {
            token.ThrowIfCancellationRequested();
            if (key.Group > 0 && key.Group == previous.Group && key.Priority != previous.Priority)
            {
                state.MixedGroups.Add(key.Group);
            }
            sorted[index++] = snapshot[positions[key.Row.ScanIndex]];
            previous = key;
        }
        for (var i = 0; i < sorted.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            sorted[i] = sorted[i] with { MixedPriorities = state.MixedGroups.Contains(sorted[i].Group.Number) };
        }
        return new(priorities, state, ordered, sorted);
    }

    internal ResultRow.Values[] PublishPriorities(PriorityUpdate update)
    {
        var previous = _state.Items;
        Priorities = update.Priorities;
        _state.Items = update.State.Items;
        _state.MixedGroups = update.State.MixedGroups;
        _ordered = update.Ordered;
        CachedSearchRows = update.SearchRows;
        return previous;
    }

    // Tell the view before changing a survivor's sort key so it can remove the old position.
    internal void Remove(HashSet<ResultRow> removed, Action<ResultRow> hide, Action<ResultRow> showIfMatched)
    {
        var touched = new HashSet<int>();
        foreach (var row in removed)
        {
            hide(row);
            _ordered.Remove(new(row));
            ByFile.Remove(row.File);
            if (row.Marked) Marks.Update(row, false);
            row.Marks = null;
            row.State = null;
            if (_members.TryGetValue(row.File.Group, out var members))
            {
                members.Remove(row);
                touched.Add(row.File.Group);
            }
        }
        if (removed.Count == 1)
        {
            var row = removed.Single();
            Rows.RemoveAt(Rows.BinarySearch(row, ScanOrder));
        }
        else
        {
            Rows.RemoveAll(removed.Contains);
        }

        foreach (var number in touched)
        {
            var members = _members[number];
            if (members.Count > 1)
            {
                UpdateMixedGroup(number, members);
                continue;
            }
            _members.Remove(number);
            _state.MixedGroups.Remove(number);
            Groups.Remove(number);
            if (members.Count == 0) continue;
            var survivor = members.Single();
            hide(survivor);
            _ordered.Remove(new(survivor));
            survivor.Group = Header(0, null);
            _ordered.Add(new(survivor));
            showIfMatched(survivor);
        }
    }

    private static readonly IComparer<ResultRow> ScanOrder = Comparer<ResultRow>.Create((a, b) => a.ScanIndex.CompareTo(b.ScanIndex));

    // A retained row from an old grid can keep its counter without retaining the table or window.
    internal sealed class MarkedRows(int capacity)
    {
        internal bool[] Flags { get; private set; } = new bool[capacity];
        private Dictionary<int, int> _groups = [];
        internal int Count { get; private set; }
        internal int CountIn(int number) => _groups.GetValueOrDefault(number);
        internal event Action<ResultRow>? Changed;

        internal void Update(ResultRow row, bool marked)
        {
            var delta = marked ? 1 : -1;
            Count += delta;
            var number = row.CurrentGroup;
            if (number > 0) _groups[number] = CountIn(number) + delta;
            Changed?.Invoke(row);
        }

        internal void Replace(MarkedRows next)
        {
            Flags = next.Flags;
            _groups = next._groups;
            Count = next.Count;
        }

        internal void Add(int index, int number)
        {
            Flags[index] = true;
            Count++;
            if (number > 0) _groups[number] = CountIn(number) + 1;
        }

        internal static MarkedRows Prepare(ResultRow.SearchEntry[] entries, int capacity, bool marked, CancellationToken token)
        {
            var next = new MarkedRows(capacity);
            for (var i = 0; i < entries.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var entry = entries[i];
                var number = entry.Group.Number;
                entries[i] = entry with { MarkedGroup = marked && number > 0 };
                if (marked) next.Add(entry.Row.ScanIndex, number);
            }
            return next;
        }
    }

    internal ResultRow.Values[]? PublishMarks(MarkedRows next, ResultRow.SearchEntry[] entries, ResultRow.Values[]? items)
    {
        Marks.Replace(next);
        if (items != null) return PublishFilter(entries, items);
        CachedSearchRows = entries;
        return null;
    }

    internal ResultRow.Values[] PublishFilter(ResultRow.SearchEntry[] entries, ResultRow.Values[] items)
    {
        CachedSearchRows = entries;
        var previous = _state.Items;
        _state.Items = items;
        return previous;
    }
}
