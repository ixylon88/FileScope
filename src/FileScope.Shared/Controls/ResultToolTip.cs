using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FileScope.Shared.Controls;

/// <summary>Dismiss a grid tooltip as soon as its cell scrolls away or is reused.</summary>
internal static class ResultToolTip
{
    internal static void Track<T>() where T : FrameworkElement =>
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(OnToolTipOpened<T>));

    private static void OnToolTipOpened<T>(object sender, RoutedEventArgs args) where T : FrameworkElement
    {
        if (sender is not ToolTip { PlacementTarget: T target } tip) return;
        var parent = VisualTreeHelper.GetParent(target);
        while (parent is not null and not ScrollViewer) parent = VisualTreeHelper.GetParent(parent);
        if (parent is not ScrollViewer viewer) return;

        // Only the visible tooltip observes the table. Recycling can also replace a row at the same offset.
        var position = target.TranslatePoint(default, viewer);
        viewer.ScrollChanged += OnScroll;
        target.DataContextChanged += OnRowChanged;
        target.Unloaded += OnUnloaded;
        tip.Closed += OnClosed;

        void OnScroll(object source, ScrollChangedEventArgs change)
        {
            if ((change.VerticalChange != 0 || change.HorizontalChange != 0)
                && (!target.IsDescendantOf(viewer) || target.TranslatePoint(default, viewer) != position))
            {
                tip.IsOpen = false;
            }
        }

        void OnRowChanged(object source, DependencyPropertyChangedEventArgs change) => tip.IsOpen = false;
        void OnUnloaded(object source, RoutedEventArgs change) => tip.IsOpen = false;
        void OnClosed(object source, RoutedEventArgs change)
        {
            viewer.ScrollChanged -= OnScroll;
            target.DataContextChanged -= OnRowChanged;
            target.Unloaded -= OnUnloaded;
            tip.Closed -= OnClosed;
        }
    }
}
