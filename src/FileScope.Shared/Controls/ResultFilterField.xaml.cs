using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using FileScope.Shared.Localization;

namespace FileScope.Shared.Controls;

public partial class ResultFilterField : Grid
{
    private string _onFocus = "";

    public ResultFilterField() => InitializeComponent();

    public UIElement Options { get => OptionsHost.Child; set => OptionsHost.Child = value; }

    public TextBox Editor => Input;

    private void UpdateIndicator(object sender, TextChangedEventArgs e)
    {
        var active = !string.IsNullOrWhiteSpace(Editor.Text);
        if (active == (Outline.Visibility == Visibility.Visible)) return;
        Outline.Visibility = Indicator.Visibility = active ? Visibility.Visible : Visibility.Hidden;
        if (active)
        {
            Editor.SetBinding(AutomationProperties.ItemStatusProperty, LocExtension.CreateBinding("ActiveTextFilter"));
        }
        else
        {
            Outline.BeginAnimation(OpacityProperty, null);
            Editor.ClearValue(AutomationProperties.ItemStatusProperty);
        }
    }

    private void RememberQuery(object sender, KeyboardFocusChangedEventArgs e) => _onFocus = Editor.Text.Trim();

    private void EmphasizeChange(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Outline.Visibility == Visibility.Visible && Editor.Text.Trim() != _onFocus &&
            SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
        {
            Outline.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(360))
            {
                FillBehavior = FillBehavior.Stop
            });
        }
    }
}
