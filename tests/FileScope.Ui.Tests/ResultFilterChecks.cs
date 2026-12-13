using System.Windows;
using System.Windows.Automation;

namespace FileScope.Ui.Tests;

internal static class ResultFilterChecks
{
    internal static void Check(Window window, bool active)
    {
        window.UpdateLayout();
        var field = (ResultFilterField)window.FindName("FilterField");
        var editor = field.Editor;
        Assert.IsFalse(string.IsNullOrWhiteSpace(field.Caption.Text));
        Assert.AreEqual(field.Caption.Text, AutomationProperties.GetName(editor));
        Assert.AreEqual(active ? LocalizationService.Instance["ActiveTextFilter"] : "", AutomationProperties.GetItemStatus(editor));
        Assert.AreEqual(active, field.Outline.IsVisible);
        Assert.AreEqual(active, field.Indicator.IsVisible);
        Assert.IsFalse(field.Outline.IsHitTestVisible);
        Assert.IsNotNull(field.Outline.BorderBrush);
        Assert.AreEqual(field.ActualWidth, editor.ActualWidth, 1d);
        Assert.AreEqual(editor.ActualWidth, field.Outline.ActualWidth, 1d);
        Assert.AreEqual(editor.ActualHeight, field.Outline.ActualHeight, 1d);
    }
}
