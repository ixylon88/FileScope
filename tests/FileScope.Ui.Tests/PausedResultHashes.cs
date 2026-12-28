using System.Windows.Threading;

namespace FileScope.Ui.Tests;

internal sealed class PausedResultHashes(Dispatcher dispatcher, ManualResetEventSlim entered, ManualResetEventSlim release)
    : Dictionary<ChecksumAlgorithm, string>, IReadOnlyDictionary<ChecksumAlgorithm, string>
{
    internal bool ReadOnDispatcher { get; private set; }
    int IReadOnlyCollection<KeyValuePair<ChecksumAlgorithm, string>>.Count
    {
        get
        {
            if (!entered.IsSet)
            {
                ReadOnDispatcher = dispatcher.CheckAccess();
                entered.Set();
                if (!ReadOnDispatcher && !release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
            }
            return Count;
        }
    }
}

// IsFiltering describes only the latest request. Forward the old search's
// callbacks to the real dispatcher and observe its return after release.
internal sealed class SearchCallbacks(SynchronizationContext dispatcher, ManualResetEventSlim release) : SynchronizationContext
{
    internal bool Returned { get; private set; }

    internal void Run(Action action)
    {
        var previous = Current;
        try
        {
            SetSynchronizationContext(this);
            action();
        }
        finally { SetSynchronizationContext(previous); }
    }

    public override void Post(SendOrPostCallback d, object? state) => dispatcher.Post(_ =>
    {
        Run(() => d(state));
        if (release.IsSet) Returned = true;
    }, null);
}
