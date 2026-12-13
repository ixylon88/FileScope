using System.IO;
using System.Security.Cryptography;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using FileScope.App;
using FileScope.App.Behaviors;
using FileScope.App.Services;
using FileScope.App.ViewModels;
using FileScope.Core.Checksums;
using FileScope.Core.Files;
using FileScope.Core.Services;
using FileScope.Core.Signatures;
using FileScope.TestSupport;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public async Task ClearAndOpenReplacesOnlyAfterPickingAndReadingTheFolder()
    {
        var root = Directory.CreateTempSubdirectory("FileScope-replace-");
        try
        {
            var a = root.CreateSubdirectory("A").FullName;
            var b = root.CreateSubdirectory("B").FullName;
            var first = Path.Combine(a, "first.bin");
            var second = Path.Combine(b, "second.bin");
            File.WriteAllText(first, "a");
            File.WriteAllText(second, "b");
            File.WriteAllText(Path.Combine(b, "ignored.txt"), "ignored");
            await WpfTestHost.RunAsync((app, strings) =>
            {
                var picker = new TestPicker { Folder = a, Files = [first] };
                var store = new PreferencesStore(Path.Combine(root.FullName, "settings.json"));
                MainViewModel Start() => CreateMainViewModel(new ImmediateAnalysis(), picker, strings,
                    new OptionsViewModel(strings, store, new RecordingThemeService()));
                using var vm = Start();
                vm.IntakePattern = @"\.bin$";
                vm.InspectCertificates = false;
                var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
                window.Show();
                window.Width = window.MinWidth;
                DrainDispatcher();
                var box = (CheckBox)window.FindName("ClearBeforeOpeningFolderBox");
                var button = (Button)window.FindName("AddFolderButton");
                var reanalyse = (Button)window.FindName("ReanalyseButton");
                var export = (Button)window.FindName("ExportButton");
                foreach (var language in strings.Languages)
                {
                    strings.SetCulture(language.CultureName);
                    DrainDispatcher();
                    AssertRightOf(button, box);
                    AssertRightOf(reanalyse, export);
                    Assert.Contains(strings["ClearBeforeOpeningFolder"], (string)button.ToolTip);
                }
                Assert.IsFalse(box.IsChecked == true);
                OpenFolder();
                picker.Folder = b;
                OpenFolder();
                var original = vm.Rows.ToArray();
                Assert.HasCount(2, original);

                box.SetCurrentValue(CheckBox.IsCheckedProperty, true);
                PumpUntil(() => vm.Options.PendingWrites.IsCompleted);
                Assert.IsTrue(vm.ClearBeforeOpeningFolder);
                Assert.IsTrue(store.Load().Analysis is { ClearBeforeOpeningFolder: true, InspectCertificates: false });
                picker.Folder = null;
                OpenFolder();
                Assert.IsTrue(vm.Rows.SequenceEqual(original));
                picker.Folder = Path.Combine(root.FullName, "missing");
                OpenFolder();
                Assert.IsTrue(vm.HasError);
                Assert.IsTrue(vm.Rows.SequenceEqual(original));
                picker.Folder = b;
                OpenFolder();
                Assert.IsFalse(vm.HasError, vm.LastError);
                Assert.AreEqual(second, vm.Rows.Single().FullPath);
                Assert.AreNotSame(original[1], vm.Rows.Single());
                Assert.AreEqual(@"\.bin$", vm.IntakePattern);
                Assert.IsFalse(vm.InspectCertificates);
                vm.BrowseCommand.Execute(null);
                PumpUntil(() => vm.IsIdle);
                Assert.HasCount(2, vm.Rows);
                vm.DropFilesCommand.Execute(new[] { Path.Combine(root.FullName, "dropped.bin") });
                PumpUntil(() => vm.IsIdle);
                Assert.HasCount(3, vm.Rows);

                picker.Folder = root.CreateSubdirectory("empty").FullName;
                OpenFolder();
                Assert.IsEmpty(vm.Rows);
                Assert.AreEqual(strings["FolderEmpty"], vm.StatusText);
                window.Close();
                PumpUntil(() => !window.IsVisible);

                using var restarted = Start();
                Assert.IsTrue(restarted.ClearBeforeOpeningFolder);
                restarted.ClearBeforeOpeningFolder = false;
                PumpUntil(() => restarted.Options.PendingWrites.IsCompleted);
                Assert.IsTrue(store.Load().Analysis is { ClearBeforeOpeningFolder: false, InspectCertificates: false });

                static void AssertRightOf(Button left, Control right)
                {
                    Assert.AreSame(left.Parent, right.Parent);
                    var offset = right.TranslatePoint(new(), left);
                    Assert.IsTrue(offset.X >= left.ActualWidth, right.Name);
                    Assert.AreEqual(left.ActualHeight / 2, offset.Y + right.ActualHeight / 2, 1d, right.Name);
                }

                void OpenFolder()
                {
                    vm.AddFolderCommand.Execute(null);
                    PumpUntil(() => vm.IsIdle);
                }
            });
        }
        finally { await TestDirectory.DeleteAsync(root.FullName); }
    }

    [TestMethod]
    public async Task OpenFolderDisplaysRealChecksumsAfterASlowDirectoryRead()
    {
        var root = Directory.CreateTempSubdirectory("FileScope-open-folder-");
        try
        {
            var child = root.CreateSubdirectory("Unterordner");
            var folders = new[] { root.FullName, child.FullName, child.CreateSubdirectory("nested").FullName };
            var expected = new Dictionary<string, string>(StringComparer.Ordinal);
            // Cross multiple UI intake batches. Each path has a different digest.
            for (var i = 0; i < 513; i++)
            {
                var path = Path.Combine(folders[i % folders.Length], $"file-{i:D4}.bin");
                var contents = BitConverter.GetBytes(i);
                File.WriteAllBytes(path, contents);
                expected.Add(path, Convert.ToHexString(SHA256.HashData(contents)));
            }

            await WpfTestHost.RunAsync((app, strings) =>
            {
                using var entered = new ManualResetEventSlim();
                using var release = new ManualResetEventSlim();
                var scanner = new FolderScanner(directory =>
                {
                    if (directory == child.FullName)
                    {
                        Assert.IsFalse(app.Dispatcher.CheckAccess(), "Directory discovery must run off the UI thread.");
                        entered.Set();
                        if (!release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Directory read was never released.");
                    }
                    return false;
                });
                var analysis = new FileAnalysisService(new StreamChecksumService(new ChecksumStrategyFactory()), new WindowsAuthenticodeInspector());
                using var vm = CreateMainViewModel(analysis, new TestPicker { Folder = root.FullName }, strings, CreateOptions(strings), scanner);
                vm.InspectCertificates = false;
                var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
                window.Show();
                var button = (Button)window.FindName("AddFolderButton");
                var grid = (DataGrid)window.FindName("ResultsGrid");
                var status = (TextBlock)window.FindName("OperationStatusText");
                var wait = (ProgressBar)window.FindName("OperationWaitIndicator");
                Assert.AreEqual(0, grid.Items.Count);
                var peer = new ButtonAutomationPeer(button);
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
                try
                {
                    PumpUntil(() => entered.IsSet || vm.HasError);
                    Assert.IsTrue(entered.IsSet, vm.LastError);
                    var input = app.Dispatcher.InvokeAsync(() => status.Text, DispatcherPriority.Input);
                    PumpUntil(() => input.Task.IsCompleted);
                    Assert.AreEqual(strings["ScanningFolder"], input.Task.GetAwaiter().GetResult());
                    Assert.IsTrue(wait.IsVisible && wait.IsIndeterminate && vm.CancelCommand.CanExecute(null));
                }
                finally { release.Set(); }

                PumpUntil(() => button.IsEnabled && vm.IsIdle);
                Assert.IsFalse(vm.HasError, vm.LastError);
                Assert.AreEqual(expected.Count, vm.LastRunSummary?.ProcessedFiles);
                var rows = grid.Items.Cast<FileRowViewModel>().ToArray();
                CollectionAssert.AreEquivalent(expected.Keys.ToArray(), rows.Select(row => row.FullPath).ToArray());
                foreach (var row in rows)
                {
                    Assert.AreEqual(RowStatus.Completed, row.State, row.FullPath);
                    Assert.AreEqual(expected[row.FullPath], row.SHA256, row.FullPath);
                }
                var last = rows[^1];
                var column = grid.Columns.Single(column => ColumnLayoutBehavior.GetId(column) == "SHA256");
                grid.ScrollIntoView(last, column);
                DrainDispatcher();
                var cell = Assert.IsInstanceOfType<TextBlock>(column.GetCellContent(last));
                Assert.IsTrue(cell.IsVisible);
                Assert.AreEqual(expected[last.FullPath], cell.Text);
            });
        }
        finally { await TestDirectory.DeleteAsync(root.FullName); }
    }
}
