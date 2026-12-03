using System.Windows;

namespace DuplicateFinder.App;

public partial class CandidateOverviewWindow : Window
{
    private readonly Func<bool, bool> _saveAutoClose;
    public RelayCommand CloseCommand => field ??= new(Close);

    internal CandidateOverviewWindow(bool autoClose, Func<bool, bool> saveAutoClose)
    {
        _saveAutoClose = saveAutoClose;
        InitializeComponent();
        AutoClose.IsChecked = autoClose;
        AutoClose.Checked += AutoCloseChanged;
        AutoClose.Unchecked += AutoCloseChanged;
        Candidates.PreviewKeyDown += Behaviors.GroupKeyboardNavigation.OnPreviewKeyDown;
    }

    private void AutoCloseChanged(object sender, RoutedEventArgs args)
    {
        var value = AutoClose.IsChecked == true;
        if (!_saveAutoClose(value)) AutoClose.IsChecked = !value;
    }
}
