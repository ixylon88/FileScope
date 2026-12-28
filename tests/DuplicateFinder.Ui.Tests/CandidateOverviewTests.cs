using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using DuplicateFinder.App;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(WindowState.Normal)]
    [DataRow(WindowState.Maximized)]
    public Task RepeatedOverviewClicksRestoreTheSameWindowDuringAScan(WindowState previousState) => WpfTestHost.RunAsync((app, _) =>
    {
        var scan = new FinishingScanner();
        var window = ShowResults(new(), new ThemeService(app), new Preferences { Roots = [new(@"C:\scan", 1)] }, scanner: scan);
        var button = (Button)window.FindName("CandidateOverviewButton");
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scan.Started.Task.IsCompleted);
        try
        {
            ((IScanCandidateProgress)scan.Progress!).CandidatesReady([new(4, ["a", "b"])]);
            WpfTestHost.PumpUntil(() => window.OwnedWindows.Count == 1);
            var report = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
            var model = report.DataContext;
            var handle = new WindowInteropHelper(report).Handle;
            report.WindowState = previousState;
            InvokeButton(report.ExpandAll);
            report.WindowState = WindowState.Minimized;
            var mainHasFocus = window.Activate();
            for (var click = 0; click < 8; click++) button.Command.Execute(null);
            InvokeButton(button);
            WpfTestHost.PumpUntil(() => report.WindowState == previousState);
            if (mainHasFocus) WpfTestHost.PumpUntil(() => report.IsActive);
            Assert.AreSame(report, window.OwnedWindows.OfType<CandidateOverviewWindow>().Single());
            Assert.AreEqual(handle, new WindowInteropHelper(report).Handle);
            Assert.AreSame(model, report.DataContext);
            Assert.IsTrue(report.Candidates.Items.Cast<CandidateRow>().First().Group.IsExpanded);
            Assert.IsTrue(report.ShowInTaskbar);
            Assert.IsNotNull(report.Icon);
            Assert.IsTrue(report.IsVisible && window.IsVisible && window.CancelCommand.CanExecute(null));
        }
        finally
        {
            scan.Finished.TrySetResult(new([], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }

        Assert.AreEqual(0, window.OwnedWindows.Count);
    });

    [TestMethod]
    public Task ClosingTheOverviewDuringRestoreLeavesTheScanAndMainWindowUsable() => WpfTestHost.RunAsync((app, _) =>
    {
        var scan = new FinishingScanner();
        var window = ShowResults(new(), new ThemeService(app), new Preferences { Roots = [new(@"C:\scan", 1)] }, scanner: scan);
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scan.Started.Task.IsCompleted);
        try
        {
            window.CandidateOverviewCommand.Execute(null);
            var report = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
            report.WindowState = WindowState.Minimized;
            // WPF can run a close handler before the caller has returned from restoring the native window.
            report.StateChanged += (_, _) =>
            {
                if (report.WindowState != WindowState.Minimized) report.Close();
            };
            window.CandidateOverviewCommand.Execute(null);
            WpfTestHost.PumpUntil(() => window.OwnedWindows.Count == 0);
            Assert.IsTrue(window.IsVisible && window.CancelCommand.CanExecute(null));

            window.CandidateOverviewCommand.Execute(null);
            Assert.AreNotSame(report, window.OwnedWindows.OfType<CandidateOverviewWindow>().Single());
        }
        finally
        {
            scan.Finished.TrySetResult(new([], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }
    });

    [TestMethod]
    [DataRow(false, DisplayName = "The scan finishes while a restore request is pending")]
    [DataRow(true, DisplayName = "The scan is cancelled while a restore request is pending")]
    public Task AQueuedRestoreCannotReopenAnAutoClosedOverview(bool cancel) => WpfTestHost.RunAsync((app, _) =>
    {
        var scan = new FinishingScanner();
        var window = ShowResults(new(), new ThemeService(app), new Preferences { Roots = [new(@"C:\scan", 1)] }, scanner: scan);
        var groups = Enumerable.Range(1, 1_204).Select(size => new SizeCandidateGroup(size,
            [$@"C:\archive\{size}.bin", $@"D:\backup\{size}.bin"])).ToArray();
        var button = (Button)window.FindName("CandidateOverviewButton");
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scan.Started.Task.IsCompleted);
        try
        {
            ((IScanCandidateProgress)scan.Progress!).CandidatesReady(groups);
            WpfTestHost.PumpUntil(() => window.OwnedWindows.Count == 1);
            var report = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
            Assert.AreEqual(2_408, report.Candidates.Items.Count);
            report.WindowState = WindowState.Minimized;
            if (cancel) window.CancelCommand.Execute(null);
            scan.Finished.SetResult(new([], []) { CandidateGroups = groups });
            // Clicks arrive before the UI dispatcher has installed or discarded the worker result.
            for (var click = 0; click < 5; click++) button.Command.Execute(null);
        }
        finally
        {
            scan.Finished.TrySetResult(new([], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }

        Assert.AreEqual(0, window.OwnedWindows.Count);
        Assert.IsTrue(window.IsVisible && window.IsEnabled);
        Assert.AreEqual(!cancel, button.IsEnabled);
        if (!cancel)
        {
            InvokeButton(button);
            var report = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
            Assert.AreEqual(WindowState.Normal, report.WindowState);
            Assert.AreEqual(2_408, report.Candidates.Items.Count);
        }
    });

    [TestMethod]
    public Task CandidateWindowShowsTheExactSizesAndReopensWithConfirmedGroupNumbers() => WpfTestHost.RunAsync((app, strings) =>
    {
        strings.SetCulture("de");
        var scan = new FinishingScanner();
        var model = new ResultsViewModel();
        var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [new(@"C:\scan", 1)] }, scanner: scan);
        var button = (Button)window.FindName("CandidateOverviewButton");
        Assert.IsFalse(button.IsEnabled);
        var first = FileAt(@"C:\scan\first.bin", 1);
        var second = FileAt(@"C:\scan\copy.bin", 1);
        var other = new FoundFile(@"C:\scan\different.bin", first.Root);
        first.Stamp = second.Stamp = other.Stamp = new(default, 22_123_455, DateTime.UnixEpoch, 0, 1);
        SizeCandidateGroup[] sizes = [new(22_123_455, [first.Path, second.Path, other.Path])];
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scan.Started.Task.IsCompleted);
        try
        {
            ((IScanCandidateProgress)scan.Progress!).CandidatesReady(sizes);
            WpfTestHost.PumpUntil(() => window.OwnedWindows.OfType<CandidateOverviewWindow>().Any());
            var report = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
            Assert.IsTrue(window.IsEnabled);
            Assert.AreEqual(WindowState.Normal, report.WindowState);
            Assert.AreEqual(ResizeMode.CanResize, report.ResizeMode);
            Assert.AreEqual(true, report.AutoClose.IsChecked);
            Assert.AreEqual(strings["CandidateOverview"], report.Title);
            Assert.IsTrue(report.Candidates.IsReadOnly);
            var group = report.Candidates.Items.Groups.Cast<CollectionViewGroup>().Single();
            var header = (FileGroupHeader)group.Name;
            Assert.AreEqual("22,12 MB (22.123.455 Byte)", header.Title);
            CollectionAssert.AreEquivalent(sizes[0].Paths.ToArray(), group.Items.Cast<CandidateRow>().Select(row => row.Path).ToArray());
            InvokeButton(report.ExpandAll);
            Assert.IsTrue(header.IsExpanded);
            Assert.IsTrue(VisualChildren<Expander>(report.Candidates).Single().IsExpanded);
            InvokeButton(report.CollapseAll);
            Assert.IsFalse(header.IsExpanded);
        }
        finally
        {
            scan.Finished.TrySetResult(new([first, second, other], []) { CandidateGroups = sizes });
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }

        Assert.AreEqual(0, window.OwnedWindows.Count);
        Assert.IsTrue(button.IsEnabled);
        InvokeButton(button);
        var reopened = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
        var rows = reopened.Candidates.Items.Cast<CandidateRow>().ToArray();
        Assert.AreEqual(strings.Format("CandidateFinishedSummary", 3, 1, 1), ((CandidateOverviewViewModel)reopened.DataContext).Summary);
        Assert.IsTrue(rows.Where(row => row.Path != other.Path).All(row => row.ConfirmedGroup == 1));
        Assert.IsNull(rows.Single(row => row.Path == other.Path).ConfirmedGroup);
        Assert.AreEqual("22,12 MB (22.123.455 Byte)", model.Rows[0].Group!.SizeDetail);
        Assert.AreEqual("", model.Rows[2].Group!.SizeDetail);

        DrainLayout();
        var expander = VisualChildren<Expander>(reopened.Candidates).Single();
        string Title() => System.Windows.Automation.AutomationProperties.GetName(expander);
        Assert.AreEqual("22,12 MB (22.123.455 Byte)", Title());
        InOptions(window, dialog =>
        {
            OptionsHeaderChecks.From(dialog).LanguageSelector.SelectedValue = "en";
            DrainLayout();
            Assert.AreEqual("en", strings.Culture.Name);
            Assert.AreNotEqual("22,12 MB (22.123.455 Byte)", Title());
            Assert.AreEqual(rows[0].Group.Title, Title());
        });
        DrainLayout();
        Assert.AreEqual("22,12 MB (22.123.455 Byte)", Title());
        InvokeButton(reopened.Dismiss);
        Assert.AreEqual(0, window.OwnedWindows.Count);
    });

    [TestMethod]
    public Task KeepingTheOverviewOpenPersistsAndCancellationRestoresThePreviousReport() => WpfTestHost.RunAsync((app, strings) =>
    {
        var scan = new FinishingScanner();
        var model = new ResultsViewModel();
        var first = FileAt(@"C:\scan\first", 1);
        var second = FileAt(@"C:\scan\second", 1);
        var options = new Preferences { Roots = [first.Root] };
        Store.Save(options);
        var window = ShowResults(model, new ThemeService(app), options, scanner: scan);
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scan.Started.Task.IsCompleted);
        SizeCandidateGroup[] sizes = [new(4, [first.Path, second.Path])];
        try
        {
            ((IScanCandidateProgress)scan.Progress!).CandidatesReady(sizes);
            WpfTestHost.PumpUntil(() => window.OwnedWindows.Count > 0);
            var report = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
            var toggle = (IToggleProvider)new CheckBoxAutomationPeer(report.AutoClose).GetPattern(PatternInterface.Toggle)!;
            toggle.Toggle();
            Assert.AreEqual(false, report.AutoClose.IsChecked);
            WpfTestHost.PumpUntil(() => window.PendingSettingsWrites.IsCompleted);
            Assert.IsFalse(Store.Load().CloseCandidateOverviewAfterScan);
        }
        finally
        {
            scan.Finished.TrySetResult(new([first, second], []) { CandidateGroups = sizes });
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }

        var kept = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
        var saved = kept.DataContext;
        scan.NextRun();
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scan.Started.Task.IsCompleted);
        try
        {
            Assert.AreEqual(strings["CandidateWaiting"], ((CandidateOverviewViewModel)kept.DataContext).Summary);
            ((IScanCandidateProgress)scan.Progress!).CandidatesReady([new(8, [@"C:\new\a", @"C:\new\b"])]);
            WpfTestHost.PumpUntil(() => kept.Candidates.Items.Count == 2);
            Assert.AreEqual(strings.Format("GroupExactBytes", 8), kept.Candidates.Items.Cast<CandidateRow>().First().Group.Title);
            window.CancelCommand.Execute(null);
        }
        finally
        {
            scan.Finished.TrySetResult(new([], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }

        Assert.AreSame(saved, kept.DataContext);
        Assert.AreSame(first, model.Rows[0].File);
        Assert.AreEqual(first.Path, kept.Candidates.Items.Cast<CandidateRow>().First().Path);
        Assert.AreEqual(1, window.OwnedWindows.Count);
        Assert.IsTrue(new Preferences().CloseCandidateOverviewAfterScan);
    });

    [TestMethod]
    public Task DismissalDuringSearchIsRespectedAndAScanWithoutSizePeersHasAnEmptyReport() => WpfTestHost.RunAsync((app, strings) =>
    {
        var scan = new FinishingScanner();
        var window = ShowResults(new(), new ThemeService(app), new Preferences { Roots = [new(@"C:\scan", 1)] }, scanner: scan);
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scan.Started.Task.IsCompleted);
        try
        {
            window.CandidateOverviewCommand.Execute(null);
            var opened = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
            Assert.AreEqual(strings["CandidateWaiting"], ((CandidateOverviewViewModel)opened.DataContext).Summary);
            InvokeButton(opened.Dismiss);
            ((IScanCandidateProgress)scan.Progress!).CandidatesReady([new(2, ["a", "b"])]);
            scan.Progress!.Report(new("Hash", "a", 0, 2));
            var status = (TextBlock)window.FindName("Status");
            WpfTestHost.PumpUntil(() => status.Text == ExpectedStatus("Hash", strings.Format("StageFiles", strings["Stage_Hash"], 2)));
            Assert.AreEqual(0, window.OwnedWindows.Count);
        }
        finally
        {
            scan.Finished.TrySetResult(new([], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }

        scan.NextRun();
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scan.Started.Task.IsCompleted);
        scan.Finished.SetResult(new([], []));
        WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        Assert.AreEqual(0, window.OwnedWindows.Count);
        window.CandidateOverviewCommand.Execute(null);
        var empty = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
        Assert.AreEqual(strings.Format("CandidateFinishedSummary", 0, 0, 0), ((CandidateOverviewViewModel)empty.DataContext).Summary);
        Assert.IsFalse(empty.ExpandAll.IsEnabled);
    });
}
