using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Wino.Mail.WinUI.Controls.Calendar;

/// <summary>
/// Text of a calendar tile. Children are, in order: the title row, the time, the location and the attribute icons.
/// The title wraps first, the time follows when it fits, and the location wraps into the height that is left, so
/// each trims only at the bottom edge. The icons end the time line when it is shown, otherwise the first title line.
/// Without <see cref="ShowDetails"/> only the title row and the icons are laid out.
/// </summary>
public sealed partial class CalendarTileTextPanel : Panel
{
    private const double LineSpacing = 2d;
    private const double IconGap = 4d;
    private const double TitleLineHeight = 18d;
    private const double MinTitleHeightWithTime = TitleLineHeight * 2d;

    public static readonly DependencyProperty ShowDetailsProperty = DependencyProperty.Register(
        nameof(ShowDetails), typeof(bool), typeof(CalendarTileTextPanel), new PropertyMetadata(false, OnLayoutPropertyChanged));

    private bool _isTimeShown;
    private bool _isLocationShown;
    private double _titleHeight;

    public bool ShowDetails
    {
        get => (bool)GetValue(ShowDetailsProperty);
        set => SetValue(ShowDetailsProperty, value);
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((CalendarTileTextPanel)d).InvalidateMeasure();

    protected override Size MeasureOverride(Size availableSize)
    {
        _isTimeShown = false;
        _isLocationShown = false;
        _titleHeight = 0d;

        if (Children.Count < 4)
        {
            foreach (var child in Children)
            {
                child.Measure(availableSize);
            }

            return new Size(0d, 0d);
        }

        var title = Children[0];
        var time = Children[1];
        var location = Children[2];
        var attributes = Children[3];

        var width = availableSize.Width;
        var height = availableSize.Height;

        attributes.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var attributesWidth = GetAttributesWidth(attributes);
        var lineWidth = Math.Max(0d, width - attributesWidth);

        if (ShowDetails && time.Visibility == Visibility.Visible)
        {
            time.Measure(new Size(lineWidth, double.PositiveInfinity));
            var timeBlockHeight = LineSpacing + time.DesiredSize.Height;

            title.Measure(new Size(width, height));

            if (title.DesiredSize.Height + timeBlockHeight <= height)
            {
                _isTimeShown = true;
            }
            else if (height - timeBlockHeight >= MinTitleHeightWithTime)
            {
                title.Measure(new Size(width, height - timeBlockHeight));
                _isTimeShown = true;
            }
        }

        if (!_isTimeShown)
        {
            title.Measure(new Size(lineWidth, height));
            time.Measure(new Size(0d, 0d));
        }

        _titleHeight = title.DesiredSize.Height;
        var usedHeight = _titleHeight;
        var contentWidth = title.DesiredSize.Width + (_isTimeShown ? 0d : attributesWidth);

        if (_isTimeShown)
        {
            usedHeight += LineSpacing + time.DesiredSize.Height;
            contentWidth = Math.Max(contentWidth, time.DesiredSize.Width + attributesWidth);

            var remainingHeight = height - usedHeight - LineSpacing;

            if (location.Visibility == Visibility.Visible && remainingHeight >= time.DesiredSize.Height)
            {
                location.Measure(new Size(width, remainingHeight));
                _isLocationShown = location.DesiredSize.Height > 0d;
            }
        }

        if (_isLocationShown)
        {
            usedHeight += LineSpacing + location.DesiredSize.Height;
            contentWidth = Math.Max(contentWidth, location.DesiredSize.Width);
        }
        else
        {
            location.Measure(new Size(0d, 0d));
        }

        return new Size(
            double.IsInfinity(width) ? contentWidth : Math.Min(width, contentWidth),
            Math.Max(usedHeight, attributes.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count < 4)
        {
            foreach (var child in Children)
            {
                child.Arrange(new Rect(0d, 0d, finalSize.Width, finalSize.Height));
            }

            return finalSize;
        }

        var title = Children[0];
        var time = Children[1];
        var location = Children[2];
        var attributes = Children[3];

        var width = finalSize.Width;
        var attributesSize = attributes.DesiredSize;
        var lineWidth = Math.Max(0d, width - GetAttributesWidth(attributes));
        var attributesLeft = Math.Max(0d, width - attributesSize.Width);

        if (_isTimeShown)
        {
            title.Arrange(new Rect(0d, 0d, width, _titleHeight));

            var timeTop = _titleHeight + LineSpacing;
            var timeHeight = time.DesiredSize.Height;
            time.Arrange(new Rect(0d, timeTop, lineWidth, timeHeight));
            attributes.Arrange(new Rect(attributesLeft, timeTop + ((timeHeight - attributesSize.Height) / 2d), attributesSize.Width, attributesSize.Height));

            location.Arrange(_isLocationShown
                ? new Rect(0d, timeTop + timeHeight + LineSpacing, width, location.DesiredSize.Height)
                : default);
        }
        else
        {
            title.Arrange(new Rect(0d, 0d, lineWidth, _titleHeight));
            time.Arrange(default);
            location.Arrange(default);

            var firstLineHeight = Math.Min(_titleHeight, TitleLineHeight);
            attributes.Arrange(new Rect(attributesLeft, Math.Max(0d, (firstLineHeight - attributesSize.Height) / 2d), attributesSize.Width, attributesSize.Height));
        }

        return finalSize;
    }

    private static double GetAttributesWidth(UIElement attributes)
        => attributes.DesiredSize.Width > 0d ? attributes.DesiredSize.Width + IconGap : 0d;
}
