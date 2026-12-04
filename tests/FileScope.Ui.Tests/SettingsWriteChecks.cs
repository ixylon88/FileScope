using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace FileScope.Ui.Tests;

internal static class SettingsWriteChecks
{
    // Hold the same per-file mutex that another running instance uses.
    internal static void CloseWhileLocked(Window window, DataGrid grid, string settingsPath, Action change)
    {
        var item = grid.Items.Cast<object>().Single();
        grid.SelectedItem = item;
        WpfTestHost.DrainLayout();
        var surface = VisualTreeQueries.VisualChildren<Border>(grid).First(border => border.TemplatedParent == grid);
        var originalColor = ((SolidColorBrush)surface.Background).Color;
        var handle = new WindowInteropHelper(window).Handle;
        Assert.IsTrue(IsWindowEnabled(handle));
        var disabledWhileVisible = false;
        grid.IsEnabledChanged += (_, e) => disabledWhileVisible |= window.IsVisible && Equals(e.NewValue, false);
        var closed = 0;
        window.Closed += (_, _) => closed++;
        var vetoed = false;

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
            var respond = window.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    Assert.IsTrue(window.IsVisible, "Keep the last window alive until its settings have reached disk.");
                    Assert.AreEqual(originalColor, ((SolidColorBrush)surface.Background).Color, "The visible table changed color on close.");
                    Assert.AreSame(item, grid.SelectedItem);
                    Assert.IsTrue(VisualTreeQueries.VisualChildren<DataGridRow>(grid)
                        .Any(row => row.IsVisible && row.IsSelected && ReferenceEquals(row.Item, item)));
                    Assert.IsFalse(IsWindowEnabled(handle), "New input must not start work during the final save.");
                    window.Closing += CancelNextClose;
                }
                finally { release.Set(); }
            }, DispatcherPriority.Input);
            WpfTestHost.PumpUntil(() => respond.Task.IsCompleted && (vetoed || !window.IsVisible));
            respond.Task.GetAwaiter().GetResult();
            Assert.IsTrue(vetoed && window.IsVisible);
            Assert.IsTrue(IsWindowEnabled(handle), "A cancelled close must leave the window usable again.");
            window.Close();
            WpfTestHost.PumpUntil(() => !window.IsVisible);
        }
        finally { release.Set(); }
        Assert.IsTrue(writer.GetAwaiter().GetResult(), "The dispatcher must respond while another writer owns the settings file.");
        Assert.IsFalse(disabledWhileVisible, "Even a brief disabled state can flash the light WPF table surface.");
        Assert.AreEqual(1, closed);

        void CancelNextClose(object? sender, CancelEventArgs e)
        {
            window.Closing -= CancelNextClose;
            e.Cancel = true;
            vetoed = true;
        }
    }

#pragma warning disable SYSLIB1054 // This test is also compiled in the safe-only DuplicateFinder UI project.
    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(nint handle);
#pragma warning restore SYSLIB1054
}
