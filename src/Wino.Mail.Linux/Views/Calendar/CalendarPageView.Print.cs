namespace Wino.Mail.Linux.Views.Calendar;

/// <summary>
/// Print in the period row (Windows: after Month in the calendar title bar) opens the Print calendar dialog. Ctrl+P
/// prints the open event when the focus is in its details, as the event page's own Ctrl+P does on Windows, and the
/// calendar otherwise.
/// </summary>
internal sealed partial class CalendarPageView
{
    partial void BuildPrint()
    {
        _toolbar.PrintVisible = ViewModel.CanPrintCalendar;
        _activated.Add(() => Bind.BindCommand(_toolbar.PrintButton, ViewModel.PrintCalendarCommand));
    }

    internal bool TryPrint()
    {
        if (IsReleased) return false;
        if (_details is EventDetailsView details && _detailsZone.GetVisible() && Root.GetRoot() is Gtk.Window window
            && window.GetFocus() is { } focus && focus.IsAncestor(_detailsZone))
            return details.TryPrint();
        if (!ViewModel.CanPrintCalendar || !ViewModel.PrintCalendarCommand.CanExecute(null)) return false;
        ViewModel.PrintCalendarCommand.Execute(null);
        return true;
    }
}
