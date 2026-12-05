using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FileScope.Ui.Tests;

internal static class FileMenuChecks
{
    public static MenuItem MenuFor(ContextMenu menu, System.Windows.Input.ICommand command) =>
        menu.Items.OfType<MenuItem>().Single(item => ReferenceEquals(item.Command, command));

    public static void InvokeMenuItem(MenuItem item) =>
        ((IInvokeProvider)new MenuItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();

    public static void CheckExplorerIcon(MenuItem item) =>
        CheckExecutableIcon(item, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));

    public static void CheckExecutableIcon(MenuItem item, string executable)
    {
        using var native = File.Exists(executable) ? System.Drawing.Icon.ExtractIcon(executable, 0, smallIcon: true) : null;
        if (native == null)
        {
            Assert.IsNull(item.Icon);
            return;
        }
        var expected = Imaging.CreateBitmapSourceFromHIcon(native.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var actual = Assert.IsInstanceOfType<BitmapSource>(Assert.IsInstanceOfType<Image>(item.Icon).Source);
        Assert.AreEqual(expected.PixelWidth, actual.PixelWidth);
        Assert.AreEqual(expected.PixelHeight, actual.PixelHeight);
        CollectionAssert.AreEqual(Pixels(expected), Pixels(actual));

        static byte[] Pixels(BitmapSource source)
        {
            var bitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var stride = bitmap.PixelWidth * 4;
            var pixels = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyPixels(pixels, stride, 0);
            return pixels;
        }
    }

    public static void CheckAppearance(ContextMenu menu, AppTheme theme)
    {
        var surface = (Border)menu.Template.FindName("MenuSurface", menu);
        var background = Assert.IsInstanceOfType<SolidColorBrush>(surface.Background);
        Assert.AreEqual(((SolidColorBrush)menu.FindResource("ContextMenuBackground")).Color, background.Color);
        Assert.AreEqual(theme == AppTheme.Dark, background.Color.R < 128);
        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(menu).TransformBounds(new Rect(element.RenderSize));
        var gutter = Bounds((Border)menu.Template.FindName("IconGutter", menu));
        var widestLabel = 0d;
        foreach (var item in menu.Items.OfType<MenuItem>().Where(item => item.IsVisible))
        {
            var label = Bounds((ContentPresenter)item.Template.FindName("HeaderHost", item));
            Assert.IsTrue(label.Left >= gutter.Right - 1 && label.Left <= gutter.Right + 10,
                $"The label starts at {label.Left} and the icon column ends at {gutter.Right}.");
            widestLabel = Math.Max(widestLabel, label.Width);
            var verticalSpace = item.ActualHeight - Math.Max(label.Height, 16);
            Assert.IsTrue(verticalSpace is >= 9 and <= 16, $"Row height {item.ActualHeight} leaves {verticalSpace} around the content.");
            var presenter = (ContentPresenter)item.Template.FindName("Icon", item);
            Assert.AreSame(item.Icon, presenter.Content);
            if (item.Icon is Image icon)
            {
                Assert.IsNotNull(icon.Source);
                var bounds = Bounds(icon);
                Assert.IsTrue(presenter.IsVisible && bounds.Width > 0 && bounds.Left >= gutter.Left - 1 && bounds.Right <= gutter.Right + 1,
                    $"Icon bounds {bounds} must fit the shaded column {gutter}.");
            }
        }
        Assert.IsTrue(menu.ActualWidth <= Math.Max(menu.MinWidth, gutter.Width + widestLabel + 25) + 2,
            $"Menu width {menu.ActualWidth} for a {widestLabel}-wide label and {gutter.Width}-wide icon column.");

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
        public Task<bool> TryShowPropertiesAsync(string fullPath) { Requests.Add(("properties", fullPath)); return Task.FromResult(Succeed); }
        public Task<bool> TryShowInExplorerAsync(string fullPath)
        {
            Requests.Add(("explorer", fullPath));
            return ExplorerCompletion?.Task ?? Task.FromResult(Succeed);
        }
    }
}
