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

    public void RequestReset(bool confirm)
    {
        var tab = (TabItem)window.FindName("DefaultsTab");
        var tabs = (TabControl)ItemsControl.ItemsControlFromItemContainer(tab);
        Assert.AreSame(tab, tabs.Items[2]);
        tabs.SelectedItem = tab;
        window.UpdateLayout();
        var button = (Button)window.FindName("ResetSettingsButton");
        var hint = (TextBlock)window.FindName("ResetSettingsHint");
        Assert.AreEqual(LocalizationService.Instance["FactoryDefaultsHint"], hint.Text);
        Assert.IsTrue(button.IsVisible && hint.IsVisible && hint.TranslatePoint(new Point(), button).Y >= button.ActualHeight);
        var inspect = window.Dispatcher.InvokeAsync(() =>
        {
            var dialog = window.OwnedWindows.OfType<ReportDialog>().Single();
            try
            {
                Assert.IsTrue(((Button)dialog.FindName("CloseButton")).IsDefault);
                (confirm ? dialog.ConfirmCommand : dialog.CloseCommand).Execute(null);
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        try { button.Command.Execute(null); }
        finally { inspect.Abort(); }
        inspect.Task.GetAwaiter().GetResult();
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

        Assert.IsTrue(Bounds(hint).Right + 15 <= cancel.Left);
        Assert.AreEqual(8.0, save.Left - cancel.Right, 1.0);
        Assert.AreEqual(cancel.Bottom, save.Bottom, 1.0);
        Assert.AreEqual(root.ActualWidth, save.Right, 1.0);
        Assert.IsTrue(save.Bottom <= root.ActualHeight + 1);
        if (Error.IsVisible)
        {
            Assert.IsTrue(Bounds(hint).Bottom <= Bounds(Error).Top);
            Assert.IsTrue(Bounds(Error).Right + 15 <= cancel.Left);
        }
    }
}
