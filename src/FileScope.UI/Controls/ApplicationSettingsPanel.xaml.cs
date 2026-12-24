using System.Windows;
using System.Windows.Controls;
using FileScope.UI.Dialogs;
using FileScope.UI.Infrastructure;
using FileScope.UI.Localization;

namespace FileScope.UI.Controls;

public partial class ApplicationSettingsPanel : ScrollViewer
{
    private string? _executable;
    public bool? EntryEnabled => EnableEntry.IsChecked;
    public FileMenuSpacing MenuSpacing
    {
        get => (FileMenuSpacing)MenuSpacingSelector.SelectedValue;
        set => MenuSpacingSelector.SelectedValue = value;
    }

    public bool UseCurrentCopy { get; private set; }

    public RelayCommand UseThisCopyCommand => field ??= new(() =>
    {
        UseCurrentCopy = true;
        EnableEntry.IsChecked = true;
        RegisteredPath.Text = _executable;
        UseThisCopy.Visibility = Unavailable.Visibility = Visibility.Collapsed;
    });

    private Action? _saveAndClose;
    public bool ResetRequested { get; private set; }
    public RelayCommand ResetSettingsCommand => field ??= new(RequestReset);

    public ApplicationSettingsPanel()
    {
        InitializeComponent();
        SettingsGroups.DataContext = this;
    }

    public void Open(string? executable, Action saveAndClose)
    {
        _saveAndClose = saveAndClose;
        _executable = executable;
        EnableEntry.IsEnabled = false;
    }

    public void ShowRegistration(string? path, bool? enabled, bool isCurrent)
    {
        EnableEntry.IsChecked = enabled;
        EnableEntry.IsEnabled = true;
        RegisteredPath.Text = path ?? "";
        RegistrationDetails.Visibility = enabled == false ? Visibility.Collapsed : Visibility.Visible;
        UseThisCopy.Visibility = isCurrent ? Visibility.Collapsed : Visibility.Visible;
        Unavailable.Visibility = enabled == null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RequestReset()
    {
        if (_saveAndClose is null || Window.GetWindow(this) is not { } owner || !ReportDialog.ConfirmFactoryReset(owner)) return;
        ResetRequested = true;
        try { _saveAndClose(); }
        finally { ResetRequested = false; }
    }

    public void ClearError() => Error.Visibility = Visibility.Collapsed;

    public void ShowError(string message, bool selectTab = false)
    {
        Error.Text = LocalizationService.Instance.Format("ExplorerMenuError", message);
        Error.Visibility = Visibility.Visible;
        if (selectTab && Parent is TabItem tab) tab.IsSelected = true;
    }
}
