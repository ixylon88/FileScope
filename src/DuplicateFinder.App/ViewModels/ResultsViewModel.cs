using System.Windows.Data;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

public enum ResultKind { AllFiles, Duplicates, Singles, Diagnostics }

public sealed class ResultsViewModel : ObservableObject
{
    private ResultTable _table = new([], null, CancellationToken.None);
    private ResultListView _view;
    private string _searchText = "";
    private string _query = "";
    private ResultKind _kind;
    private SignatureFilter _signature;
    private bool _clearingMarks;

    private HashFormat _hashFormat;

    public ResultsViewModel()
    {
        var strings = LocalizationService.Instance;
        ResultKinds = Enum.GetValues<ResultKind>().Select(kind => new FilterOption<ResultKind>(kind, kind.ToString(), strings)).ToArray();
        SignatureFilters = SignatureFilter.Options(strings);
        _view = new(_table.Ordered, new());
    }

    public IReadOnlyList<FilterOption<ResultKind>> ResultKinds { get; }
    public IReadOnlyList<FilterOption<SignatureFilter>> SignatureFilters { get; }

    public string SearchText { get => _searchText; set => Filter(value, _kind, _signature); }
    public ResultKind SelectedKind { get => _kind; set => Filter(_searchText, value, _signature); }
    public SignatureFilter SelectedSignature { get => _signature; set => Filter(_searchText, _kind, value); }
    public RelayCommand ResetFiltersCommand => field ??= new(() => Filter("", ResultKind.AllFiles, SignatureFilter.All));
    public RelayCommand ClearMarksCommand => field ??= new(ClearMarks, () => HasEditableMarks);
    public RelayCommand ExpandAllGroupsCommand => field ??= new(() => SetDuplicateGroupsExpanded(true), HasDuplicateGroupsInView);
    public RelayCommand CollapseAllGroupsCommand => field ??= new(() => SetDuplicateGroupsExpanded(false), HasDuplicateGroupsInView);

    public int VisibleCount => View.Count;
    public ListCollectionView View => _view;
    public IReadOnlyList<ResultRow> Rows => _table.Rows;
    public int MarkedCount => _table.Marks.Count;

