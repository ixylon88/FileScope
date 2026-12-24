using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace FileScope.Ui.Tests;

internal sealed class OptionsFooterChecks(Window window)
{
    private readonly FrameworkElement _footer = (FrameworkElement)((OptionsFooterHost)window.FindName("DialogFooter")).Child;

    public Button Cancel => (Button)_footer.FindName("CancelButton");
    public Button Save => (Button)_footer.FindName("SaveButton");
    public TextBlock Error => (TextBlock)_footer.FindName("ErrorMessage");

    public void SaveAndWait()
    {
        Save.Command.Execute(null);
        WaitForSave();
    }

    public void RequestReset(bool confirm)
    {
        var tab = (TabItem)window.FindName("SettingsTab");
        var tabs = (TabControl)ItemsControl.ItemsControlFromItemContainer(tab);
        var isDuplicateFinder = window.FindName("SearchTab") is TabItem;
        Assert.HasCount(isDuplicateFinder ? 4 : 3, tabs.Items);
        Assert.AreSame(tab, tabs.Items[^1]);
        Assert.AreEqual(LocalizationService.Instance["SettingsTabTitle"], tab.Header);
        tabs.SelectedItem = tab;
        window.UpdateLayout();
        var panel = (ApplicationSettingsPanel)tab.Content;
        CheckSettingsGroups(panel, isDuplicateFinder ? "DuplicateFinder" : "FileScope");
        var button = (Button)panel.FindName("ResetSettingsButton");
        var hint = (TextBlock)panel.FindName("ResetSettingsHint");
        Assert.AreEqual(LocalizationService.Instance["FactoryDefaultsHint"], hint.Text);
        Assert.IsTrue(button.IsVisible && hint.IsVisible && hint.TranslatePoint(new Point(), button).Y >= button.ActualHeight);
        var inspect = window.Dispatcher.InvokeAsync(() =>
        {
            var dialog = window.OwnedWindows.OfType<ReportDialog>().Single();
            try
            {
                var reset = (Button)dialog.FindName("ConfirmButton");
                var cancel = (Button)dialog.FindName("CloseButton");
                Assert.IsTrue(cancel.IsDefault && cancel.IsCancel && !reset.IsDefault);
                Assert.AreEqual(8.0, cancel.TranslatePoint(new Point(), reset).X - reset.ActualWidth, 1.0);
                (confirm ? dialog.ConfirmCommand : dialog.CloseCommand).Execute(null);
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        try { button.Command.Execute(null); }
        finally { inspect.Abort(); }
        inspect.Task.GetAwaiter().GetResult();
        WaitForSave();
    }

    private static void CheckSettingsGroups(ApplicationSettingsPanel panel, string appName)
    {
        var strings = LocalizationService.Instance;
        var children = ((StackPanel)panel.FindName("SettingsGroups")).Children;
        var explorer = (TextBlock)panel.FindName("ExplorerHeading");
        var entry = (CheckBox)panel.FindName("EnableEntry");
        var appMenu = (TextBlock)panel.FindName("AppMenuHeading");
        var label = (TextBlock)panel.FindName("SpacingLabel");
        var spacing = (ComboBox)panel.FindName("MenuSpacingSelector");
        var defaults = (TextBlock)panel.FindName("DefaultsHeading");
        var dividers = children.OfType<Separator>().ToArray();
        Assert.HasCount(2, dividers);
        Assert.AreEqual(strings["ExplorerMenuTitle"], explorer.Text);
        Assert.AreEqual(strings["AppContextMenuTitle"], appMenu.Text);
        Assert.Contains(appName, appMenu.Text);
        Assert.AreEqual(strings["FileMenuSpacingLabel"], label.Text);
        Assert.AreSame(label, AutomationProperties.GetLabeledBy(spacing));
        Assert.AreEqual(strings["FactoryDefaults"], defaults.Text);
        Assert.AreSame(explorer.Style, appMenu.Style);
        Assert.AreSame(explorer.Style, defaults.Style);
        UIElement[] order = [explorer, entry, dividers[0], appMenu, label, spacing, dividers[1], defaults];
        CollectionAssert.AreEqual(order, children.Cast<UIElement>().Intersect(order).ToArray());
    }

    private void WaitForSave()
    {
        WpfTestHost.PumpUntil(() => !window.IsVisible || Save.Command.CanExecute(null));
        if (window.IsVisible)
            Assert.IsTrue(SettingsWriteChecks.AcceptsInput(window), "The options dialog must accept input again after a failed or declined save.");
    }

    public void CheckLayout(LocalizationService strings)
    {
        var hint = (TextBlock)_footer.FindName("PreviewHint");
        Assert.AreEqual(strings["OptionsPreviewHint"], hint.Text);
        Assert.AreEqual(strings["Cancel"], Cancel.Content);
        Assert.AreEqual(strings["Save"], Save.Content);
        Assert.IsTrue(Cancel.IsCancel && Save.IsDefault);

        Assert.AreEqual(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(Error));
        var critical = (SolidColorBrush)Error.FindResource("SystemFillColorCriticalBrush");
        Assert.AreEqual(critical.Color, ((SolidColorBrush)Error.Foreground).Color);

        var root = (FrameworkElement)window.Content;
        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        var cancel = Bounds(Cancel);
        var save = Bounds(Save);

        Assert.IsTrue(Bounds(hint).Right + 15 <= save.Left);
        Assert.AreEqual(8.0, cancel.Left - save.Right, 1.0);
        Assert.AreEqual(cancel.Bottom, save.Bottom, 1.0);
        Assert.AreEqual(root.ActualWidth, cancel.Right, 1.0);
        Assert.IsTrue(save.Bottom <= root.ActualHeight + 1);
        if (Error.IsVisible)
        {
            Assert.IsTrue(Bounds(hint).Bottom <= Bounds(Error).Top);
            Assert.IsTrue(Bounds(Error).Right + 15 <= save.Left);
        }
    }
}
