namespace FileScope.AppServices;

/// <summary>One cancellable job. Only a window close needs to wait for the job to finish.</summary>
internal sealed class WindowJob : IDisposable
{
    private readonly CancellationTokenSource _source = new();
    private TaskCompletionSource? _stopped;

    internal CancellationToken Token => _source.Token;
    internal bool IsCancellationRequested => _source.IsCancellationRequested;
    internal bool CloseRequested => _stopped != null;

    internal void Cancel()
    {
        if (!IsCancellationRequested) _source.Cancel();
    }

    internal Task CancelForCloseAsync()
    {
        _stopped ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        Cancel();
        return _stopped.Task;
    }

    public void Dispose()
    {
        _source.Dispose();
        _stopped?.TrySetResult();
    }
}
