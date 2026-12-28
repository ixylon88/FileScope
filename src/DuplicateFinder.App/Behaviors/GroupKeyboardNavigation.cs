using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DuplicateFinder.App.ViewModels;

namespace DuplicateFinder.App.Behaviors;

/// <summary>Includes group headers in vertical navigation through the visible result rows.</summary>
internal static class GroupKeyboardNavigation
{
    internal static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key is not (Key.Up or Key.Down) || e.KeyboardDevice.Modifiers != ModifierKeys.None
            || e.OriginalSource is not FrameworkElement source || sender is not DataGrid grid
            || Ancestor<Expander>(source) is not { DataContext: CollectionViewGroup group } expander)
        {
            return;
        }

        var down = e.Key == Key.Down;
        if (DataGridRow.GetRowContainingElement(source) is { } row)
        {
            // Inside the group WPF already moves the cell and its selection correctly.
            if (!ReferenceEquals(row.Item, down ? group.Items[^1] : group.Items[0])) return;
            if (!down)
            {
                e.Handled = FocusHeader(expander);
                return;
            }
        }
        else if (expander.IsExpanded && down)
        {
            e.Handled = FocusRow(grid, group.Items[0]);
            return;
        }

        var groups = ((ResultListView)grid.ItemsSource).FileGroups;
        var next = groups.IndexOf(group) + (down ? 1 : -1);
        if (next < 0 || next >= groups.Count)
        {
            e.Handled = true;
            return;
        }

        var adjacent = (CollectionViewGroup)groups[next];
        var target = FindExpander(grid, adjacent);
        if (target == null) return;

        e.Handled = !down && target.IsExpanded ? FocusRow(grid, adjacent.Items[^1]) : FocusHeader(target);
    }

    internal static bool FocusAdjacentHeader(DataGrid grid, DataGridCell cell)
    {
        var groups = ((ResultListView)grid.ItemsSource).FileGroups;
        if (groups.Count < 2 || Ancestor<Expander>(cell)?.DataContext is not CollectionViewGroup current) return false;

        var index = groups.IndexOf(current);
        if (index < 0) return false;
        var neighbor = index + 1 < groups.Count ? index + 1 : index - 1;
        return FindExpander(grid, (CollectionViewGroup)groups[neighbor]) is { } target && FocusHeader(target);
    }

    private static Expander? FindExpander(DataGrid grid, CollectionViewGroup group)
    {
        var container = grid.ItemContainerGenerator.ContainerFromItem(group) as GroupItem;
        if (container == null)
        {
            // Realize just the adjacent group, even if its rows are collapsed.
            grid.ScrollIntoView(group.Items[0]);
            grid.UpdateLayout();
            container = grid.ItemContainerGenerator.ContainerFromItem(group) as GroupItem;
        }

        container?.ApplyTemplate();
        return container?.Template.FindName("GroupExpander", container) as Expander;
    }

    private static bool FocusHeader(Expander expander)
    {
        expander.ApplyTemplate();
        return expander.Template.FindName("HeaderSite", expander) is ToggleButton header && header.Focus();
    }

    private static bool FocusRow(DataGrid grid, object item)
    {
        var column = grid.CurrentColumn is { Visibility: Visibility.Visible } current ? current
            : grid.Columns.Where(candidate => candidate.Visibility == Visibility.Visible).MinBy(candidate => candidate.DisplayIndex);
        if (column == null) return false;
        grid.ScrollIntoView(item, column);
        if (column.GetCellContent(item) == null) grid.UpdateLayout();

        var cell = Ancestor<DataGridCell>(column.GetCellContent(item));
        if (cell?.Focus() != true) return false;
        grid.SelectedItem = item;
        return true;
    }

    private static T? Ancestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null and not T) element = VisualTreeHelper.GetParent(element);
        return element as T;
    }
}
