using System;
using Microsoft.UI.Xaml;
using Windows.Foundation;

namespace Wino.Mail.WinUI.Controls.Calendar;

public sealed class CalendarEmptySlotTappedEventArgs : EventArgs
{
    public CalendarEmptySlotTappedEventArgs(DateTime clickedDate, Point anchorPoint, Size cellSize, DateTime? endDate = null, bool isAllDay = false)
    {
        ClickedDate = clickedDate;
        IsAllDay = isAllDay;
        EndDate = endDate;
        AnchorPoint = anchorPoint;
        CellSize = cellSize;
    }

    public DateTime? EndDate { get; }
    public bool IsAllDay { get; }
    public DateTime ClickedDate { get; }
    public Point AnchorPoint { get; }
    public Size CellSize { get; }
}
