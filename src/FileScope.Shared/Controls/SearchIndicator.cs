using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FileScope.Shared.Localization;
using FileScope.Shared.Presentation;
using ShapePath = System.Windows.Shapes.Path;

namespace FileScope.Shared.Controls;

/// <summary>The result tables and the F1 legend use the same 16-DIP line drawings.</summary>
public sealed class SearchIndicator : Border
{
    private static readonly Dictionary<SearchSource, Geometry> Symbols = new()
    {
        [SearchSource.Path] = Drawing("M1.5,4 Q1.5,2.5 3,2.5 H6 L8,4.5 H13 Q14.5,4.5 14.5,6 V12 Q14.5,13.5 13,13.5 H3 Q1.5,13.5 1.5,12 Z M2,6.5 H14"),
        [SearchSource.Checksum] = Drawing("M6.5,2 L4.5,14 M11.5,2 L9.5,14 M2.5,6 H14 M2,10 H13.5"),
        [SearchSource.Signature] = Drawing("M8,1.5 L14,3.8 V7 Q14,11.5 8,14.5 Q2,11.5 2,7 V3.8 Z M5,7.5 L7,9.5 11,5.5"),
        [SearchSource.Property] = Drawing("M8,1.5 A6.5,6.5 0 1 1 8,14.5 A6.5,6.5 0 1 1 8,1.5 M8,4.5 V4.8 M7,7.5 H8 V11.5 M7,11.5 H9"),
        [SearchSource.Diagnostic] = Drawing("M7,2.5 Q8,0.8 9,2.5 L14.5,12.5 Q15.2,14 13.5,14 H2.5 Q0.8,14 1.5,12.5 Z M8,6 V9 M8,11.3 V11.5"),
        [SearchSource.Comparison] = Drawing("M2.5,3.5 V9 H13 M9,5 L13,9 9,13")
    };

    public static readonly DependencyProperty HitProperty = DependencyProperty.Register(
        nameof(Hit), typeof(SearchHit), typeof(SearchIndicator), new PropertyMetadata(null, OnHitChanged));

    public SearchHit? Hit { get => (SearchHit?)GetValue(HitProperty); set => SetValue(HitProperty, value); }

    static SearchIndicator() => ResultToolTip.Track<SearchIndicator>();

    public SearchIndicator()
    {
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent;
        Width = 20;
        Height = 24;
        Margin = new(0, 0, 3, 0);
        VerticalAlignment = VerticalAlignment.Center;
        ToolTipOpening += ShowMatch;
    }

    private static Geometry Drawing(string data)
    {
        var shape = Geometry.Parse(data);
        shape.Freeze();
        return shape;
    }

    internal static ShapePath Glyph(SearchSource source)
    {
        var icon = new ShapePath
        {
            Width = 16,
            Height = 16,
            Data = Symbols[source],
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        icon.SetResourceReference(ShapePath.StrokeProperty, source == SearchSource.Comparison ? "MutedBrush" : "SystemFillColorAttentionBrush");
        return icon;
    }

    private static void OnHitChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var indicator = (SearchIndicator)sender;
        if (indicator.ToolTip is ToolTip old) old.IsOpen = false;
        if (e.NewValue is not SearchHit hit || hit.Source == SearchSource.FileName)
        {
            PropertyChangedEventManager.RemoveHandler(LocalizationService.Instance, indicator.RefreshTitle, nameof(LocalizationService.Culture));
            indicator.Visibility = Visibility.Collapsed;
            indicator.Child = null;
            indicator.ToolTip = null;
            indicator.ClearValue(AutomationProperties.NameProperty);
            indicator.ClearValue(AutomationProperties.HelpTextProperty);
            return;
        }

        if (indicator.Child == null)
        {
            PropertyChangedEventManager.AddHandler(LocalizationService.Instance, indicator.RefreshTitle, nameof(LocalizationService.Culture));
        }
        indicator.Child = Glyph(hit.Source);
        AutomationProperties.SetHelpText(indicator, hit.Value);
        indicator.ToolTip = new ToolTip { MaxWidth = 440 };
        indicator.UpdateTitle(hit);
        indicator.Visibility = Visibility.Visible;
    }

    private void RefreshTitle(object? sender, PropertyChangedEventArgs e)
    {
        if (Hit is { } hit) UpdateTitle(hit);
    }

    private void UpdateTitle(SearchHit hit)
    {
        var title = hit.Title(LocalizationService.Instance);
        AutomationProperties.SetName(Child, title);
        AutomationProperties.SetName(this, title);
        var popup = (ToolTip)ToolTip;
        popup.IsOpen = false;
        popup.Content = title;
    }

    private void ShowMatch(object sender, ToolTipEventArgs e)
    {
        if (Hit is not { } hit || ToolTip is not ToolTip tip) return;
        tip.Content = Describe(hit);
    }

    // Build rich text only on hover. Keep the match in view even for long paths and catalog reports.
    internal static TextBlock Describe(SearchHit hit)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 400 };
        text.Inlines.Add(new Run(hit.Title(LocalizationService.Instance)) { FontWeight = FontWeights.SemiBold });
        if (hit.Value.Length == 0) return text;

        var end = hit.Start + hit.Length;
        var left = Math.Max(0, hit.Start - 60);
        var right = end + Math.Min(60, hit.Value.Length - end);
        if (left > 0 && left < hit.Value.Length && char.IsLowSurrogate(hit.Value[left])) left--;
        if (right < hit.Value.Length && char.IsLowSurrogate(hit.Value[right])) right++;
        text.Inlines.Add(new LineBreak());
        text.Inlines.Add(new Run((left > 0 ? "…" : "") + hit.Value[left..hit.Start]));
        var matchEnd = hit.Start + Math.Min(96, hit.Length);
        if (matchEnd < end && char.IsLowSurrogate(hit.Value[matchEnd])) matchEnd--;
        text.Inlines.Add(new Run(hit.Value[hit.Start..matchEnd] + (matchEnd < end ? "…" : ""))
        {
            FontWeight = FontWeights.Bold,
            TextDecorations = TextDecorations.Underline
        });
        text.Inlines.Add(new Run(hit.Value[end..right] + (right < hit.Value.Length ? "…" : "")));
        return text;
    }
}
