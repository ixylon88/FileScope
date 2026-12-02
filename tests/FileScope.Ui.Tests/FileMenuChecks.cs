using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FileScope.Ui.Tests;

internal static class FileMenuChecks
{
    public static MenuItem MenuFor(ContextMenu menu, System.Windows.Input.ICommand command) =>
        menu.Items.OfType<MenuItem>().Single(item => ReferenceEquals(item.Command, command));

    public static void InvokeMenuItem(MenuItem item) =>
        ((IInvokeProvider)new MenuItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();

    public static void CheckAppearance(ContextMenu menu, AppTheme theme)
    {
        var surface = (Border)menu.Template.FindName("MenuSurface", menu);
        var background = Assert.IsInstanceOfType<SolidColorBrush>(surface.Background);
        Assert.AreEqual(((SolidColorBrush)menu.FindResource("ContextMenuBackground")).Color, background.Color);
        Assert.AreEqual(theme == AppTheme.Dark, background.Color.R < 128);
        foreach (var item in menu.Items.OfType<MenuItem>().Where(item => item.IsVisible))
        {
            var presenter = (ContentPresenter)item.Template.FindName("Icon", item);
            var icon = Assert.IsInstanceOfType<Image>(presenter.Content);
            Assert.IsNotNull(icon.Source);
            Assert.IsTrue(presenter.IsVisible && icon.ActualWidth > 0);
        }

        var divider = menu.Items.OfType<Separator>().Single();
        if (divider.IsVisible)
        {
            var line = VisualTreeQueries.VisualChildren<Border>(divider).First();
            Assert.IsTrue(line.ActualWidth > menu.ActualWidth / 2 && line.BorderThickness.Top >= 1);
            var brush = Assert.IsInstanceOfType<SolidColorBrush>(line.BorderBrush);
            Assert.AreNotEqual(background.Color, brush.Color);
            Assert.IsGreaterThan((byte)0, brush.Color.A);
        }
    }

    public static void CheckHighlight(MenuItem hovered, MenuItem next)
    {
        hovered.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.MouseEnterEvent });
        CheckPaintedHighlight(hovered);

        // The test window can be inactive. Route the same focus event WPF delivers to a keyboard-selected item.
        next.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, Environment.TickCount, hovered, next)
            { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
        CheckPaintedHighlight(next);
        Assert.IsFalse(hovered.IsHighlighted);

        static void CheckPaintedHighlight(MenuItem item)
        {
            Assert.IsTrue(item.IsHighlighted);
            var border = (Border)item.Template.FindName("Border", item);
            var brush = Assert.IsInstanceOfType<SolidColorBrush>(border.Background);
            Assert.AreEqual(SystemColors.AccentColor, brush.Color);
            Assert.IsGreaterThanOrEqualTo(0.3, brush.Opacity);
        }
    }

    internal sealed class RecordingFileShell : IFileShellService
    {
        public List<(string Action, string Path)> Requests { get; } = [];
        public bool Succeed { get; set; } = true;
        public TaskCompletionSource<bool>? ExplorerCompletion { get; set; }
        public bool TryShowProperties(string fullPath) { Requests.Add(("properties", fullPath)); return Succeed; }
        public Task<bool> TryShowInExplorerAsync(string fullPath)
        {
            Requests.Add(("explorer", fullPath));
            return ExplorerCompletion?.Task ?? Task.FromResult(Succeed);
        }
    }
}
