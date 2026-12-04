using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FileScope.Shared.Presentation;

namespace FileScope.Shared.Controls;

// A reusable view element: it knows only text and visual tone, not analysis logic.
public partial class StatusBadge : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(StatusBadge), new PropertyMetadata(""));
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(StatusTone), typeof(StatusBadge), new PropertyMetadata(StatusTone.Neutral));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public StatusTone Tone { get => (StatusTone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    static StatusBadge()
    {
        // WPF creates the text tooltip in a separate popup tree when the first hover occurs.
        EventManager.RegisterClassHandler(typeof(ToolTip), System.Windows.Controls.ToolTip.OpenedEvent, new RoutedEventHandler(OnToolTipOpened));
    }

    public StatusBadge() => InitializeComponent();

    private static void OnToolTipOpened(object sender, RoutedEventArgs args)
    {
        if (sender is not ToolTip { PlacementTarget: StatusBadge badge } tip) return;
        var parent = VisualTreeHelper.GetParent(badge);
        while (parent is not null and not ScrollViewer) parent = VisualTreeHelper.GetParent(parent);
        if (parent is not ScrollViewer viewer) return;

        // Only the visible tooltip observes the table. Recycling can also replace a row at the same offset.
        var position = badge.TranslatePoint(default, viewer);
        viewer.ScrollChanged += OnScroll;
        badge.DataContextChanged += OnRowChanged;
        badge.Unloaded += OnUnloaded;
        tip.Closed += OnClosed;

        void OnScroll(object source, ScrollChangedEventArgs change)
        {
            if ((change.VerticalChange != 0 || change.HorizontalChange != 0)
                && (!badge.IsDescendantOf(viewer) || badge.TranslatePoint(default, viewer) != position))
            {
                tip.IsOpen = false;
            }
        }

        void OnRowChanged(object source, DependencyPropertyChangedEventArgs change) => tip.IsOpen = false;
        void OnUnloaded(object source, RoutedEventArgs change) => tip.IsOpen = false;
        void OnClosed(object source, RoutedEventArgs change)
        {
            viewer.ScrollChanged -= OnScroll;
            badge.DataContextChanged -= OnRowChanged;
            badge.Unloaded -= OnUnloaded;
            tip.Closed -= OnClosed;
        }
    }
}
