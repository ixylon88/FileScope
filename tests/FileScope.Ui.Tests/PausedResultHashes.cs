using System.Windows.Threading;

namespace FileScope.Ui.Tests;

internal sealed class PausedResultHashes(Dispatcher dispatcher, ManualResetEventSlim entered, ManualResetEventSlim release)
    : Dictionary<ChecksumAlgorithm, string>, IReadOnlyDictionary<ChecksumAlgorithm, string>
{
    private int _worker;
    internal bool ReadOnDispatcher { get; private set; }
    int IReadOnlyCollection<KeyValuePair<ChecksumAlgorithm, string>>.Count
    {
        get
        {
            if (!entered.IsSet)
            {
                ReadOnDispatcher = dispatcher.CheckAccess();
                _worker = Environment.CurrentManagedThreadId;
                entered.Set();
                if (!ReadOnDispatcher && !release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
            }
            return Count;
        }
    }

    // FileScope yields on the dispatcher while copying rows. Its eventual
    // worker continuation need not use the caller's synchronization context.
    // Watch the post from the blocked worker itself, not unrelated UI traffic.
    internal void ReleaseAndWaitForCallback()
    {
        Assert.IsTrue(entered.IsSet && !ReadOnDispatcher);
        DispatcherOperation? callback = null;
        void Posted(object? sender, DispatcherHookEventArgs args)
        {
            if (Environment.CurrentManagedThreadId == _worker)
                Interlocked.CompareExchange(ref callback, args.Operation, null);
        }

        dispatcher.Hooks.OperationPosted += Posted;
        try
        {
            release.Set();
            WpfTestHost.PumpUntil(() => Volatile.Read(ref callback)?.Status == DispatcherOperationStatus.Completed);
        }
        finally { dispatcher.Hooks.OperationPosted -= Posted; }
    }
}
