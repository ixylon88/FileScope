using System.Security;
using System.Windows;
using System.Windows.Controls;
using FileScope.Shared.Dialogs;
using FileScope.Shared.Infrastructure;
using FileScope.Shared.Localization;
using FileScope.Shared.Services;

namespace FileScope.Shared.Controls;

public partial class ApplicationSettingsPanel : ScrollViewer
{
    private ExplorerMenuRegistration? _registration;
    private bool? _wasEnabled;
    private bool _useThisCopy;
    private Task _loading = Task.CompletedTask;
    public RelayCommand UseThisCopyCommand => field ??= new(() =>
    {
        _useThisCopy = true;
        EnableEntry.IsChecked = true;
        RegisteredPath.Text = _registration!.Executable;
        UseThisCopy.Visibility = Unavailable.Visibility = Visibility.Collapsed;
    });
    private string _openingLabel = "";

    private Action? _saveAndClose;
    public bool ResetRequested { get; private set; }
    public RelayCommand ResetSettingsCommand => field ??= new(RequestReset);

    public ApplicationSettingsPanel()
    {
        InitializeComponent();
        SettingsGroups.DataContext = this;
    }

    public void Open(ExplorerMenuRegistration? registration, Action saveAndClose)
    {
        _saveAndClose = saveAndClose;
        _registration = registration;
        _openingLabel = LocalizationService.Instance["ExplorerVerb"];
        EnableEntry.IsEnabled = false;
        if (registration != null) _loading = ReadRegistrationAsync(registration);
    }

    private async Task ReadRegistrationAsync(ExplorerMenuRegistration registration)
    {
        try
        {
            var status = await Task.Run(registration.Inspect).ConfigureAwait(true);
            EnableEntry.IsChecked = _wasEnabled = status.Enabled;
            EnableEntry.IsEnabled = true;
            RegisteredPath.Text = status.Path ?? "";
            RegistrationDetails.Visibility = status.Enabled == false ? Visibility.Collapsed : Visibility.Visible;
            UseThisCopy.Visibility = status.IsCurrent ? Visibility.Collapsed : Visibility.Visible;
            Unavailable.Visibility = status.Enabled == null ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) when (IsRegistryError(ex)) { ShowError(ex); }
    }

    private void RequestReset()
    {
        if (_saveAndClose is null || Window.GetWindow(this) is not { } owner || !ReportDialog.ConfirmFactoryReset(owner)) return;
        ResetRequested = true;
        try { _saveAndClose(); }
        finally { ResetRequested = false; }
    }

    public async Task<bool> CommitAsync(Action saveOptions)
    {
        var reset = ResetRequested;
        await _loading.ConfigureAwait(true);
        var label = LocalizationService.Instance["ExplorerVerb"];
        var enabled = EnableEntry.IsChecked;
        bool? change = reset ? false : _useThisCopy || enabled != _wasEnabled ? enabled == true : null;
        var registration = _registration;
        if (registration is null || (change == null && (_wasEnabled != true || _openingLabel == label)))
        {
            await Task.Run(saveOptions).ConfigureAwait(true);
            return true;
        }

        var settingsFailed = false;
        try
        {
            Error.Visibility = Visibility.Collapsed;
            return await Task.Run(() => registration.Commit(change, label, () =>
            {
                try { saveOptions(); return true; }
                catch { settingsFailed = true; throw; }
            })).ConfigureAwait(true);
        }
        catch (Exception ex) when (!settingsFailed && IsRegistryError(ex))
        {
            ShowError(ex);
            if (Parent is TabItem tab) tab.IsSelected = true;
            return false;
        }
    }

    private static bool IsRegistryError(Exception ex) => ex is IOException or UnauthorizedAccessException or SecurityException;

    private void ShowError(Exception ex)
    {
        Error.Text = LocalizationService.Instance.Format("ExplorerMenuError", ex.Message);
        Error.Visibility = Visibility.Visible;
    }
}
