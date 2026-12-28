using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

/// <summary>The paths in the prompt and the items sent for validation have the same scan order.</summary>
internal sealed record ManualRecyclePreview(IReadOnlyList<CleanupItem> Items, IReadOnlyList<string> Paths, int LastCopies)
{
    internal readonly record struct Entry(FoundFile File, int Variant, bool Marked, bool Unavailable, bool Unconfirmed);

    internal static Task<ManualRecyclePreview> PrepareAsync(IEnumerable<Entry> snapshot, int markedCount,
        CancellationToken token) => Task.Run(() =>
    {
        var items = new List<CleanupItem>(markedCount);
        var paths = new List<string>(markedCount);
        var copies = new LastCopyCounter();
        foreach (var entry in snapshot)
        {
            token.ThrowIfCancellationRequested();
            copies.Add(entry);
            // Even a previously missing path stays in the selection for the pre-transfer checks.
            if (!entry.Marked) continue;
            items.Add(new(entry.File, null));
            paths.Add(entry.File.Path);
        }
        token.ThrowIfCancellationRequested();
        return new ManualRecyclePreview(items, paths, copies.Count);
    }, token);

    internal sealed class LastCopyCounter
    {
        // A confirmed, unchecked survivor protects its variant regardless of scan order.
        // An unconfirmed transfer may still be selected but cannot protect another copy.
        private readonly Dictionary<int, bool> _atRisk = [];
        internal int Count { get; private set; }

        internal void Add(Entry entry)
        {
            if (entry.Unavailable || entry.Variant < 0) return;
            if (entry.Variant == 0)
            {
                if (entry.Marked) Count++;
                return;
            }
            if (entry.Marked)
            {
                if (_atRisk.TryAdd(entry.Variant, true)) Count++;
            }
            else if (!entry.Unconfirmed)
            {
                if (_atRisk.GetValueOrDefault(entry.Variant)) Count--;
                _atRisk[entry.Variant] = false;
            }
        }
    }
}
