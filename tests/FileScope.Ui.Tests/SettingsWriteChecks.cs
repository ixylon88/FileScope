using System.Windows;
using System.Windows.Threading;

namespace FileScope.Ui.Tests;

internal static class SettingsWriteChecks
{
    // Hold the same per-file mutex that another running instance uses.
    internal static void CloseWhileLocked(Window window, string settingsPath, Action change)
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var writer = Task.Run(() => JsonSettingsFile.WithWriter(settingsPath, _ =>
        {
            entered.Set();
            return release.Wait(TimeSpan.FromSeconds(2));
        }));
        try
        {
            WpfTestHost.PumpUntil(() => entered.IsSet);
            change();
            window.Close();
            window.Close();
            Assert.IsTrue(window.IsVisible, "Keep the last window alive until its settings have reached disk.");
            var respond = window.Dispatcher.InvokeAsync(release.Set, DispatcherPriority.Input);
            WpfTestHost.PumpUntil(() => respond.Task.IsCompleted && !window.IsVisible);
        }
        finally { release.Set(); }
        Assert.IsTrue(writer.GetAwaiter().GetResult(), "The dispatcher must respond while another writer owns the settings file.");
    }
}
