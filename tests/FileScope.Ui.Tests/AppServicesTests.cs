using System.IO;
using System.Windows;
using System.Windows.Controls;
using FileScope.TestSupport;
using Microsoft.Win32;

namespace FileScope.Ui.Tests;

[TestClass]
public sealed class AppServicesTests
{
    [TestMethod]
    public async Task OpeningRejectsMissingFilesDirectoriesAndRelativePathsAndTreatsCancellationAsNormal()
    {
        var shell = new FileShellService();
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "gone.txt");
        foreach (var choose in new[] { false, true })
        {
            Assert.IsFalse(await shell.TryOpenAsync(missing, choose));
            Assert.IsFalse(await shell.TryOpenAsync(Path.GetTempPath(), choose));
            Assert.IsFalse(await shell.TryOpenAsync("relative.txt", choose));
        }
        Assert.IsTrue(FileShellService.AcceptedOpenWithResult(0));
        Assert.IsTrue(FileShellService.AcceptedOpenWithResult(unchecked((int)0x800704C7)));
        Assert.IsFalse(FileShellService.AcceptedOpenWithResult(unchecked((int)0x80070005)));
    }

    [TestMethod]
    public void CopyPreservesThousandsOfListedPathsButListsEachExactFolderOnce()
    {
        var rows = Enumerable.Range(0, 4000).Select(i => $@"Z:\Fotos\Bild {i}.jpg")
            .Concat([@"Z:\fotos\ä.jpg", @"Z:\top.txt", @"\\server\share\藏\one.pdf"]).ToArray();
        var shell = new FileMenuChecks.RecordingFileShell();
        var commands = new FileShellCommands<string>(shell, () => null, () => rows, path => path,
            _ => true, () => Assert.Fail("Unexpected file error."), ex => Assert.Fail(ex.Message));
        commands.CopyFilePath.Execute(null);
        Assert.AreEqual(string.Join(Environment.NewLine, rows), shell.Clipboard);
        commands.CopyFolderPath.Execute(null);
        Assert.AreEqual("Z:\\Fotos\r\nZ:\\fotos\r\nZ:\\\r\n\\\\server\\share\\藏", shell.Clipboard);
        Assert.IsEmpty(shell.Requests);
    }

    [TestMethod]
    public void ControlsUseContractsAndEachAppOwnsItsFileAndShellOperations()
    {
        var ui = typeof(SelectedFileDetails).Assembly;
        Assert.AreEqual("FileScope.UI", ui.GetName().Name);
        var references = ui.GetReferencedAssemblies().Select(reference => reference.Name).ToArray();
        Assert.Contains("FileScope.Contracts", references);
        Assert.DoesNotContain("FileScope.Core", references);
        Assert.DoesNotContain("DuplicateFinder.Core", references);
        Assert.DoesNotContain("FileScope.Presentation", references);

        var app = typeof(ApplicationUnderTest).Assembly;
        Assert.AreSame(app, typeof(FileDetailsLoader).Assembly);
        Assert.AreSame(app, typeof(ExplorerMenuSettings).Assembly);
        Assert.AreSame(app, typeof(JournalRecovery).Assembly);
        Assert.AreSame(app, typeof(JsonSettingsFile).Assembly);
        Assert.AreSame(app, typeof(FileSelectionTransfer).Assembly);
        Assert.AreSame(app, typeof(ExplorerMenuRegistration).Assembly);
        Assert.AreSame(app, typeof(ExplorerSelection).Assembly);
        Assert.AreSame(app, typeof(FileShellService).Assembly);
        Assert.AreSame(app, typeof(DesktopCrashHandler).Assembly);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ExplorerOffersToSwitchCopiesOnlyForDistinctExecutablePaths(bool caseSensitive)
    {
        var root = Directory.CreateTempSubdirectory("FileScope-menu-");
        var id = Guid.NewGuid();
        var classes = $@"Software\FileScope.MenuTests.{id:N}";
        try
        {
            if (caseSensitive) await ExplorerMenuChecks.EnableCaseSensitivityAsync(root);
            var registered = Path.Combine(root.FullName, "App.exe");
            var current = Path.Combine(root.FullName, "app.exe");
            File.WriteAllText(registered, "registered");
            if (caseSensitive) File.WriteAllText(current, "current");

            var old = new ExplorerMenuRegistration("Test", id, registered, classes);
            Assert.IsTrue(old.Commit(true, "Test", () => true));
            var registration = new ExplorerMenuRegistration("Test", id, current, classes);
            await WpfTestHost.RunAsync((_, _) =>
            {
                var panel = new ApplicationSettingsPanel();
                _ = new ExplorerMenuSettings(panel, registration, () => Assert.Fail("Inspection must not save settings."));
                var toggle = (CheckBox)panel.FindName("EnableEntry");
                WpfTestHost.PumpUntil(() => toggle.IsEnabled);
                Assert.AreEqual(true, toggle.IsChecked);
                var button = (Button)panel.FindName("UseThisCopy");
                Assert.AreEqual(caseSensitive ? Visibility.Visible : Visibility.Collapsed, button.Visibility);
            });
            Assert.AreEqual(registered, registration.Inspect().Path);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(classes, throwOnMissingSubKey: false);
            await TestDirectory.DeleteAsync(root.FullName);
        }
    }

    [TestMethod]
    public Task LateOriginsCannotReplaceTheCurrentSelectionOrReappearAfterCollapse() => WpfTestHost.RunAsync((_, strings) =>
    {
        var panel = new SelectedFileDetails { FilePath = "first", DetailsText = "details" };
        var expander = (Expander)panel.FindName("DetailsExpander");
        var text = (TextBox)panel.FindName("DetailsBox");
        var window = new Window { Content = panel, ShowInTaskbar = false, ShowActivated = false };
        var reads = new List<(string Path, CancellationToken Token, TaskCompletionSource<ZoneIdentifierResult> Result)>();
        FileDetailsLoader.Attach(panel, (path, token) =>
        {
            // A file system call can complete even after the request has been cancelled.
            var result = new TaskCompletionSource<ZoneIdentifierResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            reads.Add((path, token, result));
            return result.Task;
        });

        window.Show();
        WpfTestHost.DrainLayout();
        Assert.IsEmpty(reads);
        expander.IsExpanded = true;
        WpfTestHost.PumpUntil(() => reads.Count == 1);
        Assert.AreEqual("first", reads[0].Path);
        panel.FilePath = "second";
        Assert.IsTrue(reads[0].Token.IsCancellationRequested);
        WpfTestHost.PumpUntil(() => reads.Count == 2);
        Assert.AreEqual("second", reads[1].Path);
        reads[1].Result.SetResult(Origin("current"));
        WpfTestHost.PumpUntil(() => text.Text.Contains("HostUrl=current", StringComparison.Ordinal));
        reads[0].Result.SetResult(Origin("stale"));
        WpfTestHost.DrainLayout();
        strings.SetCulture("de");
        Assert.Contains("HostUrl=current", text.Text);
        Assert.DoesNotContain("stale", text.Text);

        panel.FilePath = "third";
        WpfTestHost.PumpUntil(() => reads.Count == 3);
        Assert.AreEqual("third", reads[2].Path);
        expander.IsExpanded = false;
        Assert.IsTrue(reads[2].Token.IsCancellationRequested);
        reads[2].Result.SetResult(Origin("collapsed"));
        WpfTestHost.DrainLayout();
        Assert.AreEqual("details", text.Text);

        static ZoneIdentifierResult Origin(string value) => new(ZoneReadStatus.Read, [new("ZoneTransfer", "HostUrl", value)]);
    });
}
