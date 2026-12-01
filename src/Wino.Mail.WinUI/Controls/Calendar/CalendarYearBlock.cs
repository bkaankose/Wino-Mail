using System;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Wino.Mail.WinUI.Controls.Calendar;

/// <summary>
/// The twelve month cards of one year in the year view's grid.
/// </summary>
public sealed partial class CalendarYearBlock : UserControl
{
    private const int MonthsPerYear = 12;

    private readonly Grid _grid = new();
    private readonly CalendarYearMonthCard[] _cards = new CalendarYearMonthCard[MonthsPerYear];
    private int _columns;

    [GeneratedDependencyProperty]
    public partial CalendarYearItem? Year { get; set; }

    public CalendarYearBlock()
    {
        for (var month = 0; month < MonthsPerYear; month++)
        {
            _cards[month] = new CalendarYearMonthCard();
            _grid.Children.Add(_cards[month]);
        }

        Content = _grid;
    }

    internal CalendarYearControl? Owner
    {
        set
        {
            foreach (var card in _cards)
                card.Owner = value;
        }
    }

    internal void ApplyLayout(int columns, double cardHeight, double spacing)
    {
        var rows = MonthsPerYear / columns;

        _grid.ColumnSpacing = spacing;
        _grid.RowSpacing = spacing;
        Height = rows * cardHeight + (rows - 1) * spacing;

        if (columns == _columns)
            return;

        _columns = columns;
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();

        for (var column = 0; column < columns; column++)
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var row = 0; row < rows; row++)
            _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        for (var month = 0; month < MonthsPerYear; month++)
        {
            Grid.SetColumn(_cards[month], month % columns);
            Grid.SetRow(_cards[month], month / columns);
        }
    }

    partial void OnYearChanged(CalendarYearItem? newValue)
    {
        if (newValue is null)
            return;

        for (var month = 0; month < MonthsPerYear; month++)
        {
            _cards[month].Month = new CalendarYearMonthItem(
                new DateOnly(newValue.Year, month + 1, 1),
                newValue.FirstDayOfWeek,
                newValue.Culture,
                newValue.Today);
        }
    }
}
