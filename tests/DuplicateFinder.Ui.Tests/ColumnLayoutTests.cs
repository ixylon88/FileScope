using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using DuplicateFinder.App;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    private static string[] DisplayOrder(DataGrid grid) =>
        grid.Columns.OrderBy(column => column.DisplayIndex).Select(ColumnLayoutBehavior.GetId).ToArray();

    private static ResultColumns OpenColumns(OptionsWindow dialog)
    {
        dialog.ColumnsTab.IsSelected = true;
        dialog.UpdateLayout();
        Assert.IsTrue(dialog.ColumnEditor.IsVisible);
        return (ResultColumns)dialog.ColumnEditor.DataContext;
    }

    private static CheckBox SelectColumn(OptionsWindow dialog, string id)
    {
        var list = dialog.ColumnEditor.ColumnList;
        var column = list.Items.Cast<ResultColumn>().Single(item => item.Id == id);
        list.SelectedItem = column;
        list.ScrollIntoView(column);
        WpfTestHost.DrainLayout();
        return VisualChildren<CheckBox>(list).Single(box => box.DataContext == column);
    }

    private static void ToggleBox(CheckBox box)
    {
        var peer = new CheckBoxAutomationPeer(box);
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
        WpfTestHost.DrainLayout();
    }

    [TestMethod]
    public Task PreviewMovesHiddenColumnsAndCancelRestoresTheGridWithoutChangingGroups() =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var model = new ResultsViewModel();
            model.Replace([FileAt("original.bin", 10), FileAt("copy.bin", 0)]);
            var window = ShowResults(model, new ThemeService(app));
            var grid = ExpandResults(window);
            var order = DisplayOrder(grid);
            var columns = grid.Columns.ToDictionary(ColumnLayoutBehavior.GetId);
            var selected = model.Rows[0];
            var marked = model.Rows[1];
            var group = marked.Group!;
            grid.SelectedItem = selected;
            marked.Marked = true;
            columns["Priority"].Width = new DataGridLength(137);

            InOptions(window, dialog =>
            {
                var layout = OpenColumns(dialog);
                CollectionAssert.AreEqual(order, layout.ColumnOrder.ToArray());
                var name = SelectColumn(dialog, "Name");
                Assert.IsTrue(name.IsChecked);
                Assert.IsFalse(name.IsEnabled);
                layout.MoveDownCommand.Execute(null);
                Assert.AreEqual(1, columns["Name"].DisplayIndex);

                ToggleBox(SelectColumn(dialog, "Variant"));
                Assert.AreEqual(Visibility.Collapsed, columns["Variant"].Visibility);
                var move = VisualChildren<Button>(dialog.ColumnEditor).Single(button => button.Command == layout.MoveFirstCommand);
                Assert.IsTrue(move.IsEnabled);
                move.Command.Execute(null);
                Assert.AreEqual(0, columns["Variant"].DisplayIndex);
                Assert.AreEqual(Visibility.Collapsed, columns["Variant"].Visibility);
                ToggleBox(SelectColumn(dialog, "Variant"));
                Assert.AreEqual(Visibility.Visible, columns["Variant"].Visibility);
                Assert.AreEqual(0, columns["Variant"].DisplayIndex);
                ToggleBox(SelectColumn(dialog, "Priority"));
                Assert.IsNull(Store.Load().ColumnOrder);
                Assert.IsNull(Store.Load().HiddenColumns);
                CheckRows();
                new OptionsFooterChecks(dialog).Cancel.Command.Execute(null);
            });
            CollectionAssert.AreEqual(order, DisplayOrder(grid));
            Assert.IsTrue(grid.Columns.All(column => column.Visibility == Visibility.Visible));
            Assert.AreEqual(137d, columns["Priority"].Width.Value);
            CheckRows();
            InOptions(window, dialog => CollectionAssert.AreEqual(order, OpenColumns(dialog).ColumnOrder.ToArray()));

            void CheckRows()
            {
                Assert.AreSame(selected, grid.SelectedItem);
                Assert.IsTrue(marked.Marked && !selected.Marked);
                Assert.AreSame(group, marked.Group);
                Assert.AreSame(group, selected.Group);
                Assert.IsTrue(group.IsExpanded);
                Assert.HasCount(2, grid.Items);
            }
        });

    [TestMethod]
    public Task SavedColumnsKeepHiddenPathsSearchableAndTheMovedCheckboxUsableAfterRestart() =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var theme = new ThemeService(app);
            var window = ShowResults(new ResultsViewModel(), theme);
            InOptions(window, dialog =>
            {
                var layout = OpenColumns(dialog);
                SelectColumn(dialog, "Name");
                layout.MoveDownCommand.Execute(null);
                ToggleBox(SelectColumn(dialog, "Path"));
                layout.MoveFirstCommand.Execute(null);
                new OptionsFooterChecks(dialog).SaveAndWait();
            });
            var order = DisplayOrder(window.Files);
            Assert.AreEqual(("Path", "Priority", "Name"), (order[0], order[1], order[2]));
            window.Close();
            WpfTestHost.PumpUntil(() => !window.IsVisible && window.PendingSettingsWrites.IsCompleted);

            var model = new ResultsViewModel();
            model.Replace([FileAt(@"C:\source\file.txt", 10), FileAt(@"C:\archive\copy.txt", 0)]);
            var reopened = ShowResults(model, theme, Store.Load());
            var grid = ExpandResults(reopened);
            CollectionAssert.AreEqual(order, DisplayOrder(grid));
            var path = grid.Columns.Single(column => ColumnLayoutBehavior.GetId(column) == "Path");
            Assert.AreEqual(Visibility.Collapsed, path.Visibility);
            var copy = model.Rows[1];
            ToggleBox(VisualChildren<CheckBox>(grid).Single(box => box.DataContext == copy));
            Assert.IsTrue(copy.Marked);
            model.Filter("archive", ResultKind.AllFiles, SignatureFilter.All);
            Assert.AreSame(copy, grid.Items.Cast<ResultRow>().Single());
            InOptions(reopened, dialog =>
            {
                var layout = OpenColumns(dialog);
                CollectionAssert.AreEqual(order, layout.ColumnOrder.ToArray());
                ToggleBox(SelectColumn(dialog, "Path"));
                Assert.AreEqual(Visibility.Visible, path.Visibility);
                Assert.AreEqual(0, path.DisplayIndex);
                new OptionsFooterChecks(dialog).SaveAndWait();
            });
            Assert.IsTrue(copy.Marked);
            Assert.AreSame(copy, grid.Items.Cast<ResultRow>().Single());
            Assert.IsEmpty(Store.Load().HiddenColumns!);
        });

    [TestMethod]
    public Task HeaderReorderingUpdatesLocalizedOptionsAndFactoryResetRestoresAllColumns() =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            var original = new Preferences { HiddenColumns = ["Size"] };
            Store.Save(original);
            var window = ShowResults(new ResultsViewModel(), new ThemeService(app), original);
            var grid = window.Files;
            var defaults = DisplayOrder(grid);
            var columns = grid.Columns.ToDictionary(ColumnLayoutBehavior.GetId);
            Assert.IsTrue(grid.CanUserReorderColumns);
            // Complete a header move on the real WPF grid without depending on a desktop mouse.
            var column = columns["Modified"];
            column.DisplayIndex = 0;
            typeof(DataGrid).GetMethod("OnColumnReordered", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
                .Invoke(grid, [new DataGridColumnEventArgs(column)]);
            WpfTestHost.PumpUntil(() => window.PendingSettingsWrites.IsCompleted);
            var saved = Store.Load();
            Assert.AreEqual("Modified", saved.ColumnOrder![0]);
            CollectionAssert.AreEqual(DisplayOrder(grid), saved.ColumnOrder);
            CollectionAssert.AreEqual(original.HiddenColumns, saved.HiddenColumns);

            InOptions(window, dialog =>
            {
                var layout = OpenColumns(dialog);
                foreach (var language in strings.Languages)
                {
                    OptionsHeaderChecks.From(dialog).LanguageSelector.SelectedValue = language.CultureName;
                    WpfTestHost.DrainLayout();
                    CollectionAssert.AreEqual(saved.ColumnOrder, layout.ColumnOrder.ToArray());
                    foreach (var item in layout.Columns) Assert.AreEqual(columns[item.Id].Header, item.Label);
                }
                new OptionsFooterChecks(dialog).RequestReset(confirm: true);
            });
            CollectionAssert.AreEqual(defaults, DisplayOrder(grid));
            Assert.IsTrue(grid.Columns.All(item => item.Visibility == Visibility.Visible));
            Assert.IsNull(Store.Load().ColumnOrder);
            Assert.IsNull(Store.Load().HiddenColumns);
        });
}
