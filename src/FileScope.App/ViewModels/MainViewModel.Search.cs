using System.Windows.Threading;

namespace FileScope.App.ViewModels;

public sealed partial class MainViewModel
{
    private CancellationTokenSource? _textSearch;
    private HashSet<FileRowViewModel>? _textMatches;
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
                    var found = new HashSet<FileRowViewModel>();
                    foreach (var (row, state) in rows)
                    {
                        token.ThrowIfCancellationRequested();
                        if (state.Matches(query, language)) found.Add(row);
                    }
                    return found;
                }, token);
                token.ThrowIfCancellationRequested();
                _textMatches = matches;
                PublishView();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!token.IsCancellationRequested)
                {
                    _textMatches = [];
                    PublishView();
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
