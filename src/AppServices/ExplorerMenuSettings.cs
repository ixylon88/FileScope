using System.Security;
using FileScope.Core.Files;

namespace FileScope.AppServices;

/// <summary>Compares the registered copy and commits changes together with the app's options.</summary>
internal sealed class ExplorerMenuSettings
{
    private readonly ApplicationSettingsPanel _panel;
    private readonly ExplorerMenuRegistration? _registration;
    private readonly string _openingLabel = LocalizationService.Instance["ExplorerVerb"];
    private readonly Task _loading;
    private bool? _wasEnabled;

    internal ExplorerMenuSettings(ApplicationSettingsPanel panel, ExplorerMenuRegistration? registration, Action saveAndClose)
    {
        _panel = panel;
        _registration = registration;
        panel.Open(registration?.Executable, saveAndClose);
        _loading = registration == null ? Task.CompletedTask : ReadRegistrationAsync(registration);
    }

    private async Task ReadRegistrationAsync(ExplorerMenuRegistration registration)
    {
        try
        {
            var (status, current) = await Task.Run(() =>
            {
                var entry = registration.Inspect();
                // Each inspection needs a fresh view of NTFS directory rules and file identities.
                var sameCopy = entry.Enabled == true && FileSystemPathComparer.ForScan().Equals(entry.Path, registration.Executable);
                return (entry, sameCopy);
            }).ConfigureAwait(true);
            _wasEnabled = status.Enabled;
            _panel.ShowRegistration(status.Path, status.Enabled, current);
        }
        catch (Exception ex) when (IsRegistryError(ex)) { _panel.ShowError(ex.Message); }
    }

    internal async Task<bool> CommitAsync(Action saveOptions, bool reset)
    {
        await _loading.ConfigureAwait(true);
        var label = LocalizationService.Instance["ExplorerVerb"];
        var enabled = _panel.EntryEnabled;
        bool? change = reset ? false : _panel.UseCurrentCopy || enabled != _wasEnabled ? enabled == true : null;
        var registration = _registration;
        if (registration is null || (change == null && (_wasEnabled != true || _openingLabel == label)))
        {
            await Task.Run(saveOptions).ConfigureAwait(true);
            return true;
        }

        var settingsFailed = false;
        try
        {
            _panel.ClearError();
            return await Task.Run(() => registration.Commit(change, label, () =>
            {
                try { saveOptions(); return true; }
                catch { settingsFailed = true; throw; }
            })).ConfigureAwait(true);
        }
        catch (Exception ex) when (!settingsFailed && IsRegistryError(ex))
        {
            _panel.ShowError(ex.Message, selectTab: true);
            return false;
        }
    }

    private static bool IsRegistryError(Exception ex) => ex is IOException or UnauthorizedAccessException or SecurityException;
}
