using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Wino.Mail.WinUI.Controls.Suggestions;

/// <summary>
/// Lays out the strip's message and its buttons on one line: the buttons follow the message directly, and the message
/// wraps in the width the buttons leave. The first child is the message.
/// </summary>
public partial class SuggestionStripPanel : Panel
{
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(SuggestionStripPanel), new PropertyMetadata(8d, OnLayoutPropertyChanged));

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private static void OnLayoutPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        => (sender as SuggestionStripPanel)?.InvalidateMeasure();

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
            return new Size(0, 0);

        double trailingWidth = 0;
        double height = 0;

        for (var i = 1; i < Children.Count; i++)
        {
            var child = Children[i];
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            if (child.DesiredSize.Width <= 0)
                continue;

            trailingWidth += child.DesiredSize.Width + Spacing;
            height = Math.Max(height, child.DesiredSize.Height);
        }

        var message = Children[0];
        message.Measure(new Size(Math.Max(0, availableSize.Width - trailingWidth), availableSize.Height));
        height = Math.Max(height, message.DesiredSize.Height);

        return new Size(Math.Min(availableSize.Width, message.DesiredSize.Width + trailingWidth), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0)
            return finalSize;

        var message = Children[0];
        message.Arrange(new Rect(0, (finalSize.Height - message.DesiredSize.Height) / 2, message.DesiredSize.Width, message.DesiredSize.Height));

        var x = message.DesiredSize.Width;

        for (var i = 1; i < Children.Count; i++)
        {
            var child = Children[i];
            var size = child.DesiredSize;
            if (size.Width <= 0)
            {
                child.Arrange(new Rect(x, 0, 0, 0));
                continue;
            }

            x += Spacing;
            child.Arrange(new Rect(x, (finalSize.Height - size.Height) / 2, size.Width, size.Height));
            x += size.Width;
        }

        return finalSize;
    }
}
