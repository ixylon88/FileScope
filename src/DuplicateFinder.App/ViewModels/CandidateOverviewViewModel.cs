using System.Windows.Threading;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

internal sealed class CandidateOverviewViewModel : ObservableObject
{
    private int? _confirmedGroups;

    public CandidateListView? View { get; private set => SetProperty(ref field, value); }
    public RelayCommand ExpandAllGroupsCommand => field ??= new(() => Expand(true), () => HasGroups);
    public RelayCommand CollapseAllGroupsCommand => field ??= new(() => Expand(false), () => HasGroups);
    internal bool HasGroups => View?.Groups.Count > 0;

    public string Summary
    {
        get
        {
            var strings = LocalizationService.Instance;
            if (View == null) return strings["CandidateWaiting"];
            return _confirmedGroups is int count
                ? strings.Format("CandidateFinishedSummary", View.Rows.Count, View.Groups.Count, count)
                : strings.Format("CandidateSummary", View.Rows.Count, View.Groups.Count);
        }
    }

    internal async Task PrepareAsync(IReadOnlyList<SizeCandidateGroup> groups, CancellationToken token)
    {
        var view = await CandidateListView.CreateAsync(groups, token).ConfigureAwait(true);
        token.ThrowIfCancellationRequested();
        View = view;
        OnPropertyChanged(nameof(Summary));
        ExpandAllGroupsCommand.NotifyCanExecuteChanged();
        CollapseAllGroupsCommand.NotifyCanExecuteChanged();
    }

    internal async Task CompleteAsync(IReadOnlyList<FoundFile> files, CancellationToken token)
    {
        var rows = View!.Rows;
        var (matches, groupCount) = await Task.Run(() =>
        {
            var confirmed = new Dictionary<string, int>(StringComparer.Ordinal);
            var groups = new HashSet<int>();
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                if (file.Group <= 0) continue;
                confirmed.Add(file.Path, file.Group);
                groups.Add(file.Group);
            }
            var updates = new List<(CandidateRow Row, int Number)>(confirmed.Count);
            if (confirmed.Count > 0)
            {
                foreach (var row in rows)
                {
                    token.ThrowIfCancellationRequested();
                    if (confirmed.TryGetValue(row.Path, out var number)) updates.Add((row, number));
                }
            }
            return (updates, groups.Count);
        }, token).ConfigureAwait(true);

        for (var i = 0; i < matches.Count; i++)
        {
            if (i > 0 && i % 256 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
            token.ThrowIfCancellationRequested();
            var (row, number) = matches[i];
            row.ConfirmedGroup = number;
        }
        token.ThrowIfCancellationRequested();
        _confirmedGroups = groupCount;
        OnPropertyChanged(nameof(Summary));
    }

    internal void Relocalize()
    {
        if (View != null)
            foreach (var header in View.Headers) header.Relocalize();
        OnPropertyChanged(nameof(Summary));
    }

    private void Expand(bool expanded)
    {
        if (View == null) return;
        foreach (var header in View.Headers) header.IsExpanded = expanded;
    }
}

internal sealed class CandidateRow(string path, FileGroupHeader group) : ObservableObject
{
    public string Path => path;
    public FileGroupHeader Group => group;
    public int? ConfirmedGroup { get; internal set => SetProperty(ref field, value); }
}
