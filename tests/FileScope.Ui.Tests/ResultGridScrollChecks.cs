using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace FileScope.Ui.Tests;

internal sealed class ResultGridScrollChecks(DataGrid grid)
{
    private readonly ScrollViewer _viewer = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);

    public void CheckWheelRoundTripFromTop()
    {
        if (SystemParameters.WheelScrollLines == 0) return;
        Assert.AreEqual(0d, _viewer.VerticalOffset);

        for (var i = 0; i < 10; i++) Wheel(-120);
        Assert.IsTrue(_viewer.VerticalOffset > 0, "Wheel down must leave the top of the table.");

        CheckWheelUp();
        for (var i = 0; i < 30 && _viewer.VerticalOffset > 0; i++) Wheel(120);
        Assert.AreEqual(0d, _viewer.VerticalOffset, "Repeated wheel input must reach the top of the table.");
    }

    public void CheckWheelUp()
    {
        if (SystemParameters.WheelScrollLines == 0) return;
        var before = _viewer.VerticalOffset;
        Wheel(120);
        Assert.IsTrue(_viewer.VerticalOffset < before, $"Wheel up moved from {before} to {_viewer.VerticalOffset}.");
    }

    public void ScrollToBottom()
    {
        _viewer.ScrollToBottom();
        WpfTestHost.DrainLayout();
        Assert.IsTrue(_viewer.VerticalOffset > 0);
    }

    public void CheckScrollBarReturnsToTop()
    {
        // WPF's vertical thumb routes this command to its ScrollViewer.
        ScrollBar.ScrollToVerticalOffsetCommand.Execute(0d, _viewer);
        WpfTestHost.DrainLayout();
        Assert.AreEqual(0d, _viewer.VerticalOffset);
    }

    internal void Wheel(int delta, UIElement? origin = null)
    {
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = UIElement.MouseWheelEvent
        };
        (origin ?? _viewer).RaiseEvent(wheel);
        WpfTestHost.DrainLayout();
        Assert.IsTrue(wheel.Handled);
    }
}
