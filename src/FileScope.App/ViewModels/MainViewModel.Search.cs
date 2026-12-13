using System.Windows.Threading;

namespace FileScope.App.ViewModels;

public sealed partial class MainViewModel
{
    private CancellationTokenSource? _textSearch;
    private Dictionary<FileRowViewModel, SearchHit>? _textMatches;
    private bool _refreshTextWhenIdle;
    public bool IsFiltering => _textSearch != null;

    private void StartTextSearch(bool debounce)
    {
        var previous = _textSearch;
        var search = new CancellationTokenSource();
        _textSearch = search;
        previous?.Cancel();
        if (previous == null) NotifyFilterState();
        _ = FindTextMatchesAsync(_query, debounce, search);
    }

    private async Task FindTextMatchesAsync(string query, bool debounce, CancellationTokenSource search)
    {
        using (search)
        {
            var token = search.Token;
            try
            {
                if (debounce) await Task.Delay(200, token);
                else await Dispatcher.Yield(DispatcherPriority.Background);
                token.ThrowIfCancellationRequested();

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
                if (ReferenceEquals(_textSearch, search))
                {
                    _textSearch = null;
                    NotifyFilterState();
                }
            }
        }
    }

    // Publish markers and membership together, only after the latest search has completed.
    private void PublishTextMatches(Dictionary<FileRowViewModel, SearchHit>? matches)
    {
        if (_textMatches != null)
        {
            foreach (var (row, hit) in _textMatches)
            {
                if (hit != SearchHit.Direct && matches?.ContainsKey(row) != true) row.MatchHint = null;
            }
        }
        if (matches != null)
        {
            foreach (var (row, hit) in matches)
            {
                row.MatchHint = hit == SearchHit.Direct ? null : hit;
            }
        }
        _textMatches = matches;
        PublishView();
    }

    private void CancelTextSearch()
    {
        if (_textSearch == null) return;
        var search = _textSearch;
        _textSearch = null;
        search.Cancel();
        NotifyFilterState();
    }

    private void NotifyFilterState()
    {
        OnPropertyChanged(nameof(IsFiltering));
        NotifyMoveSelectionChanged();
    }
}
