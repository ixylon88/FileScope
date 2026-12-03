using System.Collections.ObjectModel;
using System.Windows.Data;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

/// <summary>A read-only view of a finished size grouping, with the same order for grid rows and group items.</summary>
internal sealed class CandidateListView : CollectionView
{
    internal IReadOnlyList<CandidateRow> Rows { get; }
    public override ReadOnlyObservableCollection<object> Groups { get; }
    public override bool CanFilter => false;
    internal IEnumerable<FileGroupHeader> Headers => Groups.Cast<SizeGroup>().Select(group => (FileGroupHeader)group.Name);

    private CandidateListView(ReadOnlyCollection<CandidateRow> rows, ReadOnlyObservableCollection<object> groups)
        : base(rows) => (Rows, Groups) = (rows, groups);

    internal static async Task<CandidateListView> CreateAsync(IReadOnlyList<SizeCandidateGroup> candidates, CancellationToken token)
    {
        var snapshot = await Task.Run(() =>
        {
            var ordered = candidates.OrderByDescending(group => group.Paths.Count).ThenBy(group => group.SizeInBytes).ToArray();
            token.ThrowIfCancellationRequested();
            var rows = new List<CandidateRow>(ordered.Sum(group => group.Paths.Count));
            var groups = new ObservableCollection<object>();
            foreach (var candidate in ordered)
            {
                token.ThrowIfCancellationRequested();
                groups.Add(new SizeGroup(candidate, rows, token));
            }
            return (Rows: rows.AsReadOnly(), Groups: new ReadOnlyObservableCollection<object>(groups));
        }, token).ConfigureAwait(true);

        // CollectionView belongs to the dispatcher. Its immutable row and group lists are already complete.
        token.ThrowIfCancellationRequested();
        return new(snapshot.Rows, snapshot.Groups);
    }

    private sealed class SizeGroup : CollectionViewGroup
    {
        public override bool IsBottomLevel => true;

        internal SizeGroup(SizeCandidateGroup candidate, List<CandidateRow> rows, CancellationToken token)
            : base(new FileGroupHeader(candidate.SizeInBytes))
        {
            var header = (FileGroupHeader)Name;
            foreach (var path in candidate.Paths)
            {
                token.ThrowIfCancellationRequested();
                var row = new CandidateRow(path, header);
                rows.Add(row);
                ProtectedItems.Add(row);
            }
            ProtectedItemCount = ProtectedItems.Count;
        }
    }
}
