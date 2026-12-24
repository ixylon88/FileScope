using System.Globalization;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

/// <summary>Rows in scan order and display order, ready to publish together.</summary>
internal sealed class ResultTable
{
    internal List<ResultRow> Rows { get; }
    internal FolderPriorities Priorities { get; private set; } = FolderPriorities.Default;
    internal SortedSet<ResultRow> Ordered { get; }
    private ResultRow.SearchEntry[]? _searchRows;
    internal ResultRow.SearchEntry[] GetSearchRows() => _searchRows ??= Ordered.Select(row => row.ForSearch()).ToArray();
    internal void InvalidateSearchRows() => _searchRows = null;
    internal Dictionary<int, ResultGroup> Groups { get; } = [];
    internal MarkedRows Marks { get; } = new();
    internal Dictionary<FoundFile, ResultRow> ByFile { get; } = [];
    // A completed scan installs a new table. A cancelled scan keeps this comparison and its exclusions.
    internal HashSet<string> ExcludedPaths { get; } = new(StringComparer.Ordinal);
    internal HashSet<string> UnavailableCopies { get; } = new(StringComparer.Ordinal);
    internal HashSet<string> UnconfirmedTransfers { get; } = new(StringComparer.Ordinal);
    private readonly Dictionary<int, HashSet<ResultRow>> _members = [];
    internal IReadOnlyCollection<ResultRow> Members(int number) => _members.TryGetValue(number, out var rows) ? rows : [];

    // A fresh comparison starts empty. When preparing results for the same session, match by
    // the scanner's exact path, even if an overlapping root supplied a new FoundFile instance.
    internal static ResultTable FromFiles(IEnumerable<FoundFile> files, HashFormat format, CultureInfo? culture,
        CancellationToken token, IReadOnlySet<string>? excludedPaths = null, FolderPriorities? priorities = null)
    {
        priorities ??= FolderPriorities.Default;
        var rows = new List<ResultRow>();
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            if (excludedPaths?.Contains(file.Path) == true) continue;
            rows.Add(new(file, format) { PrioritySource = priorities.Resolve(file) });
        }
        var table = new ResultTable(rows, culture, token) { Priorities = priorities };
        if (excludedPaths != null) table.ExcludedPaths.UnionWith(excludedPaths);
        return table;
    }

    internal ResultTable(List<ResultRow> rows, CultureInfo? culture, CancellationToken token)
    {
        Rows = rows;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            ByFile.Add(row.File, row);
            if (row.File.NotFound?.Path is { } missing) UnavailableCopies.Add(missing);
            if (row.File.Group == 0) continue;
            if (!_members.TryGetValue(row.File.Group, out var members)) _members.Add(row.File.Group, members = []);
            members.Add(row);
        }

        Action<ResultRow, bool> markChanged = Marks.Update;
        var paths = StringComparer.Create(culture ?? CultureInfo.InvariantCulture, ignoreCase: false);
        Ordered = new(Comparer<ResultRow>.Create((left, right) =>
        {
            var group = right.CurrentGroup.CompareTo(left.CurrentGroup);
            if (group != 0) return group;
            var priority = right.PrioritySource.Priority.CompareTo(left.PrioritySource.Priority);
            if (priority != 0) return priority;
            var path = paths.Compare(left.File.Path, right.File.Path);
            return path != 0 ? path : left.ScanIndex.CompareTo(right.ScanIndex);
        }));
        for (var i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            var number = _members.TryGetValue(row.File.Group, out var members) && members.Count > 1 ? row.File.Group : 0;
            row.Group = Header(number, row.File.Size);
            row.ScanIndex = i;
            row.MarkChanged = markChanged;
            Ordered.Add(row);
        }
    }

    private ResultGroup Header(int number, long? size)
    {
        if (!Groups.TryGetValue(number, out var header))
        {
            Groups.Add(number, header = new(number, size));
            if (number > 0) header.HasMixedPriorities = HasMixedPriorities(_members[number]);
        }
        return header;
    }

    private static bool HasMixedPriorities(HashSet<ResultRow> members)
    {
        var priority = members.First().PrioritySource.Priority;
        return members.Any(row => row.PrioritySource.Priority != priority);
    }

    internal void ApplyPriorities(FolderPriorities priorities)
    {
        // Keep row identity, checks, group expansion, diagnostics and session exclusions.
        // Changing a key while the row is still in the sorted set would invalidate later removals.
        Ordered.Clear();
        Priorities = priorities;
        foreach (var row in Rows)
        {
            row.PrioritySource = priorities.Resolve(row.File);
            Ordered.Add(row);
        }
        foreach (var (number, members) in _members)
            if (members.Count > 1) Groups[number].HasMixedPriorities = HasMixedPriorities(members);
        InvalidateSearchRows();
    }

    // Tell the view before changing a survivor's sort key so it can remove the old position.
    internal void Remove(HashSet<ResultRow> removed, Action<ResultRow> hide, Action<ResultRow> showIfMatched)
    {
        var touched = new HashSet<int>();
        foreach (var row in removed)
        {
            hide(row);
            Ordered.Remove(row);
            ByFile.Remove(row.File);
            row.MarkChanged = null;
            if (row.Marked) Marks.Update(row, false);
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
                Groups[number].HasMixedPriorities = HasMixedPriorities(members);
                continue;
            }
            _members.Remove(number);
            Groups.Remove(number);
            if (members.Count == 0) continue;
            var survivor = members.Single();
            hide(survivor);
            Ordered.Remove(survivor);
            survivor.Group = Header(0, null);
            Ordered.Add(survivor);
            showIfMatched(survivor);
        }
    }

    private static readonly IComparer<ResultRow> ScanOrder = Comparer<ResultRow>.Create((a, b) => a.ScanIndex.CompareTo(b.ScanIndex));

    // A retained row from an old grid can keep its counter without retaining the table or window.
    internal sealed class MarkedRows
    {
        internal int Count { get; private set; }
        internal event Action<ResultRow>? Changed;
        internal void Update(ResultRow row, bool marked)
        {
            Count += marked ? 1 : -1;
            if (row.CurrentGroup > 0) row.Group!.MarkedCount += marked ? 1 : -1;
            Changed?.Invoke(row);
        }
    }
}
