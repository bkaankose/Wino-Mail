using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Linux.Infrastructure;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Calendar;

/// <summary>
/// Print in the period row's More menu (Windows: the More menu at the end of the calendar title bar) opens the Print
/// calendar dialog. Ctrl+P prints the open event when the focus is in its details, as the event page's own Ctrl+P does on
/// Windows, and the calendar otherwise.
/// </summary>
internal sealed partial class CalendarPageView
{
    partial void BuildPrint()
    {
        if (!ViewModel.CanPrintCalendar) return;
        _activated.Add(() => _toolbar.MoreItems = AddPrintItem);
    }

    private void AddPrintItem(WinoMenuBuilder menu)
        => menu.Item(Translator.MailOperation_Print, () => TryPrintCalendar(), ViewModel.PrintCalendarCommand.CanExecute(null),
            LinuxKeymap.AcceleratorFor(LinuxKeymap.CalendarPrint), WinoIconGlyph.Print);

    private bool TryPrintCalendar()
    {
        if (IsReleased || !ViewModel.CanPrintCalendar || !ViewModel.PrintCalendarCommand.CanExecute(null)) return false;
        ViewModel.PrintCalendarCommand.Execute(null);
        return true;
    }

    internal bool TryPrint()
    {
        if (IsReleased) return false;
        if (_details is EventDetailsView details && _detailsZone.GetVisible() && Root.GetRoot() is Gtk.Window window
            && window.GetFocus() is { } focus && focus.IsAncestor(_detailsZone))
            return details.TryPrint();
        return TryPrintCalendar();
    }
}
