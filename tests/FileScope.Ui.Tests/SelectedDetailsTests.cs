using System.IO;
using System.Windows.Controls;
using FileScope.App;
using FileScope.App.Behaviors;
using FileScope.App.ViewModels;
using FileScope.Core.Models;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public Task FileOriginsFollowTheExpandedSingleSelection() => OriginDetailsChecks.WithFilesAsync((first, second) =>
        WpfTestHost.RunAsync((_, strings) =>
        {
            using var options = CreateOptions(strings);
            using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
            var window = new MainWindow(vm);
            window.Show();
            vm.DropFilesCommand.Execute(new[] { first, second });
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 2);

            OriginDetailsChecks.Check(window, (DataGrid)window.FindName("ResultsGrid"),
                vm.Rows.Single(row => row.FullPath == first), vm.Rows.Single(row => row.FullPath == second));
        }));

    [TestMethod]
    public Task ChangingSignatureInTheGridClearsTheLastFilteredSelectionAndItsFileActions() => WpfTestHost.RunAsync((_, strings) =>
    {
        var analysis = new MultipleSignatureAnalysis();
        var shell = new FileMenuChecks.RecordingFileShell();
        var mover = new RecordingFileMover();
        using var options = CreateOptions(strings);
        using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, options, fileShell: shell, fileMover: mover);
        vm.InspectCertificates = true;
        var window = new MainWindow(vm);
        window.Show();

        var path = Path.Combine(Path.GetTempPath(), "multi.exe");
        vm.DropFilesCommand.Execute(new[] { path });
        PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 1);
        var row = vm.Rows.Single();
        var grid = (DataGrid)window.FindName("ResultsGrid");
        var filter = (ComboBox)window.FindName("SignatureBox");
        filter.SelectedItem = vm.SignatureFilters.Single(option => option.Value == SignatureFilter.Valid);

        var details = new SelectedFileDetailsChecks(window);
        details.Expander.IsExpanded = true;
        grid.SelectedItem = row;
        var column = grid.Columns.Single(item => ColumnLayoutBehavior.GetId(item) == "SignatureChoice");
        grid.ScrollIntoView(row, column);
        DrainDispatcher();
        var choice = VisualTreeQueries.VisualChildren<ComboBox>(column.GetCellContent(row)).Single();
        Assert.AreSame(row, choice.DataContext);
        Assert.AreEqual(path, details.Path.Text);
        Assert.AreEqual(row.Details, details.Editor.Text);
        var actions = new[] { vm.ShowFilePropertiesCommand, vm.ShowInExplorerCommand, vm.MoveSelectedCommand };
        Assert.IsTrue(actions.All(action => action.CanExecute(null)));

        choice.IsDropDownOpen = true;
        DrainDispatcher();
        var secondary = (ComboBoxItem)choice.ItemContainerGenerator.ContainerFromItem(row.Signatures[1]);
        secondary.IsSelected = true;
        DrainDispatcher();

        Assert.AreEqual(SignatureStatus.Untrusted, row.SignatureState);
        Assert.IsTrue(grid.Items.IsEmpty);
        Assert.IsEmpty(grid.SelectedItems);
        Assert.IsNull(vm.SingleSelectedRow);
        Assert.AreEqual("", details.Path.Text);
        Assert.AreEqual("", details.Editor.Text);
        foreach (var action in actions)
        {
            Assert.IsFalse(action.CanExecute(null));
            action.Execute(null);
        }
        Assert.IsEmpty(shell.Requests);
        Assert.IsEmpty(mover.Sources);
        Assert.AreEqual(1, analysis.Calls);
    });

    [TestMethod]
    public Task SelectedDetailsFollowTheRunningAnalysis() => WpfTestHost.RunAsync((_, strings) =>
    {
        var analysis = new ControlledProgressAnalysis();
        using var options = CreateOptions(strings);
        using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, options);
        vm.OnlineRevocation = true;
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        window.Show();

        try
        {
            var grid = (DataGrid)window.FindName("ResultsGrid");
            var details = new SelectedFileDetailsChecks(window);
            details.Expander.IsExpanded = true;
            vm.DropFilesCommand.Execute(new[] { Path.Combine(Path.GetTempPath(), "stage.bin") });
            PumpUntil(() => analysis.Started.Task.IsCompleted && vm.Rows.Single().State == RowStatus.Running);
            grid.SelectedItem = vm.Rows.Single();
            PumpUntil(() => details.Editor.Text.Contains(strings["OpeningFile"], StringComparison.Ordinal));

            analysis.Progress!.Report(new(AnalysisStage.Reading, 1, 10));
            PumpUntil(() => details.Editor.Text.Contains(strings["Reading"], StringComparison.Ordinal));
            analysis.Progress.Report(new(AnalysisStage.CheckingSignature, 10, 10));
            PumpUntil(() => details.Editor.Text.Contains(strings["CheckingSignatureOnline"], StringComparison.Ordinal));

            analysis.Release.SetResult();
            PumpUntil(() => !vm.IsBusy);
            Assert.Contains(strings["Row_Completed"], details.Editor.Text);
        }
        finally { analysis.Release.TrySetResult(); window.Close(); }
    });
}
