using System.Security;
using System.Windows;
using System.Windows.Controls;
using FileScope.Shared.Localization;
using FileScope.Shared.Services;

namespace FileScope.Shared.Controls;

public partial class ExplorerMenuOptions : StackPanel
{
    private ExplorerMenuRegistration? _registration;
    private bool _wasEnabled;
    private string _openingLabel = "";

    public ExplorerMenuOptions() => InitializeComponent();

    public void Open(ExplorerMenuRegistration? registration)
    {
        _registration = registration;
        _openingLabel = LocalizationService.Instance["ExplorerVerb"];
        EnableEntry.IsEnabled = registration is not null;
        try { EnableEntry.IsChecked = _wasEnabled = registration?.Enabled == true; }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            EnableEntry.IsEnabled = false;
            ShowError(ex);
        }
    }

    public bool Commit(bool reset, Func<bool> saveOptions)
    {
        if (_registration is null) return saveOptions();
        var label = LocalizationService.Instance["ExplorerVerb"];
        var enabled = EnableEntry.IsChecked == true;
        bool? change = reset ? false : enabled != _wasEnabled ? enabled : null;
        if (change is null && (!_wasEnabled || _openingLabel == label)) return saveOptions();

        try
        {
            Error.Visibility = Visibility.Collapsed;
            return _registration.Commit(change, label, saveOptions);
        }
        catch (Exception ex) when (IsRegistryError(ex))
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
