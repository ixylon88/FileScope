using System.Windows;
using System.Windows.Controls;

namespace DuplicateFinder.App.Presentation;

public partial class FilterModePicker : Grid
{
    public FilterModePicker() => InitializeComponent();

    protected override Size MeasureOverride(Size constraint)
    {
        // Keep the hidden buttons measurable when the language or text scale changes.
        FilterModes.Measure(new Size(double.PositiveInfinity, constraint.Height));
        var compact = FilterModes.DesiredSize.Width > constraint.Width;
        FilterModes.Visibility = compact ? Visibility.Hidden : Visibility.Visible;
        CompactFilterModes.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        return base.MeasureOverride(constraint);
    }
}
