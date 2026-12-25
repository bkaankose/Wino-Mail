using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using WinRT;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// Places items on one line by fractions of the available width, such as the hours of a day. An item without a length
/// takes the width it asks for.
/// </summary>
public sealed partial class FractionLayout : NonVirtualizingLayout
{
    private const double MinimumItemWidth = 2;
    private const double TextSpacing = 6;

    /// <summary>Shows only every second, third and so on item when their texts would run into each other.</summary>
    public bool SkipsCrowdedItems { get; set; }

    public static readonly DependencyProperty StartProperty = DependencyProperty.RegisterAttached(
        "Start", typeof(double), typeof(FractionLayout), new PropertyMetadata(0d));

    public static readonly DependencyProperty LengthProperty = DependencyProperty.RegisterAttached(
        "Length", typeof(double), typeof(FractionLayout), new PropertyMetadata(0d));

    [DynamicWindowsRuntimeCast(typeof(double))]
    public static double GetStart(DependencyObject element) => (double)element.GetValue(StartProperty);

    public static void SetStart(DependencyObject element, double value) => element.SetValue(StartProperty, value);

    [DynamicWindowsRuntimeCast(typeof(double))]
    public static double GetLength(DependencyObject element) => (double)element.GetValue(LengthProperty);

    public static void SetLength(DependencyObject element, double value) => element.SetValue(LengthProperty, value);

    protected override Size MeasureOverride(NonVirtualizingLayoutContext context, Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        var height = 0d;

        foreach (var child in context.Children)
        {
            var length = GetLength(child);
            child.Measure(new Size(length > 0 ? Math.Max(MinimumItemWidth, length * width) : double.PositiveInfinity, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(NonVirtualizingLayoutContext context, Size finalSize)
    {
        var step = SkipsCrowdedItems ? GetStep(context, finalSize.Width) : 1;

        for (var index = 0; index < context.Children.Count; index++)
        {
            var child = context.Children[index];
            if (index % step != 0)
            {
                child.Arrange(new Rect(0, 0, 0, 0));
                continue;
            }

            var length = GetLength(child);
            var width = length > 0 ? Math.Max(MinimumItemWidth, length * finalSize.Width) : child.DesiredSize.Width;
            child.Arrange(new Rect(GetStart(child) * finalSize.Width, 0, width, finalSize.Height));
        }

        return finalSize;
    }

    private static int GetStep(NonVirtualizingLayoutContext context, double width)
    {
        if (context.Children.Count < 2)
            return 1;

        var distance = (GetStart(context.Children[1]) - GetStart(context.Children[0])) * width;
        if (distance <= 0)
            return 1;

        var widest = 0d;
        foreach (var child in context.Children)
            widest = Math.Max(widest, child.DesiredSize.Width);

        return Math.Max(1, (int)Math.Ceiling((widest + TextSpacing) / distance));
    }
}
