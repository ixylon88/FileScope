using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace FileScope.Ui.Tests;

internal static class SettingsWriteChecks
{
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

        WhileSettingsLocked(settingsPath, () =>
        {
            change();
            window.Close();
            window.Close();
            WpfTestHost.DrainLayout();
            Assert.IsTrue(window.IsVisible, "Keep the last window alive until its settings have reached disk.");
            Assert.AreEqual(originalColor, ((SolidColorBrush)surface.Background).Color, "The visible table changed color on close.");
            Assert.AreSame(item, grid.SelectedItem);
            Assert.IsTrue(VisualTreeQueries.VisualChildren<DataGridRow>(grid)
                .Any(row => row.IsVisible && row.IsSelected && ReferenceEquals(row.Item, item)));
            Assert.IsFalse(IsWindowEnabled(handle), "New input must not start work during the final save.");
            window.Closing += CancelNextClose;
        });
        WpfTestHost.PumpUntil(() => vetoed || !window.IsVisible);
        Assert.IsTrue(vetoed && window.IsVisible);
        Assert.IsTrue(IsWindowEnabled(handle), "A cancelled close must leave the window usable again.");
        window.Close();
        WpfTestHost.PumpUntil(() => !window.IsVisible);
        Assert.IsFalse(disabledWhileVisible, "Even a brief disabled state can flash the light WPF table surface.");
        Assert.AreEqual(1, closed);

        void CancelNextClose(object? sender, CancelEventArgs e)
        {
            window.Closing -= CancelNextClose;
            e.Cancel = true;
            vetoed = true;
        }
    }

    internal static void SaveOptionsWhileLocked(Window dialog, Selector list, string settingsPath)
    {
        list.SelectedIndex = 0;
        var item = list.SelectedItem;
        Assert.IsNotNull(item);
        WpfTestHost.DrainLayout();
        var surface = VisualTreeQueries.VisualChildren<Border>(list)
            .First(border => border.TemplatedParent == list && border.Background is SolidColorBrush);
        var color = ((SolidColorBrush)surface.Background).Color;
        var disabledWhileVisible = false;
        list.IsEnabledChanged += (_, e) => disabledWhileVisible |= dialog.IsVisible && Equals(e.NewValue, false);
        var save = new OptionsFooterChecks(dialog).Save.Command;

        WhileSettingsLocked(settingsPath, () =>
        {
            save.Execute(null);
            dialog.Close();
            WpfTestHost.DrainLayout();
            Assert.IsTrue(dialog.IsVisible && list.IsVisible, "A pending save must keep the dialog and its list visible.");
            Assert.IsFalse(save.CanExecute(null), "A second save must wait.");
            Assert.IsFalse(AcceptsInput(dialog), "Input must be blocked while the settings file is locked.");
            Assert.AreEqual(color, ((SolidColorBrush)surface.Background).Color, "The list changed color while saving.");
            Assert.AreSame(item, list.SelectedItem);
        });
        WpfTestHost.PumpUntil(() => !dialog.IsVisible);
        Assert.IsFalse(disabledWhileVisible, "Even a brief disabled state can flash the light Fluent surface.");
    }

    internal static bool AcceptsInput(Window window) => IsWindowEnabled(new WindowInteropHelper(window).Handle);

    // Hold the same per-file mutex that another running instance uses.
    internal static void WhileSettingsLocked(string settingsPath, Action inspect)
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var writer = Task.Run(() => JsonSettingsFile.WithWriter(settingsPath, _ =>
        {
            entered.Set();
            return release.Wait(TimeSpan.FromSeconds(2));
        }));
        bool responsive;
        try
        {
            WpfTestHost.PumpUntil(() => entered.IsSet);
            inspect();
        }
        finally
        {
            release.Set();
            responsive = writer.GetAwaiter().GetResult();
        }
        Assert.IsTrue(responsive, "The dispatcher must respond while another writer owns the settings file.");
    }

#pragma warning disable SYSLIB1054 // This test is also compiled in the safe-only DuplicateFinder UI project.
    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(nint handle);
#pragma warning restore SYSLIB1054
}
