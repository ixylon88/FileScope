using System.Windows.Data;
using System.Windows.Threading;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.ViewModels;

public enum ResultKind { AllFiles, Duplicates, MixedPriorities, MarkedGroups, Singles, Diagnostics }

public sealed class ResultsViewModel : ObservableObject
{
    private ResultTable _table = new([], null, CancellationToken.None);
    private ResultListView _view;
    private string _searchText = "";
    private string _query = "";
    private ResultKind _kind;
    private SignatureFilter _signature;
    private bool _batchingMarks;
    private int _resultsRevision;
    private CancellationTokenSource? _search;
    private ResultFilter _displayFilter = new("", ResultKind.AllFiles, SignatureFilter.All, false);

    internal bool IsFiltering => _search != null;
    internal event Action<Exception>? FilterFailed;

    private HashFormat _hashFormat;

    public ResultsViewModel()
    {
        var strings = LocalizationService.Instance;
        ResultKinds = Enum.GetValues<ResultKind>().Select(kind => new FilterOption<ResultKind>(kind, kind.ToString(), strings)).ToArray();
        SignatureFilters = SignatureFilter.Options(strings);
        _view = new(_table.Order, new());
    }

    public IReadOnlyList<FilterOption<ResultKind>> ResultKinds { get; }
    public IReadOnlyList<FilterOption<SignatureFilter>> SignatureFilters { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value)) return;
            _query = value.Trim();
            if (CurrentFilter == _displayFilter) CancelPendingSearch();
            else QueueTextSearch();
        }
    }
    public ResultKind SelectedKind { get => _kind; set => Filter(_searchText, value, _signature); }
    public SignatureFilter SelectedSignature { get => _signature; set => Filter(_searchText, _kind, value); }
    public bool ShowWholeGroups
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(OnlyMatches));
            if (_query.Length > 0) QueueTextSearch();
            else RefreshView();
        }
    }
    public bool OnlyMatches
    {
        get => !ShowWholeGroups;
        set { if (value) ShowWholeGroups = false; }
    }
    public RelayCommand ShowMatchesCommand => field ??= new(() => ShowWholeGroups = false);
    public RelayCommand ShowGroupsCommand => field ??= new(() => ShowWholeGroups = true);
    public RelayCommand ResetFiltersCommand => field ??= new(() => Filter("", ResultKind.AllFiles, SignatureFilter.All));
    public RelayCommand ExpandAllGroupsCommand => field ??= new(() => SetDuplicateGroupsExpanded(true), HasDuplicateGroupsInView);
    public RelayCommand CollapseAllGroupsCommand => field ??= new(() => SetDuplicateGroupsExpanded(false), HasDuplicateGroupsInView);

    public int VisibleCount => View.Count;
    public ListCollectionView View => _view;
    public IReadOnlyList<ResultRow> Rows => _table.Rows;
    internal FolderPriorities Priorities => _table.Priorities;
    internal IReadOnlySet<string> ExcludedPaths => _table.ExcludedPaths;
    public int MarkedCount => _table.Marks.Count;
    public int HiddenMarks => MarkedCount == 0 || VisibleCount == Rows.Count ? 0 : MarkedCount - _view.VisibleMarks;
    internal int ComparisonCount => _view.ComparisonCount;

    public bool IsBusy
    {
        get;
        internal set
        {
            if (!SetProperty(ref field, value)) return;
            OnPropertyChanged(nameof(CanMark));
        }
    }

    public bool CanMark => !IsBusy;
    internal bool HasEditableMarks => CanMark && MarkedCount > 0;

    public void Replace(IEnumerable<FoundFile> files)
    {
        var table = ResultTable.FromFiles(files, _hashFormat, View.Culture, CancellationToken.None);
        Install(table, CurrentFilter.Prepare(table.GetSearchRows(), LocalizationService.Instance, CancellationToken.None));
    }

    internal sealed record PriorityChange(int Request, ResultFilter Filter, ResultTable.PriorityUpdate Update,
        ResultListView.Display Display, int VisibleMarks);

    private async Task<(ResultRow.SearchEntry[] Entries, bool[] Marked)> CaptureRowsAsync(CancellationToken token)
    {
        var snapshot = new ResultRow.SearchEntry[Rows.Count];
        var marked = new bool[Rows.Count == 0 ? 0 : Rows[^1].ScanIndex + 1];
        await VisitRowsAsync((i, row) =>
        {
            snapshot[i] = row.ForSearch();
            marked[row.ScanIndex] = row.Marked;
        }, token);
        return (snapshot, marked);
    }

    internal async Task<PriorityChange?> PreparePrioritiesAsync(FolderPriorities priorities, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var request = ++_resultsRevision;
        var order = _table.Order;
        var (snapshot, marked) = await CaptureRowsAsync(token);
        if (request != _resultsRevision) return null;

        var update = await Task.Run(() => ResultTable.PreparePriorities(snapshot, priorities, order, token), token)
            .ConfigureAwait(true);
        return await PrepareViewAsync(request, update, marked, token);
    }

    private async Task<PriorityChange?> PrepareViewAsync(int request, ResultTable.PriorityUpdate update,
        bool[] marked, CancellationToken token)
    {
        while (request == _resultsRevision)
        {
            // Reuse the prepared order if the query changes while filtering.
            var filter = CurrentFilter;
            var strings = LocalizationService.Instance.Snapshot();
            var change = await Task.Run(() =>
            {
                var display = filter.Prepare(update.SearchRows, strings, token);
                foreach (var entry in update.SearchRows)
                {
                    token.ThrowIfCancellationRequested();
                    var row = entry.Row;
                    update.State.Items[row.ScanIndex].Hint = display.Hints.GetValueOrDefault(row);
                }
                var visibleMarks = 0;
                foreach (var row in display.Rows)
                {
                    token.ThrowIfCancellationRequested();
                    if (marked[row.ScanIndex]) visibleMarks++;
                }
                return new PriorityChange(request, filter, update, display, visibleMarks);
            }, token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
            if (filter == CurrentFilter && request == _resultsRevision) return change;
        }
        return null;
    }

    internal Task PublishPrioritiesAsync(PriorityChange change)
    {
        if (change.Request != _resultsRevision || change.Filter != CurrentFilter) return Task.CompletedTask;
        _resultsRevision++;
        CancelPendingSearch();
        _displayFilter = CurrentFilter;

        // Commit once, before yielding. From this point cancellation must not
        // leave bindings half notified or roll back an already saved profile.
        var previous = _table.PublishPriorities(change.Update);
        _view.ApplyPrepared(change.Display, change.VisibleMarks);
        NotifyVisibleCountChanged();
        return VisitRowsAsync((_, row) => row.NotifyChanges(previous[row.ScanIndex]), CancellationToken.None);
    }

    internal async Task ReplaceAsync(IReadOnlyList<FoundFile> files, CancellationToken token, FolderPriorities? priorities = null)
    {
        var format = _hashFormat;
        var culture = View.Culture;
        var table = await Task.Run(() => ResultTable.FromFiles(files, format, culture, token, priorities: priorities), token).ConfigureAwait(true);
        ResultFilter filter;
        ResultListView.Display display;
        do
        {
            filter = CurrentFilter;
            var strings = LocalizationService.Instance.Snapshot();
            display = await Task.Run(() => filter.Prepare(table.GetSearchRows(), strings, token), token).ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
        }
        while (filter != CurrentFilter);

        // The existing table, its marks and its selection survive cancellation until this single handover.
        Install(table, display);
    }

    private IEnumerable<ResultGroup> DuplicateGroupsInView()
    {
        // Number zero holds the single files. Numbered groups qualify even if the filter shows just one member.
        foreach (var group in _view.FileGroups.Cast<CollectionViewGroup>())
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
        _resultsRevision++;
        _hashFormat = format;
        foreach (var row in Rows) row.SetHashFormat(format);
        _table.InvalidateSearchRows();
        if (_query.Length != 0 || IsFiltering) RefreshView();
    }

    public void Relocalize()
    {
        _resultsRevision++;
        foreach (var option in ResultKinds) option.RefreshLanguage();
        foreach (var option in SignatureFilters) option.RefreshLanguage();
        foreach (var group in _table.Groups.Values) group.Relocalize();
        foreach (var row in Rows) row.Relocalize();

        RefreshView();
    }

    internal void RemoveFromSession(IEnumerable<ResultRow> selection)
    {
        var removed = selection.Where(row => _table.ByFile.GetValueOrDefault(row.File) == row).ToHashSet();
        if (removed.Count == 0) return;

        foreach (var row in removed) _table.ExcludedPaths.Add(row.File.Path);
        ApplyRowChanges(removed, []);
    }

    internal async Task ApplyRemovalsAsync(ResultRow[] selected, IReadOnlyList<RecycleResult> outcomes,
        Action? committing, CancellationToken token)
    {
        var table = _table;
        await Dispatcher.Yield(DispatcherPriority.Background);
        while (table == _table)
        {
            token.ThrowIfCancellationRequested();
            var revision = ++_resultsRevision;
            var (snapshot, marked) = await CaptureRowsAsync(token);
            if (revision != _resultsRevision) continue;

            var removal = new ResultTable.Removal(table);
            var update = await Task.Run(() => removal.Prepare(snapshot, marked, selected, outcomes, token), token);
            var change = await PrepareViewAsync(revision, update, removal.Marks.Flags, token);
            token.ThrowIfCancellationRequested();
            // Rebase on same-session edits, but never apply old outcomes to a new scan.
            if (change == null || revision != _resultsRevision || change.Filter != CurrentFilter) continue;

            committing?.Invoke();
            _resultsRevision++;
            CancelPendingSearch();
            _displayFilter = change.Filter;
            var previous = removal.Publish(table, update);
            _view.ApplyPrepared(change.Display, change.VisibleMarks);
            NotifyMarkedCountChanged();
            NotifyVisibleCountChanged();
            await VisitRowsAsync((i, row) =>
            {
                row.NotifyRemoval(snapshot[i]);
                row.NotifyChanges(previous[row.ScanIndex]);
            }, CancellationToken.None);
            return;
        }
    }

    private SearchHit? FindMatch(ResultRow row) => _displayFilter.FindMatch(row.ForSearch(), LocalizationService.Instance);

    private bool NeedsGroupRefresh(ResultRow row) => row.CurrentGroup > 0 &&
        (_displayFilter.IncludePeers || _displayFilter.Kind is ResultKind.MixedPriorities or ResultKind.MarkedGroups);

    public void RemoveMoved(IReadOnlyList<RecycleResult> result)
    {
        if (result.Count == 0) return;

        var moved = new HashSet<ResultRow>();
        var filter = _displayFilter;
        var affectedGroups = new HashSet<int>();
        var filterUsesDiagnostics = filter.Kind == ResultKind.Diagnostics || filter.Query.Length > 0;
        var visibilityChanged = false;
        foreach (var outcome in result)
        {
            if (!_table.ByFile.TryGetValue(outcome.File, out var row)) continue;
            ResultTable.RecordEvidence(outcome, _table.UnavailableCopies, _table.UnconfirmedTransfers);
            if (outcome.Moved)
            {
                moved.Add(row);
                continue;
            }
            var updateGroup = NeedsGroupRefresh(row);
            if (updateGroup) affectedGroups.Add(row.CurrentGroup);
            if (outcome.Reason == null || outcome == row.RecycleFailure) continue;

            var checkRow = filterUsesDiagnostics && !updateGroup;
            row.RecycleFailure = outcome;
            if (checkRow)
            {
                // A new diagnostic can change the tooltip even if the row stays visible.
                _view.SetMatch(row, FindMatch(row));
                visibilityChanged = true;
            }
        }

        ApplyRowChanges(moved, affectedGroups, visibilityChanged);
    }

    private void ApplyRowChanges(HashSet<ResultRow> removed, HashSet<int> affectedGroups, bool visibilityChanged = false)
    {
        _resultsRevision++;
        if (removed.Count > 0)
        {
            foreach (var row in removed)
                if (NeedsGroupRefresh(row)) affectedGroups.Add(row.CurrentGroup);

            _batchingMarks = true;
            try
            {
                _table.Remove(removed, row => _view.SetMatch(row, null),
                    row => _view.SetMatch(row, FindMatch(row)));
            }
            finally { _batchingMarks = false; }
        }
        foreach (var number in affectedGroups) RefreshGroup(number);
        if (removed.Count > 0) NotifyMarkedCountChanged();
        if (removed.Count > 0 || visibilityChanged || affectedGroups.Count > 0) NotifyVisibleCountChanged();
        _table.InvalidateSearchRows();
        if (IsFiltering) QueueTextSearch();
    }

    private void Install(ResultTable table, ResultListView.Display display)
    {
        _resultsRevision++;
        CancelPendingSearch();
        _displayFilter = CurrentFilter;
        var view = new ResultListView(table.Order, display);
        _table.Marks.Changed -= MarkChanged;
        _table = table;
        _table.Marks.Changed += MarkChanged;
        _view = view;
        OnPropertyChanged(nameof(View));
        NotifyMarkedCountChanged();
        NotifyVisibleCountChanged();
    }

    private void RefreshGroup(int number)
    {
        var members = _table.Members(number);
        if (_displayFilter.IncludePeers)
        {
            var hits = members.ToDictionary(row => row, FindMatch);
            var peer = hits.Values.Any(hit => hit != null) ? SearchHit.Comparison : null;
            foreach (var (row, hit) in hits) _view.SetMatch(row, hit ?? peer);
        }
        else
        {
            foreach (var member in members) _view.SetMatch(member, FindMatch(member));
        }
    }

    private void MarkChanged(ResultRow row)
    {
        if (_batchingMarks) return;
        _resultsRevision++;
        _view.MarkChanged(row);
        // Only the first and last check in a group can change membership in the review view.
        if (row.CurrentGroup > 0 && row.Group!.MarkedCount == (row.Marked ? 1 : 0))
        {
            _table.InvalidateSearchRows();
            if (_displayFilter.Kind == ResultKind.MarkedGroups)
            {
                RefreshGroup(row.CurrentGroup);
                NotifyVisibleCountChanged();
            }
            if (IsFiltering && _kind == ResultKind.MarkedGroups) QueueTextSearch();
        }
        NotifyMarkedCountChanged();
    }

    // Capture in display order so the marked-groups view can be prepared
    // without touching the live sort tree or changing any bound checkbox.
    internal async Task SetAllMarksAsync(bool marked, Action committing, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var revision = ++_resultsRevision;
        var entries = new ResultRow.SearchEntry[Rows.Count];
        var previous = _table.Marks.Flags;
        var values = new ResultRow.Values[previous.Length];
        var index = 0;
        foreach (var row in _table.InDisplayOrder)
        {
            if (index > 0 && index % RowBatchSize == 0)
            {
                await Dispatcher.Yield(DispatcherPriority.Background);
                token.ThrowIfCancellationRequested();
                if (revision != _resultsRevision) return;
            }
            entries[index++] = row.ForSearch();
            values[row.ScanIndex].Source = row.PrioritySource;
        }

        // Preserve the immediate response for a single small batch. Larger
        // sessions yield during capture, filtering and binding notifications.
        var large = entries.Length > RowBatchSize;
        ResultTable.MarkedRows PrepareMarks() => ResultTable.MarkedRows.Prepare(entries, previous.Length, marked, token);
        var next = large ? await Task.Run(PrepareMarks, token).ConfigureAwait(true) : PrepareMarks();
        ResultListView.Display? display = null;
        while (revision == _resultsRevision && _displayFilter.Kind == ResultKind.MarkedGroups)
        {
            var filter = _displayFilter;
            var strings = LocalizationService.Instance.Snapshot();
            ResultListView.Display PrepareView()
            {
                var result = marked ? filter.Prepare(entries, strings, token) : new ResultListView.Display();
                foreach (var entry in entries)
                {
                    token.ThrowIfCancellationRequested();
                    values[entry.Row.ScanIndex].Hint = result.Hints.GetValueOrDefault(entry.Row);
                }
                return result;
            }
            var prepared = large ? await Task.Run(PrepareView, token).ConfigureAwait(true) : PrepareView();
            if (filter != _displayFilter) continue;
            display = prepared;
            break;
        }

        token.ThrowIfCancellationRequested();
        if (revision != _resultsRevision) return;
        // The entire session changes together, including filtered rows and
        // singles. Cancellation before this point leaves every mark intact.
        committing();
        var oldValues = _table.PublishMarks(next, entries, display == null ? null : values);
        if (display != null)
        {
            _view.ApplyPrepared(display, marked ? display.Rows.Count : 0);
            NotifyVisibleCountChanged();
        }
        else
        {
            _view.SetVisibleMarks(marked ? VisibleCount : 0);
        }
        if (IsFiltering && _kind == ResultKind.MarkedGroups) QueueTextSearch();
        NotifyMarkedCountChanged();
        await VisitRowsAsync((_, row) =>
        {
            if (previous[row.ScanIndex] != marked) row.NotifyMarkChanged();
            if (oldValues != null) row.NotifyChanges(oldValues[row.ScanIndex]);
        }, CancellationToken.None);
    }

    private void NotifyMarkedCountChanged() => OnPropertyChanged(nameof(MarkedCount));

    public void Filter(string text, ResultKind kind, SignatureFilter signature)
    {
        // Keep the user's spaces in the editor. Compare the trimmed query once per edit.
        var query = text.Trim();
        _query = query;

        SetProperty(ref _searchText, text, nameof(SearchText));
        SetProperty(ref _kind, kind, nameof(SelectedKind));
        SetProperty(ref _signature, signature, nameof(SelectedSignature));
        if (CurrentFilter != _displayFilter) RefreshView();
        else CancelPendingSearch();
    }

    private ResultListView.Display PrepareDisplay() =>
        _displayFilter.Prepare(_table.GetSearchRows(), LocalizationService.Instance, CancellationToken.None);

    private void RefreshView()
    {
        CancelPendingSearch();
        _displayFilter = CurrentFilter;
        _view.Apply(PrepareDisplay());
        NotifyVisibleCountChanged();
    }

    private void QueueTextSearch()
    {
        var previous = _search;
        var search = new CancellationTokenSource();
        _search = search;
        previous?.Cancel();
        if (previous == null) OnPropertyChanged(nameof(IsFiltering));
        _ = ApplyTextSearchAsync(search);
    }

    private async Task ApplyTextSearchAsync(CancellationTokenSource search)
    {
        using (search)
        {
            var token = search.Token;
            try
            {
                await Task.Delay(200, token).ConfigureAwait(true);
                var rows = _table.GetSearchRows();
                var filter = CurrentFilter;
                var strings = LocalizationService.Instance.Snapshot();
                var display = await Task.Run(() => filter.Prepare(rows, strings, token), token).ConfigureAwait(true);
                token.ThrowIfCancellationRequested();
                _displayFilter = filter;
                _view.Apply(display);
                NotifyVisibleCountChanged();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!token.IsCancellationRequested) FilterFailed?.Invoke(ex);
            }
            finally
            {
                if (ReferenceEquals(_search, search))
                {
                    _search = null;
                    OnPropertyChanged(nameof(IsFiltering));
                }
            }
        }
    }

    internal void CancelPendingSearch()
    {
        if (_search == null) return;
        var search = _search;
        _search = null;
        search.Cancel();
        OnPropertyChanged(nameof(IsFiltering));
    }

    private void NotifyVisibleCountChanged()
    {
        OnPropertyChanged(nameof(VisibleCount));
        ExpandAllGroupsCommand.NotifyCanExecuteChanged();
        CollapseAllGroupsCommand.NotifyCanExecuteChanged();
    }

    private ResultFilter CurrentFilter => new(_query, _kind, _signature, ShowWholeGroups);

    internal readonly record struct ResultFilter(string Query, ResultKind Kind, SignatureFilter Signature, bool WholeGroups)
    {
        internal bool IncludePeers => WholeGroups && Kind != ResultKind.Singles &&
            (Query.Length > 0 || Signature != SignatureFilter.All || Kind == ResultKind.Diagnostics);

        internal ResultListView.Display Prepare(ResultRow.SearchEntry[] rows, LocalizationService strings, CancellationToken token)
        {
            var filter = this;
            return ResultListView.Prepare(rows, entry => filter.FindMatch(entry, strings), IncludePeers, token);
        }

        internal SearchHit? FindMatch(ResultRow.SearchEntry entry, LocalizationService strings)
        {
            var row = entry.Row;
            var kindMatches = Kind switch
            {
                ResultKind.AllFiles => true,
                ResultKind.Duplicates => entry.Group.Number != 0,
                ResultKind.MixedPriorities => entry.MixedPriorities,
                ResultKind.MarkedGroups => entry.MarkedGroup,
                ResultKind.Singles => entry.Group.Number == 0,
                ResultKind.Diagnostics => row.FormatDiagnostic(entry.Failure, strings) != null || row.File.Streams == StreamComparison.Unknown,
                _ => false
            };
            if (!kindMatches || !Signature.Matches(row.File.Embedded.Status, row.File.Embedded.RevocationMode, row.CatalogResult))
            {
                return null;
            }

            const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
            var hit = SearchHit.InPath(row.File.Path, Query, ignoreCase)
                ?? entry.Hashes.Find(Query)
                ?? SearchHit.In(SearchSource.Signature, "SignatureFilterLabel", row.FormatSignature(strings), Query)
                ?? SearchHit.In(SearchSource.Signature, "Publisher", row.File.Embedded.Certificate?.Publisher, Query, ignoreCase);
            if (hit != null) return hit;
            if (row.File.Catalogs is { } catalogs)
            {
                foreach (var catalog in catalogs.Matches)
                {
                    hit = SearchHit.In(SearchSource.Signature, "SearchCatalogPath", catalog.Path, Query, ignoreCase)
                        ?? SearchHit.In(SearchSource.Signature, "SearchCatalogPublisher", catalog.Trust.Certificate?.Publisher, Query, ignoreCase);
                    if (hit != null) return hit;
                }
            }
            return SearchHit.In(SearchSource.Diagnostic, "Diagnostics", row.FormatDiagnostic(entry.Failure, strings), Query, ignoreCase);
        }
    }

    private const int RowBatchSize = 2048;

    // Snapshot reads and binding notifications stay on the dispatcher in short batches.
    private async Task VisitRowsAsync(Action<int, ResultRow> capture, CancellationToken token)
    {
        var rows = Rows;
        for (var i = 0; i < rows.Count; i++)
        {
            if (i > 0 && i % RowBatchSize == 0)
            {
                await Dispatcher.Yield(DispatcherPriority.Background);
                token.ThrowIfCancellationRequested();
            }
            capture(i, rows[i]);
        }
    }

    internal async Task<FolderPriorityEditor> PreparePriorityEditorAsync(CancellationToken token)
    {
        var priorities = Priorities;
        var files = new (FoundFile File, bool IsDuplicate)[Rows.Count];
        // A group can have only one remaining member after session removals.
        // Its original scan number still exists on FoundFile.
        await VisitRowsAsync((i, row) => files[i] = (row.File, row.CurrentGroup > 0), token);
        return await FolderPriorityEditor.PrepareAsync(files, priorities, token);
    }

    internal async Task<CleanupPreview> PrepareCleanupAsync(CleanupRule rule, CancellationToken token)
    {
        var priorities = Priorities;
        var files = new FoundFile[Rows.Count];
        var visible = VisibleCount == files.Length ? null : new FoundFile[VisibleCount];
        var comparisons = 0;
        await VisitRowsAsync((i, row) =>
        {
            files[i] = row.File;
            if (row.IsComparisonCopy) comparisons++;
            // The flat view includes collapsed groups, independent of realized grid containers.
            if (visible != null && i < visible.Length) visible[i] = ((ResultRow)View.GetItemAt(i)).File;
        }, token);

        return await CleanupPreview.PrepareAsync(files, visible, priorities, rule, comparisons, token);
    }

    public IReadOnlyList<CleanupItem> Manual() => Rows.Where(r => r.Marked).Select(r => new CleanupItem(r.File, null)).ToArray();

    public int LastCopiesSelected()
    {
        // Only the diagnosed base path loses its scan identity. An unconfirmed transfer
        // may still be selectable, but cannot serve as the surviving copy for another row.
        var copies = Rows.Where(row => !_table.UnavailableCopies.Contains(row.File.Path));
        var singles = copies.Count(r => r.File.Variant == 0 && r.Marked);
        var variants = copies.Where(r => r.File.Variant > 0).GroupBy(r => r.File.Variant);
        return singles + variants.Count(group => group.Any(r => r.Marked)
            && group.All(r => r.Marked || _table.UnconfirmedTransfers.Contains(r.File.Path)));
    }
}
