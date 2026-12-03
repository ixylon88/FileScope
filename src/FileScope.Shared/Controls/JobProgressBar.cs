using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;

namespace FileScope.Shared.Controls;

/// <summary>Mirrors this window's job progress on its taskbar button, including while minimized.</summary>
public sealed class JobProgressBar : ProgressBar
{
    private TaskbarItemInfo? _taskbar;

    // A standalone operation can show activity on the taskbar while the numeric bar is hidden.
    public static readonly DependencyProperty IsTaskbarIndeterminateProperty = DependencyProperty.Register(
        nameof(IsTaskbarIndeterminate), typeof(bool), typeof(JobProgressBar), new PropertyMetadata(false));

    public bool IsTaskbarIndeterminate
    {
        get => (bool)GetValue(IsTaskbarIndeterminateProperty);
        set => SetValue(IsTaskbarIndeterminateProperty, value);
    }

    public JobProgressBar()
    {
        Loaded += (_, _) =>
        {
            if (DesignerProperties.GetIsInDesignMode(this) || Window.GetWindow(this) is not { } window) return;
            _taskbar = window.TaskbarItemInfo ??= new TaskbarItemInfo();
            UpdateTaskbar();
        };
        Unloaded += (_, _) =>
        {
            if (_taskbar is not null) _taskbar.ProgressState = TaskbarItemProgressState.None;
            _taskbar = null;
        };
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ValueProperty || e.Property == MaximumProperty || e.Property == MinimumProperty
            || e.Property == VisibilityProperty || e.Property == IsIndeterminateProperty || e.Property == IsTaskbarIndeterminateProperty)
        {
            UpdateTaskbar();
        }
    }

    private void UpdateTaskbar()
    {
        if (_taskbar is null) return;
        // Visibility belongs to the job. IsVisible also depends on the window and its ancestors.
        var state = IsTaskbarIndeterminate ? TaskbarItemProgressState.Indeterminate
            : Visibility != Visibility.Visible ? TaskbarItemProgressState.None
            : IsIndeterminate || Maximum <= Minimum ? TaskbarItemProgressState.Indeterminate : TaskbarItemProgressState.Normal;
        _taskbar.ProgressValue = state == TaskbarItemProgressState.Normal ? (Value - Minimum) / (Maximum - Minimum) : 0;
        _taskbar.ProgressState = state;
    }
}
