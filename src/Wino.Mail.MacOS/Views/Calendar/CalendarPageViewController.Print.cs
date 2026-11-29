using AppKit;
using Foundation;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Calendar;

/// <summary>
/// Print calendar (Windows CalendarPage title bar Print, Ctrl+P): Print in the toolbar's More menu and Cmd+P open the shared
/// print flow, whose options sheet and print panel attach to this window. Cmd+P with the focus in the event details
/// pane prints the event instead (EventDetailsPageViewController).
/// </summary>
public sealed partial class CalendarPageViewController
{
    private NSObject? _printKeyMonitor;

    private void BindPrint()
    {
        _toolbar.PrintRequested += ToolbarPrintRequested;
        Bindings.Own(new CommandBinding(ViewModel.PrintCalendarCommand, () => null,
            enabled => _toolbar.SetPrint(ViewModel.CanPrintCalendar, enabled), Dispatcher, ReportError));
        _toolbar.SetPrint(ViewModel.CanPrintCalendar, ViewModel.PrintCalendarCommand.CanExecute(null));
        if (!ViewModel.CanPrintCalendar || _printKeyMonitor is not null) return;
        _printKeyMonitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.KeyDown, HandlePrintKeyDown);
        Bindings.Own(new ActionDisposable(ReleasePrint));
    }

    private void ToolbarPrintRequested(object? sender, EventArgs args) => PrintCalendar();

    private void PrintCalendar()
    {
        if (_released || !ViewModel.PrintCalendarCommand.CanExecute(null)) return;
        CloseQuickEvent();
        Observe(ViewModel.PrintCalendarCommand.ExecuteAsync(null));
    }

    private NSEvent? HandlePrintKeyDown(NSEvent theEvent)
    {
        if (_released || !EventDetailsPageViewController.IsPrintShortcut(theEvent) || !ViewLoaded || View.Window is not { } window
            || theEvent.Window != window || window.AttachedSheet is not null || View.IsHiddenOrHasHiddenAncestor)
            return theEvent;
        if (window.FirstResponder is NSView focused && !_detailsZone.Hidden && focused.IsDescendantOf(_detailsContent)) return theEvent;
        PrintCalendar();
        return null;
    }

    private void ReleasePrint()
    {
        _toolbar.PrintRequested -= ToolbarPrintRequested;
        if (_printKeyMonitor is null) return;
        NSEvent.RemoveMonitor(_printKeyMonitor);
        _printKeyMonitor = null;
    }
}
