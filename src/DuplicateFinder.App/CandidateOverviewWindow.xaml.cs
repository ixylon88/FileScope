using System.ComponentModel;
using System.Windows;

namespace DuplicateFinder.App;

public partial class CandidateOverviewWindow : Window
{
    private readonly Func<bool, Task<bool>> _saveAutoClose;
    private bool _closing;
    private bool _restorePending;
    public RelayCommand CloseCommand => field ??= new(CloseIfOpen);

    internal CandidateOverviewWindow(bool autoClose, Func<bool, Task<bool>> saveAutoClose)
    {
        _saveAutoClose = saveAutoClose;
        InitializeComponent();
        AutoClose.IsChecked = autoClose;
        AutoClose.Checked += AutoCloseChanged;
        AutoClose.Unchecked += AutoCloseChanged;
        Candidates.PreviewKeyDown += Behaviors.GroupKeyboardNavigation.OnPreviewKeyDown;
    }

    internal void BringForward()
    {
        if (_closing || !IsVisible) return;
        if (WindowState == WindowState.Minimized)
        {
            if (_restorePending) return;
            _restorePending = true;
            // Use the same native restore command as the taskbar, including the previous maximized state.
            SystemCommands.RestoreWindow(this);
            return;
        }

        if (!IsActive) Activate();
    }

    internal void CloseIfOpen()
    {
        if (!_closing) Close();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        _restorePending = false;
        base.OnStateChanged(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
        if (e.Cancel) _closing = false;
    }

    private void AutoCloseChanged(object sender, RoutedEventArgs args)
    {
        if (AutoClose.IsEnabled) _ = SaveCheckAsync();
    }

    private async Task SaveCheckAsync()
    {
        AutoClose.IsEnabled = false;
        var value = AutoClose.IsChecked == true;
        try { if (!await _saveAutoClose(value)) AutoClose.IsChecked = !value; }
        finally { AutoClose.IsEnabled = true; }
    }
}
