namespace FileScope.Shared.Infrastructure;

/// <summary>Orders saves submitted by a window, including the last save before it closes.</summary>
public sealed class SettingsWriter
{
    public Task Pending { get; private set; } = Task.CompletedTask;

    public Task<bool> EnqueueAsync(Func<Task<bool>> write)
    {
        var next = AfterAsync(Pending, write);
        Pending = next;
        return next;
    }

    private static async Task<bool> AfterAsync(Task previous, Func<Task<bool>> write)
    {
        await previous.ConfigureAwait(true);
        return await write().ConfigureAwait(true);
    }
}
