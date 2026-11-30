using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace FileScope.Ui.Tests;

internal sealed class SelectedFileDetailsChecks
{
    public SelectedFileDetailsChecks(Window window)
    {
        var panel = (SelectedFileDetails)window.FindName("DetailsPanel");
        Expander = (Expander)panel.FindName("DetailsExpander");
        Label = (TextBlock)panel.FindName("DetailsLabel");
        Path = (TextBlock)panel.FindName("DetailsPath");
        Editor = (TextBox)panel.FindName("DetailsBox");
    }

    public Expander Expander { get; }
    public TextBlock Label { get; }
    public TextBlock Path { get; }
    public TextBox Editor { get; }

    public void CheckSelectionAndCopy(DataGrid grid, object first, object second, string expectedPath, string expectedText)
    {
        var strings = LocalizationService.Instance;
        Assert.IsFalse(Expander.IsExpanded);
        Expander.IsExpanded = true;
        grid.SelectedItem = first;
        grid.CurrentCell = new DataGridCellInfo(first, grid.Columns[1]);
        Expander.UpdateLayout();

        Assert.AreEqual(expectedPath, Path.Text);
        Assert.AreEqual(expectedPath, Path.ToolTip);
        Assert.AreEqual(strings["DetailsTitle"], Label.Text);
        Assert.AreEqual(strings["DetailsHint"], Editor.ToolTip);
        Assert.IsTrue(Path.Margin.Left >= 16);
        Assert.IsTrue(Editor.IsReadOnly);

        var menu = (Expander)Window.GetWindow(Expander)!.FindName("MenuExpander");
        CheckChevronAtRight(menu);
        var chevron = CheckChevronAtRight(Expander);
        var glyphLeft = chevron.TranslatePoint(new Point(), Path).X;
        Assert.IsGreaterThanOrEqualTo(12d, glyphLeft - Path.ActualWidth, "Keep a gap even if the path fills its column.");

        Editor.Focus();
        grid.CurrentCell = new DataGridCellInfo();
        Editor.SelectAll();
        Assert.AreEqual(expectedText, Editor.SelectedText);
        Assert.IsTrue(ApplicationCommands.Copy.CanExecute(null, Editor));
        Assert.AreSame(first, grid.SelectedItem);

        Expander.IsExpanded = false;
        Expander.IsExpanded = true;
        Assert.AreEqual(expectedText, Editor.Text);

        grid.SelectedItems.Add(second);
        Assert.AreEqual("", Path.Text);
        Assert.AreEqual("", Editor.Text);

        grid.UnselectAll();
        Assert.AreEqual("", Path.Text);
        Assert.AreEqual("", Editor.Text);
    }

    private static TextBlock CheckChevronAtRight(Expander expander)
    {
        var header = (ToggleButton)expander.Template.FindName("HeaderSite", expander);
        var glyph = (TextBlock)header.Template.FindName("ControlChevronIcon", header);
        var right = glyph.TranslatePoint(new Point(glyph.ActualWidth, 0), expander).X;
        Assert.IsTrue(expander.ActualWidth - right is >= 0 and <= 32, $"Chevron at {right} of {expander.ActualWidth}.");
        return glyph;
    }
}
