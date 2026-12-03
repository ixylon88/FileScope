using System.Globalization;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

/// <summary>Rows in scan order and display order, ready to publish together.</summary>
internal sealed class ResultTable
{
    internal ResultRow[] Rows { get; }
    internal ResultRow[] Ordered { get; }
    internal Dictionary<int, ResultGroup> Groups { get; }
    internal MarkedRows Marks { get; } = new();

    internal static ResultTable FromFiles(IEnumerable<FoundFile> files, HashFormat format, CultureInfo? culture, CancellationToken token)
    {
        var rows = new List<ResultRow>();
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            rows.Add(new(file, format));
        }
        return new(rows.ToArray(), [], culture, token);
    }

    internal ResultTable(ResultRow[] rows, Dictionary<int, ResultGroup> groups, CultureInfo? culture, CancellationToken token)
    {
        Rows = rows;
        Groups = groups;
        var counts = new Dictionary<int, int>();
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            if (row.File.Group > 0) counts[row.File.Group] = counts.GetValueOrDefault(row.File.Group) + 1;
        }

        Action<bool> markChanged = Marks.Update;
        for (var i = 0; i < rows.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            var number = counts.GetValueOrDefault(row.File.Group) > 1 ? row.File.Group : 0;
            if (!groups.TryGetValue(number, out var header))
            {
                header = new(number, row.File.Size);
                groups.Add(number, header);
            }
            row.Group = header;
            row.DisplayIndex = i;
            row.MarkChanged = markChanged;
            if (row.Marked) Marks.Update(true);
        }

        Ordered = (ResultRow[])rows.Clone();
        // WPF's SortFieldComparer uses invariant ordering when the view has no explicit culture.
        var paths = StringComparer.Create(culture ?? CultureInfo.InvariantCulture, ignoreCase: false);
        try
        {
            Array.Sort(Ordered, (left, right) =>
            {
                token.ThrowIfCancellationRequested();
                var group = right.CurrentGroup.CompareTo(left.CurrentGroup);
                if (group != 0) return group;
                var priority = right.File.Root.Priority.CompareTo(left.File.Root.Priority);
                if (priority != 0) return priority;
                var path = paths.Compare(left.File.Path, right.File.Path);
                return path != 0 ? path : left.DisplayIndex.CompareTo(right.DisplayIndex);
            });
        }
        catch (InvalidOperationException ex) when (ex.InnerException is OperationCanceledException && token.IsCancellationRequested)
        {
            // Array.Sort wraps exceptions raised by its comparer.
            throw new OperationCanceledException(token);
        }
        for (var i = 0; i < Ordered.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            Ordered[i].DisplayIndex = i;
        }
    }

    // A retained row from an old grid can keep its counter without retaining the table or window.
    internal sealed class MarkedRows
    {
        internal int Count { get; private set; }
        internal event Action? Changed;
        internal void Update(bool marked)
        {
            Count += marked ? 1 : -1;
            Changed?.Invoke();
        }
    }
}
