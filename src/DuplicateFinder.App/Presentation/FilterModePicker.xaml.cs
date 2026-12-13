using System.Windows;
using System.Windows.Controls;

namespace DuplicateFinder.App.Presentation;

public partial class FilterModePicker : Grid
{
    public FilterModePicker() => InitializeComponent();

    private void FilterOptionsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 230;
        FilterModes.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactFilterModes.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
    }
}
