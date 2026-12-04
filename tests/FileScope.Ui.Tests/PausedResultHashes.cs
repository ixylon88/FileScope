using System.Windows.Threading;
using FileScope.Core.Models;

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
