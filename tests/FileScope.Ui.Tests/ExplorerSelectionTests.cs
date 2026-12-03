using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Windows;
using FileScope.App;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public Task ExplorerOptionsSaveCancelAndResetOnlyFileScopesVerb() => WpfTestHost.RunAsync((_, strings) =>
    {
        using var options = CreateOptions(strings);
        ExplorerMenuChecks.Check("FileScope", registration => new OptionsWindow(options, registration));
    });

    [TestMethod]
    public Task ExplorerComActivationDeliversOneCompleteUnicodeSelection() => WpfTestHost.RunAsync((_, _) =>
    {
        var id = Guid.NewGuid();
        var receive = ExplorerSelection.ReceiveAsync(id);
        var paths = Enumerable.Range(0, 125).Select(i => $@"C:\Users\Test\a & b Ω\{i:D3}.bin").Append(@"C:\選択したフォルダー").ToArray();
        var invoke = Task.Run(() =>
        {
            var instance = Activator.CreateInstance(Type.GetTypeFromCLSID(id, throwOnError: true)!)!;
            try
            {
                var target = (IExplorerDropTarget)instance;
                var files = new StringCollection();
                files.AddRange(paths);
                var data = new DataObject();
                data.SetFileDropList(files);
                uint effect = 3;
                Marshal.ThrowExceptionForHR(target.DragEnter(data, 0, 0, ref effect));
                Assert.AreEqual(1u, effect);
                Marshal.ThrowExceptionForHR(target.Drop(data, 0, 0, ref effect));
            }
            finally { if (Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance); }
        });
        WpfTestHost.PumpUntil(() => invoke.IsCompleted);
        invoke.GetAwaiter().GetResult();
        WpfTestHost.PumpUntil(() => receive.IsCompleted);
        CollectionAssert.AreEqual(paths, receive.GetAwaiter().GetResult());
        Assert.IsTrue(ExplorerSelection.IsRequested([ExplorerSelection.Argument, "-Embedding"]));
        Assert.IsFalse(ExplorerSelection.IsRequested([FileSelectionTransfer.Argument, id.ToString("N")]));
    });
}
