using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace FileScope.Ui.Tests;

internal static class ResultFilterChecks
{
    internal static void CheckIndicator(SearchIndicator indicator, LocalizationService strings, string expected)
    {
        Assert.IsTrue(indicator.IsVisible && indicator.IsHitTestVisible);
        var hit = Assert.IsInstanceOfType<SearchHit>(indicator.Hit);
        var icon = Assert.IsInstanceOfType<System.Windows.Shapes.Path>(indicator.Child);
        var accent = (SolidColorBrush)icon.FindResource("SystemFillColorAttentionBrush");
        Assert.AreEqual(accent.Color, ((SolidColorBrush)icon.Stroke).Color);
        var title = strings.Format("SearchMatchIn", strings["SearchFilePath"]);
        Assert.AreEqual(title, AutomationProperties.GetName(indicator));
        Assert.AreEqual(hit.Value, AutomationProperties.GetHelpText(indicator));
        var popup = Assert.IsInstanceOfType<ToolTip>(indicator.ToolTip);
        Assert.AreEqual(title, popup.Content);
        var tip = SearchIndicator.Describe(hit);
        Assert.AreEqual(title, tip.Inlines.OfType<Run>().First().Text);
        var highlighted = tip.Inlines.OfType<Run>().Single(run => run.FontWeight == FontWeights.Bold);
        Assert.AreEqual(expected, highlighted.Text);
        Assert.IsTrue(highlighted.TextDecorations.Count > 0);
    }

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
