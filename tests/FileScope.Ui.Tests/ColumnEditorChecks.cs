using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace FileScope.Ui.Tests;

internal static class ColumnEditorChecks
{
    internal static CheckBox SelectColumn(ColumnOrderEditor editor, string id)
    {
        var list = editor.ColumnList;
        var column = list.Items.Cast<ColumnChoice>().Single(item => item.Id == id);
        list.SelectedItem = column;
        list.ScrollIntoView(column);
        WpfTestHost.DrainLayout();
        return VisualChildren<CheckBox>(list).Single(box => box.DataContext == column);
    }

    internal static void ToggleBox(CheckBox box)
    {
        var peer = new CheckBoxAutomationPeer(box);
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
        WpfTestHost.DrainLayout();
    }

    internal static void CheckWidthPreview(TabItem tab, ColumnOrderEditor editor, DataGrid grid)
    {
        tab.IsSelected = true;
        WpfTestHost.DrainLayout();
        var strings = LocalizationService.Instance;
        Assert.AreEqual(strings["ColumnOrderTitle"], tab.Header);
        Assert.AreEqual(strings["ColumnOrderHint"], editor.Hint.Text);
        Assert.AreEqual(strings["FitColumns"], editor.FitButton.Content);
        Assert.IsTrue(editor.Hint.IsVisible && editor.FitButton.IsVisible && editor.FitButton.IsEnabled);
        var fileName = SelectColumn(editor, "Name");
        Assert.IsTrue(fileName.IsChecked);
        Assert.IsFalse(fileName.IsEnabled);

        var columns = grid.Columns.ToDictionary(ColumnLayoutBehavior.GetId);
        var path = columns["Path"];
        var name = columns["Name"];
        Assert.IsTrue(editor.PathAutoWidthCheckBox.IsChecked);
        ToggleBox(editor.PathAutoWidthCheckBox);
        Assert.AreEqual(320d, path.Width.Value);
        path.Width = new DataGridLength(415);
        name.Width = new DataGridLength(230);
        editor.FitButton.Command.Execute(null);
        WpfTestHost.DrainLayout();
        Assert.IsTrue(name.Width.IsAuto);
        Assert.AreEqual(415d, path.Width.Value, "Fitting leaves a manual path width alone.");
    }
}