    public bool IsBusy
    {
        get;
        internal set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(CanMark));
            ClearMarksCommand.NotifyCanExecuteChanged();
        }
    }

    public bool CanMark => !IsBusy;
    internal bool HasEditableMarks => CanMark && MarkedCount > 0;

    public void Replace(IEnumerable<FoundFile> files)
    {
        var table = ResultTable.FromFiles(files, _hashFormat, View.Culture, CancellationToken.None);
        Install(table, ResultListView.Prepare(table.Ordered, CurrentFilter.Matches, CancellationToken.None));
    }

    internal async Task ReplaceAsync(IReadOnlyList<FoundFile> files, CancellationToken token)
    {
        var format = _hashFormat;
        var culture = View.Culture;
        var table = await Task.Run(() => ResultTable.FromFiles(files, format, culture, token), token).ConfigureAwait(true);
        ResultFilter filter;
        ResultListView.Display display;
        do
        {
            filter = CurrentFilter;
            display = await Task.Run(() => ResultListView.Prepare(table.Ordered, filter.Matches, token), token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
        }
        while (filter != CurrentFilter);

        // The existing table, its marks and its selection survive cancellation until this single handover.
        Install(table, display);
    }

    private IEnumerable<ResultGroup> DuplicateGroupsInView()
    {
        // Number zero holds the single files. Numbered groups qualify even if the filter shows just one member.
        foreach (var group in View.Groups.Cast<CollectionViewGroup>())
        {
            if (group.Name is ResultGroup { Number: > 0 } duplicate) yield return duplicate;
        }
    }

    private bool HasDuplicateGroupsInView() => DuplicateGroupsInView().Any();

    private void SetDuplicateGroupsExpanded(bool expanded)
    {
        foreach (var group in DuplicateGroupsInView()) group.IsExpanded = expanded;
    }

    public void SetHashFormat(HashFormat format)
    {
        if (!Enum.IsDefined(format)) throw new ArgumentOutOfRangeException(nameof(format));
        if (_hashFormat == format) return;
        _hashFormat = format;
        foreach (var row in Rows) row.SetHashFormat(format);
        if (_query.Length != 0) RefreshView();
    }

    public void Relocalize()
    {
        foreach (var option in ResultKinds) option.RefreshLanguage();
        foreach (var option in SignatureFilters) option.RefreshLanguage();
        foreach (var group in _table.Groups.Values) group.Relocalize();
        foreach (var row in Rows) row.Relocalize();

        RefreshView();
    }

    public void RemoveMoved(IReadOnlyList<RecycleResult> result)
    {
        if (result.Count == 0) return;

        var moved = new HashSet<ResultRow>();
        var filterUsesDiagnostics = _kind == ResultKind.Diagnostics || _query.Length > 0;
        var visibilityChanged = false;
        var filter = CurrentFilter;
        foreach (var outcome in result)
        {
            if (!_table.ByFile.TryGetValue(outcome.File, out var row)) continue;
            foreach (var missingCopy in outcome.MissingCopies) _table.MissingPaths.Add(missingCopy);
            if (outcome.Moved)
            {
                moved.Add(row);
                continue;
            }
            if (outcome.Reason == null || outcome == row.RecycleFailure) continue;

            if (outcome.NotFound?.Path is { } missing) _table.MissingPaths.Add(missing);
            var wasVisible = filterUsesDiagnostics && filter.Matches(row);
            row.RecycleFailure = outcome;
            if (filterUsesDiagnostics && wasVisible != filter.Matches(row))
            {
                _view.SetVisible(row, !wasVisible);
                visibilityChanged = true;
            }
        }

        if (moved.Count > 0)
        {
            _clearingMarks = true;
            try { _table.Remove(moved, row => _view.SetVisible(row, false), row => _view.SetVisible(row, filter.Matches(row))); }
            finally { _clearingMarks = false; }
            NotifyMarkedCountChanged();
        }
        if (moved.Count > 0 || visibilityChanged) NotifyVisibleCountChanged();
    }

    private void Install(ResultTable table, ResultListView.Display display)
    {
        var view = new ResultListView(table.Ordered, display);
        _table.Marks.Changed -= MarkChanged;
        _table = table;
        _table.Marks.Changed += MarkChanged;
        _view = view;
        OnPropertyChanged(nameof(View));
        NotifyMarkedCountChanged();
        NotifyVisibleCountChanged();
    }

    private void MarkChanged()
    {
        if (!_clearingMarks) NotifyMarkedCountChanged();
    }

    private void ClearMarks()
    {
        // Update each checkbox, then refresh the commands and status once for the whole list.
        _clearingMarks = true;
        try
        {
            foreach (var row in Rows) row.Marked = false;
        }
        finally
        {
            _clearingMarks = false;
            NotifyMarkedCountChanged();
        }
    }

    private void NotifyMarkedCountChanged()
    {
        OnPropertyChanged(nameof(MarkedCount));
        ClearMarksCommand.NotifyCanExecuteChanged();
    }

    public void Filter(string text, ResultKind kind, SignatureFilter signature)
    {
        // Keep the user's spaces in the editor. Compare the trimmed query once per edit.
        var query = text.Trim();
        var refresh = query != _query || kind != _kind || signature != _signature;
        _query = query;

        SetProperty(ref _searchText, text, nameof(SearchText));
        SetProperty(ref _kind, kind, nameof(SelectedKind));
        SetProperty(ref _signature, signature, nameof(SelectedSignature));
        if (refresh) RefreshView();
    }

    private void RefreshView()
    {
        _view.Refilter(CurrentFilter.Matches);
        NotifyVisibleCountChanged();
    }

    private void NotifyVisibleCountChanged()
    {
        OnPropertyChanged(nameof(VisibleCount));
        ExpandAllGroupsCommand.NotifyCanExecuteChanged();
        CollapseAllGroupsCommand.NotifyCanExecuteChanged();
    }

    private ResultFilter CurrentFilter => new(_query, _kind, _signature);

    private readonly record struct ResultFilter(string Query, ResultKind Kind, SignatureFilter Signature)
    {
        internal bool Matches(ResultRow row)
        {
            var kindMatches = Kind switch
            {
                ResultKind.AllFiles => true,
                ResultKind.Duplicates => row.CurrentGroup != 0,
                ResultKind.Singles => row.CurrentGroup == 0,
                ResultKind.Diagnostics => row.Diagnostic != null || row.File.Streams == StreamComparison.Unknown,
                _ => false
            };
            var query = Query;
            return kindMatches && Signature.Matches(row.File.Embedded.Status, row.File.Embedded.RevocationMode, row.CatalogResult)
                && (query.Length == 0 || row.File.Path.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || row.Signature.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || row.MatchesHash(query)
                    || row.File.Embedded.Certificate?.Publisher.Contains(query, StringComparison.OrdinalIgnoreCase) == true
                    || row.Diagnostic?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
                    || row.File.Catalogs?.Matches.Any(m => m.Path.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || m.Trust.Certificate?.Publisher.Contains(query, StringComparison.OrdinalIgnoreCase) == true) == true);
        }
    }

    public (CleanupPlan Filtered, CleanupPlan All) CreateCleanupPlans()
    {
        var all = CleanupPlan.Create(Rows.Select(row => row.File));
        if (all.Items.Count == 0 || View.Count == Rows.Count) return (all, all);

        // The collection view includes rows in collapsed groups. Filter only the removals
        // so each candidate keeps its reference copy from the complete scan.
        var visible = View.Cast<ResultRow>().Where(row => row.File.Variant > 0).Select(row => row.File).ToHashSet();
        var filtered = new CleanupPlan(all.Items.Where(item => visible.Contains(item.File)).ToArray());
        return (filtered, all);
    }

    public IReadOnlyList<CleanupItem> Manual() => Rows.Where(r => r.Marked).Select(r => new CleanupItem(r.File, null)).ToArray();

    public int LastCopiesSelected()
    {
        // A failed action can name its candidate, a keeper or a named stream. Only an exact
        // diagnosed file path rules out that copy, including when its row is hidden by a filter.
        var copies = Rows.Where(row => !_table.MissingPaths.Contains(row.File.Path));
        var singles = copies.Count(r => r.File.Variant == 0 && r.Marked);
        var variants = copies.Where(r => r.File.Variant > 0).GroupBy(r => r.File.Variant);
        return singles + variants.Count(group => group.All(r => r.Marked));
    }
}
