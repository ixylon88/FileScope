using System.Windows;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App;

public partial class ScopeWindow : Window
{
    public bool Filtered => VisibleFiles.IsChecked == true;
    public RelayCommand ConfirmCommand => field ??= new(() => DialogResult = true, HasSelectedScope);
    public RelayCommand CloseCommand => field ??= new(Close);

    internal ScopeWindow(CleanupPreview preview)
    {
        InitializeComponent();
        var (filtered, all) = preview;
        var comparisonCount = preview.ComparisonCount;
        var strings = LocalizationService.Instance;
        SelectedRule.Text = strings["CleanupRule"] + " · " + strings[all.Rule.ToString()];
        StreamWarning.Visibility = all.Rule == CleanupRule.MainStreamOnly ? Visibility.Visible : Visibility.Collapsed;
        VisibleCount.Text = strings.Format("Counts", filtered.Items.Count, preview.FilteredGroups);
        ComparisonHint.Visibility = comparisonCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        ComparisonHint.Text = strings.Format("ComparisonCopiesHint", comparisonCount);
        AllCount.Text = ReferenceEquals(filtered, all)
            ? VisibleCount.Text
            : strings.Format("Counts", all.Items.Count, preview.AllGroups);
        VisibleFiles.IsEnabled = filtered.Items.Count > 0;
        AllFiles.IsEnabled = all.Items.Count > 0;
        // Never expand the scope silently when the user's filter has zero candidates.
        VisibleFiles.IsChecked = VisibleFiles.IsEnabled;
    }

    private bool HasSelectedScope() =>
        VisibleFiles is { IsChecked: true, IsEnabled: true } || AllFiles is { IsChecked: true, IsEnabled: true };

    private void ChoiceChanged(object sender, RoutedEventArgs e) => ConfirmCommand.NotifyCanExecuteChanged();
}
