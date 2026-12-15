namespace FileScope.UI.Infrastructure;

/// <summary>One cancellable job. Only a window close needs to wait for the job to finish.</summary>
public sealed class WindowJob : IDisposable
{
    private readonly CancellationTokenSource _source = new();
    private TaskCompletionSource? _stopped;

    public CancellationToken Token => _source.Token;
    public bool IsCancellationRequested => _source.IsCancellationRequested;
    public bool CloseRequested => _stopped != null;

    public void Cancel()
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
