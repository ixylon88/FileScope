using FileScope.Core.Metadata;

namespace FileScope.AppServices;

/// <summary>Optional work owned by the selected row, such as DuplicateFinder's hard-link check.</summary>
internal interface IDeferredFileDetails
{
    Task LoadDetailsAsync(CancellationToken token);
}

/// <summary>Each window owns one pending request for its expanded selection.</summary>
internal static class FileDetailsLoader
{
    internal static void Attach(SelectedFileDetails panel) =>
        Attach(panel, (path, token) => Task.Run(() => ZoneIdentifier.Read(path, token), token));

    internal static void Attach(SelectedFileDetails panel, Func<string, CancellationToken, Task<ZoneIdentifierResult>> readOrigin)
    {
        CancellationTokenSource? current = null;
        panel.ExpandedFileChanged += FileChanged;

        void FileChanged(object? sender, string? path)
        {
            current?.Cancel();
            if (path != null) _ = LoadAsync(path, panel.DataContext as IDeferredFileDetails);
        }

        async Task LoadAsync(string path, IDeferredFileDetails? row)
        {
            using var request = new CancellationTokenSource();
            current = request;
            try
            {
                // Holding an arrow key should not open a stream for every row the selection passes.
                await Task.Delay(120, request.Token).ConfigureAwait(true);
                await Task.WhenAll(ShowOriginAsync(path, request.Token),
                    row?.LoadDetailsAsync(request.Token) ?? Task.CompletedTask).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(current, request)) current = null; }
        }

        async Task ShowOriginAsync(string path, CancellationToken token)
        {
            var origin = await readOrigin(path, token).ConfigureAwait(true);
            if (!token.IsCancellationRequested) panel.ShowOrigin(origin);
        }
    }
}
