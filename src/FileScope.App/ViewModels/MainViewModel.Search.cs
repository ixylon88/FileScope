using System.Windows.Threading;

namespace FileScope.App.ViewModels;

public sealed partial class MainViewModel
{
    private CancellationTokenSource? _filter;
    private bool _refreshViewWhenIdle;
    public bool IsFiltering => _filter != null;

    private void StartFilter(bool debounce)
    {
        var previous = _filter;
        var search = new CancellationTokenSource();
        _filter = search;
        previous?.Cancel();
        if (previous == null) NotifyFilterState();
        _ = ApplyFilterAsync(_query, debounce, search);
    }

    private async Task ApplyFilterAsync(string query, bool debounce, CancellationTokenSource search)
    {
        using (search)
        {
            var token = search.Token;
            try
            {
                if (debounce) await Task.Delay(200, token);
                else await Dispatcher.Yield(DispatcherPriority.Background);
                token.ThrowIfCancellationRequested();

                // Let input and newer settings win before WPF re-sorts a large
                // view. With no text there is no search snapshot to build.
                if (query.Length == 0)
                {
                    PublishTextMatches(null);
                    return;
                }

                var language = _strings.Snapshot();
                var rows = new (FileRowViewModel Row, FileRowViewModel.DisplayState State)[Rows.Count];
                for (var index = 0; index < rows.Length; index++)
                {
                    if (index > 0 && index % 1024 == 0)
                    {
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        token.ThrowIfCancellationRequested();
                    }
                    var row = Rows[index];
                    rows[index] = (row, row.CaptureDisplayState());
                }

                var matches = await Task.Run(() =>
                {
                    var found = new Dictionary<FileRowViewModel, SearchHit>();
                    foreach (var (row, state) in rows)
                    {
                        token.ThrowIfCancellationRequested();
                        if (state.FindMatch(query, language) is { } hit) found[row] = hit;
                    }
                    return found;
                }, token);
                token.ThrowIfCancellationRequested();
                PublishTextMatches(matches);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!token.IsCancellationRequested)
                {
                    PublishTextMatches([]);
                    OnCommandError(ex);
                }
            }
            finally
            {
                if (ReferenceEquals(_filter, search))
                {
                    _filter = null;
                    NotifyFilterState();
                }
            }
        }
    }

    // Publish markers and membership together, only after the latest search has completed.
    private void PublishTextMatches(Dictionary<FileRowViewModel, SearchHit>? matches)
    {
        var previous = _rows.Presentation.Matches;
        _rows.Presentation.Matches = matches;
        if (previous != null || matches != null)
        {
            NotifyBoundRows(row => row.NotifyMatchHint(previous));
        }
        PublishView();
    }

    private void CancelPendingFilter()
    {
        if (_filter == null) return;
        var search = _filter;
        _filter = null;
        search.Cancel();
        NotifyFilterState();
    }

    private void NotifyFilterState()
    {
        OnPropertyChanged(nameof(IsFiltering));
        NotifyMoveSelectionChanged();
    }
}
