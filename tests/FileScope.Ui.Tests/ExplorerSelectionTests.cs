using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using FileScope.Core.Files;
using System.Runtime.InteropServices;
using System.Windows;
using FileScope.App;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    private static readonly string[] SlowSelection = [@"C:\slow\one", @"C:\slow\two"];
    private static readonly bool[] SelectionOrders = [false, true];
    private static readonly string[] SensitiveFolderContents = ["first", "second", "one", "two"];

    [TestMethod]
    public Task ExplorerOptionsSaveCancelAndResetOnlyFileScopesVerb() => WpfTestHost.RunAsync((_, strings) =>
    {
        using var options = CreateOptions(strings);
        ExplorerMenuChecks.Check("FileScope", registration => new OptionsWindow(options, registration));
    });

    [TestMethod]
    public Task CancellingDuringExplorerClassificationLeavesTheDispatcherResponsive() => WpfTestHost.RunAsync((app, strings) =>
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scanner = new ClassifyingScanner(path =>
        {
            Assert.IsFalse(app.Dispatcher.CheckAccess());
            entered.TrySetResult();
            Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(15)));
            return false;
        });
        var confirmation = new TestConfirmation();
        var analysis = new ImmediateAnalysis();
        using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, CreateOptions(strings), scanner,
            confirmation: confirmation);
        vm.DropFilesCommand.Execute(SlowSelection);
        try
        {
            WpfTestHost.PumpUntil(() => entered.Task.IsCompleted);
            Assert.IsTrue(vm.CancelCommand.CanExecute(null));
            vm.CancelCommand.Execute(null);
        }
        finally { release.Set(); }
        WpfTestHost.PumpUntil(() => !vm.IsBusy);
        Assert.IsEmpty(vm.Rows);
        Assert.AreEqual((0, 0), (analysis.Calls, confirmation.Calls));
        Assert.AreEqual(strings["IntakeCancelled"], vm.StatusText);
    });

    private sealed class ClassifyingScanner(Func<string, bool> classify) : IFolderScanner
    {
        public bool IsDirectory(string path) => classify(path);
        public FolderScanResult Scan(string folderPath, CancellationToken token) => throw new NotSupportedException();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ExplorerKeepsEveryDistinctFileAndFolderName(bool caseSensitive)
    {
        var root = Directory.CreateTempSubdirectory("FileScope case ");
        try
        {
            if (caseSensitive)
            {
                using var fsutil = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "fsutil.exe"))
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    ArgumentList = { "file", "setCaseSensitiveInfo", root.FullName, "enable" }
                })!;
                await fsutil.WaitForExitAsync();
                if (fsutil.ExitCode != 0) Assert.Inconclusive("This volume or account cannot enable per-directory case sensitivity.");
            }
            var a = Path.Combine(root.FullName, "Probe.bin");
            var b = Path.Combine(root.FullName, "probe.bin");
            File.WriteAllText(a, "first");
            if (caseSensitive) File.WriteAllText(b, "second");
            var first = Directory.CreateDirectory(Path.Combine(root.FullName, "Folder")).FullName;
            var second = Directory.CreateDirectory(Path.Combine(root.FullName, "folder")).FullName;
            File.WriteAllText(Path.Combine(first, "one.bin"), "one");
            if (caseSensitive) File.WriteAllText(Path.Combine(second, "two.bin"), "two");

            await WpfTestHost.RunAsync((_, strings) =>
            {
                foreach (var reverse in SelectionOrders)
                {
                    var analysis = new ImmediateAnalysis();
                    using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, CreateOptions(strings), new FolderScanner(),
                        confirmation: new TestConfirmation { Answer = true });
                    var paths = new[] { a, b, first, second };
                    if (reverse) Array.Reverse(paths);
                    vm.DropFilesCommand.Execute(paths);
                    WpfTestHost.PumpUntil(() => !vm.IsBusy);
                    Assert.AreEqual(caseSensitive ? 4 : 2, analysis.Calls);
                    vm.BrowseCommand.Execute(new[] { b, a });
                    WpfTestHost.PumpUntil(() => !vm.IsBusy);
                    Assert.AreEqual(caseSensitive ? 4 : 2, analysis.Calls);
                    if (caseSensitive)
                        CollectionAssert.AreEquivalent(SensitiveFolderContents,
                            vm.Rows.Select(row => File.ReadAllText(row.FullPath)).ToArray());
                }
            });
        }
        finally { root.Delete(true); }
    }

    [TestMethod]
    public Task ExplorerComActivationDeliversOneCompleteUnicodeSelection() => WpfTestHost.RunAsync((app, _) =>
    {
        var id = Guid.NewGuid();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receive = ExplorerSelection.ReceiveAsync(id, () =>
        {
            Assert.IsFalse(app.Dispatcher.CheckAccess());
            ready.SetResult();
        });
        WpfTestHost.PumpUntil(() => ready.Task.IsCompleted || receive.IsCompleted);
        Assert.IsTrue(ready.Task.IsCompletedSuccessfully);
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
