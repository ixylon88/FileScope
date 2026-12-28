using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

internal sealed partial class ResultTable
{
    internal static void RecordEvidence(RecycleResult outcome, HashSet<string> unavailable, HashSet<string> unconfirmed)
    {
        unavailable.UnionWith(outcome.MissingCopies);
        unavailable.UnionWith(outcome.ChangedCopies);
        if (outcome.Unconfirmed) unconfirmed.Add(outcome.File.Path);
        if (!outcome.Moved && outcome.Reason != null && outcome.NotFound?.Path is { } missing) unavailable.Add(missing);
    }

    // Snapshot the session evidence on the dispatcher. Preparation reads the
    // captured entries and immutable sort keys, never the live table indexes.
    internal sealed class Removal(ResultTable table)
    {
        private readonly IComparer<SortKey> _order = table.Order;
        private readonly FolderPriorities _priorities = table.Priorities;
        private readonly ResultGroup _singles = table.Groups.GetValueOrDefault(0) ?? new(0) { Marks = table.Marks };
        private readonly HashSet<string> _excluded = new(table.ExcludedPaths, StringComparer.Ordinal);
        private readonly HashSet<string> _unavailable = new(table.UnavailableCopies, StringComparer.Ordinal);
        private readonly HashSet<string> _unconfirmed = new(table.UnconfirmedTransfers, StringComparer.Ordinal);
        private readonly Dictionary<FoundFile, ResultRow> _byFile = [];
        private readonly Dictionary<int, HashSet<ResultRow>> _members = [];
        private readonly Dictionary<int, ResultGroup> _groups = [];
        private readonly List<ResultRow> _rows = [];
        private readonly HashSet<ResultRow> _removed = [];
        private readonly List<ResultRow.SearchEntry> _changed = [];
        internal MarkedRows Marks { get; } = new(table.Marks.Flags.Length);

        internal PriorityUpdate Prepare(ResultRow.SearchEntry[] snapshot, bool[] marked, ResultRow[] selected,
            IReadOnlyList<RecycleResult> outcomes, CancellationToken token)
        {
            foreach (var entry in snapshot)
            {
                token.ThrowIfCancellationRequested();
                _byFile.Add(entry.Row.File, entry.Row);
            }
            foreach (var row in selected)
            {
                token.ThrowIfCancellationRequested();
                if (_byFile.GetValueOrDefault(row.File) != row) continue;
                _removed.Add(row);
                _excluded.Add(row.File.Path);
            }

            var failures = new Dictionary<ResultRow, RecycleResult>();
            foreach (var outcome in outcomes)
            {
                token.ThrowIfCancellationRequested();
                if (!_byFile.TryGetValue(outcome.File, out var row)) continue;
                RecordEvidence(outcome, _unavailable, _unconfirmed);
                if (outcome.Moved) _removed.Add(row);
                else if (outcome.Reason != null) failures[row] = outcome;
            }

            // Compact the private snapshot in scan order. Keep the old values
            // alongside the survivors for deferred property notifications.
            foreach (var entry in snapshot)
            {
                token.ThrowIfCancellationRequested();
                var row = entry.Row;
                if (_removed.Contains(row))
                {
                    _byFile.Remove(row.File);
                    continue;
                }
                snapshot[_rows.Count] = entry;
                _rows.Add(row);
                AddMember(_members, row, entry.Group.Number);
            }

            var remaining = new ResultRow.SearchEntry[_rows.Count];
            for (var i = 0; i < remaining.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var entry = snapshot[i];
                var row = entry.Row;
                var group = entry.Group;
                if (group.Number > 0 && _members[group.Number].Count == 1)
                {
                    _members.Remove(group.Number);
                    group = _singles;
                }
                _groups.TryAdd(group.Number, group);
                if (marked[row.ScanIndex]) Marks.Add(row.ScanIndex, group.Number);
                var failure = failures.TryGetValue(row, out var diagnostic) ? diagnostic : entry.Failure;
                remaining[i] = entry with { Group = group, Failure = failure };
                if (group != entry.Group || failure != entry.Failure) _changed.Add(remaining[i]);
            }
            for (var i = 0; i < remaining.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                remaining[i] = remaining[i] with { MarkedGroup = Marks.CountIn(remaining[i].Group.Number) > 0 };
            }
            return PreparePriorities(remaining, _priorities, _order, token);
        }

        internal ResultRow.Values[] Publish(ResultTable target, PriorityUpdate update)
        {
            foreach (var row in _removed)
            {
                row.Marks = null;
                row.State = null;
            }
            foreach (var entry in _changed) entry.Row.PublishRemoval(entry);
            target.Rows = _rows;
            target.ByFile = _byFile;
            target._members = _members;
            target.Groups = _groups;
            target.ExcludedPaths = _excluded;
            target.UnavailableCopies = _unavailable;
            target.UnconfirmedTransfers = _unconfirmed;
            target.Marks.Replace(Marks);
            return target.PublishPriorities(update);
        }
    }
}
