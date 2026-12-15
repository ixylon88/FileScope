using System.IO;
using System.Windows;
using System.Windows.Controls;
using FileScope.App;
using FileScope.App.ViewModels;

using static FileScope.Ui.Tests.ColumnEditorChecks;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public Task ColumnPreviewKeepsAnalysisAndExportIndependentAndRestoresWidthsOnCancel() =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            var store = new MemoryPreferences();
            var options = new OptionsViewModel(strings, store, new ThemeService(app));
            var analysis = new ImmediateAnalysis();
            using var model = CreateMainViewModel(analysis, new EmptyPicker(), strings, options);
            var window = new MainWindow(model);
            window.Show();
            model.DropFilesCommand.Execute(new[] { Path.Combine(Path.GetTempPath(), "column-preview.bin") });
            WpfTestHost.PumpUntil(() => !model.IsBusy && model.Rows.Count == 1);
            var grid = window.ResultsGrid;
            var columns = grid.Columns.ToDictionary(ColumnLayoutBehavior.GetId);
            var row = model.Rows.Single();
            grid.SelectedItem = row;
            var checksum = model.ChecksumOptions.Single(item => item.Algorithm == ChecksumAlgorithm.SHA256);
            var sha = options.Columns.Single(item => item.Id == "SHA256");
            columns["Name"].Width = new DataGridLength(272);

            WpfTestHost.InspectOwnedDialogs(window, owned =>
            {
                var dialog = (OptionsWindow)owned;
                CheckWidthPreview(dialog.ColumnsTab, dialog.ColumnEditor, grid);
                ToggleBox(SelectColumn(dialog.ColumnEditor, "SHA256"));
                Assert.AreEqual(Visibility.Collapsed, columns["SHA256"].Visibility);
                Assert.IsTrue(checksum.IsSelected && sha.IsExportSelected);
                Assert.AreSame(row, grid.SelectedItem);
                new OptionsFooterChecks(dialog).Cancel.Command.Execute(null);
            }, () => window.OptionsCommand.Execute(null));
            WpfTestHost.DrainLayout();
            Assert.AreEqual(Visibility.Visible, columns["SHA256"].Visibility);
            Assert.AreEqual(272d, columns["Name"].Width.Value);
            Assert.IsTrue(columns["Path"].Width.IsAuto);

            WpfTestHost.InspectOwnedDialogs(window, owned =>
            {
                var dialog = (OptionsWindow)owned;
                ToggleBox(SelectColumn(dialog.ColumnEditor, "SHA256"));
                new OptionsFooterChecks(dialog).SaveAndWait();
            }, () => window.OptionsCommand.Execute(null));
            Assert.AreEqual("SHA256", store.Saved.HiddenColumns!.Single());
            Assert.IsTrue(checksum.IsSelected && sha.IsExportSelected);
            checksum.IsSelected = false;
            checksum.IsSelected = true;
            WpfTestHost.DrainLayout();
            Assert.AreEqual(Visibility.Collapsed, columns["SHA256"].Visibility);
            checksum.IsSelected = false;
            sha.IsShown = true;
            WpfTestHost.DrainLayout();
            Assert.AreEqual(Visibility.Collapsed, columns["SHA256"].Visibility);
            checksum.IsSelected = true;
            WpfTestHost.DrainLayout();
            Assert.AreEqual(Visibility.Visible, columns["SHA256"].Visibility);
            Assert.AreEqual(1, analysis.Calls);
            Assert.AreSame(row, grid.SelectedItem);
            WpfTestHost.PumpUntil(() => options.PendingWrites.IsCompleted);
        });
}
