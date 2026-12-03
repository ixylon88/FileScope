using System.Windows.Data;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

internal sealed class CandidateOverviewViewModel : ObservableObject
{
    private readonly List<FileGroupHeader> _groups = [];
    private List<CandidateRow> _rows = [];
    private int? _confirmedGroups;

    public bool IsReady { get; private set; }
    public ListCollectionView? View { get; private set => SetProperty(ref field, value); }
    public RelayCommand ExpandAllGroupsCommand => field ??= new(() => Expand(true), () => _groups.Count > 0);
    public RelayCommand CollapseAllGroupsCommand => field ??= new(() => Expand(false), () => _groups.Count > 0);

    public string Summary
    {
        get
        {
            var strings = LocalizationService.Instance;
            if (!IsReady) return strings["CandidateWaiting"];
            return _confirmedGroups is int count
                ? strings.Format("CandidateFinishedSummary", _rows.Count, _groups.Count, count)
                : strings.Format("CandidateSummary", _rows.Count, _groups.Count);
        }
    }

    internal void Prepare(IReadOnlyList<SizeCandidateGroup> groups)
    {
        if (IsReady) return;

        _rows = new(groups.Sum(group => group.Paths.Count));
        foreach (var group in groups.OrderByDescending(group => group.Paths.Count).ThenBy(group => group.SizeInBytes))
        {
            var header = new FileGroupHeader(group.SizeInBytes);
            _groups.Add(header);
            foreach (var path in group.Paths) _rows.Add(new(path, header));
        }

        IsReady = true;
        var view = new ListCollectionView(_rows) { IsDataInGroupOrder = true };
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CandidateRow.Group)));
        View = view;
        OnPropertyChanged(nameof(Summary));
        ExpandAllGroupsCommand.NotifyCanExecuteChanged();
        CollapseAllGroupsCommand.NotifyCanExecuteChanged();
    }

    internal void Complete(IReadOnlyList<FoundFile> files)
    {
        var confirmed = files.Where(file => file.Group > 0).ToDictionary(file => file.Path, file => file.Group, StringComparer.Ordinal);
        foreach (var row in _rows)
            if (confirmed.TryGetValue(row.Path, out var number)) row.ConfirmedGroup = number;

        _confirmedGroups = confirmed.Values.Distinct().Count();
        OnPropertyChanged(nameof(Summary));
    }

    internal void Relocalize()
    {
        foreach (var group in _groups) group.Relocalize();
        OnPropertyChanged(nameof(Summary));
    }

    private void Expand(bool expanded)
    {
        foreach (var group in _groups) group.IsExpanded = expanded;
    }
}

internal sealed class CandidateRow(string path, FileGroupHeader group) : ObservableObject
{
    public string Path => path;
    public FileGroupHeader Group => group;
    public int? ConfirmedGroup { get; internal set => SetProperty(ref field, value); }
}
