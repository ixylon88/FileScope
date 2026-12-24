namespace FileScope.AppServices;

/// <summary>Resolves the live row selection when a file action is invoked.</summary>
public sealed class FileShellCommands<TRow>(IFileShellService shell, Func<TRow?> selectedRow, Func<IEnumerable<TRow>> selectedRows,
    Func<TRow, string> pathOf, Predicate<TRow> stillListed, Action errorChanged, Action<Exception> onError) where TRow : class
{
    private (string Key, string? Path)? _error;

    public AsyncRelayCommand Open => field ??= SingleFile(path => shell.TryOpenAsync(path, chooseApplication: false), "FileOpenError");
    public AsyncRelayCommand OpenWith => field ??= SingleFile(path => shell.TryOpenAsync(path, chooseApplication: true), "FileOpenError");
    public AsyncRelayCommand Properties => field ??= SingleFile(shell.TryShowPropertiesAsync, "FilePropertiesError");
    public AsyncRelayCommand Explorer => field ??= SingleFile(shell.TryShowInExplorerAsync, "FileExplorerError");
    public RelayCommand CopyFolderPath => field ??= new(() => CopyPaths(folders: true), HasSelection);
    public RelayCommand CopyFilePath => field ??= new(() => CopyPaths(folders: false), HasSelection);
    public bool HasError => _error.HasValue;
    public string GetErrorText(LocalizationService strings) => _error is { } error
        ? error.Path == null ? strings[error.Key] : strings.Format(error.Key, error.Path)
        : "";

    private AsyncRelayCommand SingleFile(Func<string, Task<bool>> invoke, string errorKey) => new(async _ =>
    {
        if (selectedRow() is not { } row) return;

        var path = pathOf(row);
        var success = await invoke(path).ConfigureAwait(true);
        // A scan or cleanup may have replaced the result while the Shell was opening.
        if (stillListed(row)) SetError(success ? null : (errorKey, path));
    }, onError, _ => selectedRow() is not null);

    private bool HasSelection() => selectedRows().Any();

    private void CopyPaths(bool folders)
    {
        // Copy the path as listed, even for an offline drive. Keep case-distinct folders separate.
        var paths = selectedRows().Select(pathOf);
        if (folders) paths = paths.Select(Path.GetDirectoryName).OfType<string>().Distinct(StringComparer.Ordinal);
        var text = string.Join(Environment.NewLine, paths);
        SetError(text.Length > 0 && shell.TryCopyText(text) ? null : ("FileClipboardError", null));
    }

    public void ClearError() => SetError(null);

    private void SetError((string Key, string? Path)? error)
    {
        if (_error == error) return;

        _error = error;
        errorChanged();
    }

    public void NotifyCanExecuteChanged()
    {
        Open.NotifyCanExecuteChanged();
        OpenWith.NotifyCanExecuteChanged();
        Properties.NotifyCanExecuteChanged();
        Explorer.NotifyCanExecuteChanged();
        CopyFolderPath.NotifyCanExecuteChanged();
        CopyFilePath.NotifyCanExecuteChanged();
    }
}
