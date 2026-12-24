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

    internal static void CheckOpenAndCopy(ContextMenu menu, RecordingFileShell shell, DataGrid grid, object secondRow,
        string firstPath, string secondPath, TextBlock error)
    {
        var strings = LocalizationService.Instance;
        MenuItem Item(string key) => menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, strings[key]));
        var open = Item("FileOpenMenu");
        var choose = Item("FileOpenWithMenu");
        var file = Item("CopyFilePathMenu");
        var folder = Item("CopyFolderPathMenu");
        Assert.IsTrue(open.IsEnabled && choose.IsEnabled && file.IsEnabled && folder.IsEnabled);
        open.Command.Execute(null);
        choose.Command.Execute(null);
        CollectionAssert.AreEqual(new[] { ("open", firstPath), ("choose", firstPath) }, shell.Requests);
        shell.Succeed = false;
        open.Command.Execute(null);
        WpfTestHost.DrainLayout();
        Assert.AreEqual(strings.Format("FileOpenError", firstPath), error.Text);
        folder.Command.Execute(null);
        WpfTestHost.DrainLayout();
        Assert.AreEqual(strings["FileClipboardError"], error.Text);
        shell.Succeed = true;
        file.Command.Execute(null);
        WpfTestHost.DrainLayout();
        Assert.AreEqual(Visibility.Collapsed, error.Visibility);
        Assert.AreEqual(firstPath, shell.Clipboard);

        grid.SelectedItems.Add(secondRow);
        WpfTestHost.DrainLayout();
        Assert.IsFalse(open.IsEnabled || choose.IsEnabled);
        open.Command.Execute(null);
        choose.Command.Execute(null);
        Assert.HasCount(3, shell.Requests);
        Assert.IsTrue(file.IsEnabled && folder.IsEnabled);
        file.Command.Execute(null);
        Assert.AreEqual(firstPath + Environment.NewLine + secondPath, shell.Clipboard);
        folder.Command.Execute(null);
        Assert.AreEqual(Path.GetDirectoryName(firstPath) + Environment.NewLine + Path.GetDirectoryName(secondPath), shell.Clipboard);
        grid.SelectedItems.Remove(secondRow);
        shell.Requests.Clear();
        WpfTestHost.DrainLayout();
    }

    internal static void CheckSpacing(DataGrid grid, Action<Action<Window>> inOptions, Func<FileMenuSpacing> read)
    {
        WpfTestHost.DrainLayout();
        var cell = VisualTreeQueries.VisualChildren<DataGridCell>(grid).First(c => c.DataContext == grid.SelectedItem);
        var menu = (FileRowContextMenu)DataGridRow.GetRowContainingElement(cell).ContextMenu;
        menu.PlacementTarget = grid;
        var (standardHeight, standardFont) = Measure(FileMenuSpacing.Standard, 5);
        Change(FileMenuSpacing.Large, save: false);
        Assert.AreEqual(FileMenuSpacing.Standard, read());
        Assert.AreEqual(FileMenuSpacing.Standard, menu.ItemSpacing);
        Change(FileMenuSpacing.Large, save: true);
        var (largeHeight, largeFont) = Measure(FileMenuSpacing.Large, 9);
        Change(FileMenuSpacing.ExtraLarge, save: true);
        var (extraHeight, extraFont) = Measure(FileMenuSpacing.ExtraLarge, 13);
        Assert.AreEqual(standardFont, largeFont);
        Assert.AreEqual(standardFont, extraFont);
        Assert.AreEqual(standardHeight + 8, largeHeight, 1);
        Assert.AreEqual(standardHeight + 16, extraHeight, 1);

        void Change(FileMenuSpacing next, bool save)
        {
            var before = read();
            inOptions(dialog =>
            {
                var tab = (TabItem)dialog.FindName("SettingsTab");
                tab.IsSelected = true;
                dialog.UpdateLayout();
                var panel = (ApplicationSettingsPanel)tab.Content;
                var selector = (ComboBox)panel.FindName("MenuSpacingSelector");
                Assert.IsTrue(selector.IsVisible && selector.IsEnabled);
                Assert.AreEqual(before, panel.MenuSpacing);
                selector.SelectedValue = next;
                var footer = new OptionsFooterChecks(dialog);
                if (save) footer.SaveAndWait();
                else footer.Cancel.Command.Execute(null);
            });
            Assert.AreEqual(save ? next : before, read());
        }

        (double Height, double Font) Measure(FileMenuSpacing expected, int padding)
        {
            menu.LayoutTransform = new ScaleTransform(1.5, 1.5);
            menu.IsOpen = true;
            try
            {
                WpfTestHost.DrainLayout();
                Assert.AreEqual(expected, menu.ItemSpacing);
                var items = menu.Items.OfType<MenuItem>().Where(item => item.IsVisible).ToArray();
                foreach (var item in items)
                {
                    var border = (Border)item.Template.FindName("Border", item);
                    Assert.AreEqual(new Thickness(2, padding, 2, padding), border.Padding);
                    var label = (ContentPresenter)item.Template.FindName("HeaderHost", item);
                    Assert.IsTrue(label.ActualWidth >= label.DesiredSize.Width - label.Margin.Left - label.Margin.Right - 1);
                }
                var open = items.Single(item => Equals(item.Header, LocalizationService.Instance["FileOpenMenu"]));
                Assert.IsTrue(open.IsEnabled);
                foreach (var x in new[] { 5d, open.ActualWidth / 2, open.ActualWidth - 5 })
                {
                    foreach (var y in new[] { 2d, open.ActualHeight - 2 })
                    {
                        var hit = open.InputHitTest(new Point(x, y)) as DependencyObject;
                        Assert.IsTrue(hit == open || (hit != null && open.IsAncestorOf(hit)), "Padding must be clickable.");
                    }
                }
                if (expected == FileMenuSpacing.ExtraLarge)
                {
                    menu.MaxHeight = 120;
                    WpfTestHost.DrainLayout();
                    var scroll = VisualTreeQueries.VisualChildren<ScrollViewer>(menu).First();
                    Assert.IsTrue(scroll.ScrollableHeight > 0);
                    scroll.ScrollToEnd();
                    WpfTestHost.DrainLayout();
                    Assert.IsTrue(scroll.VerticalOffset > 0);
                }
                return (open.ActualHeight, open.FontSize);
            }
            finally { menu.IsOpen = false; WpfTestHost.DrainLayout(); }
        }
    }

    internal sealed class RecordingFileShell : IFileShellService
    {
        public List<(string Action, string Path)> Requests { get; } = [];
        public bool Succeed { get; set; } = true;
        public string? Clipboard { get; private set; }
        public bool TryCopyText(string text)
        {
            if (Succeed) Clipboard = text;
            return Succeed;
        }
        public Task<bool> TryOpenAsync(string fullPath, bool chooseApplication)
        {
            Requests.Add((chooseApplication ? "choose" : "open", fullPath));
            return Task.FromResult(Succeed);
        }
        public TaskCompletionSource<bool>? ExplorerCompletion { get; set; }
        public Task<bool> TryShowPropertiesAsync(string fullPath) { Requests.Add(("properties", fullPath)); return Task.FromResult(Succeed); }
        public Task<bool> TryShowInExplorerAsync(string fullPath)
        {
            Requests.Add(("explorer", fullPath));
            return ExplorerCompletion?.Task ?? Task.FromResult(Succeed);
        }
    }
}
