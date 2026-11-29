using Foundation;
using GameController;
using ObjCRuntime;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.UIKit.Phone.Mail;

namespace Wino.Mail.UIKit.Phone.Calendar;

/// <summary>
/// Print calendar (Windows CalendarPage title bar Print, Ctrl+P; Mac toolbar Print, Cmd+P): the last entry of the view
/// menu and Cmd+P on a hardware keyboard open the shared print flow (the options sheet, then the system print sheet).
/// The page takes key focus only while a hardware keyboard is attached and nothing in the window is editing; Cmd+P in
/// the event details prints the event instead (EventDetailsPageViewController).
/// </summary>
public sealed partial class CalendarPageViewController
{
    private const string PrintSelector = "calendarPrint:";
    private bool _printKeyCommandInstalled;

    private UIMenu? PrintMenuSection()
        => ViewModel.CanPrintCalendar
            ? PhoneBarItems.Inline(PhoneBarItems.Action(Translator.MailOperation_Print, WinoIconGlyph.Print, PrintCalendar))
            : null;

    private void PrintCalendar()
    {
        if (Released || !ViewModel.PrintCalendarCommand.CanExecute(null)) return;
        ClosePanel();
        CloseQuickEvent();
        Observe(ViewModel.PrintCalendarCommand.ExecuteAsync(null));
    }

    private void InstallPrintKeyCommand()
    {
        if (_printKeyCommandInstalled || !ViewModel.CanPrintCalendar) return;
        _printKeyCommandInstalled = true;
        var command = UIKeyCommand.Create(new NSString("p"), UIKeyModifierFlags.Command, new Selector(PrintSelector));
        command.DiscoverabilityTitle = new NSString(Translator.MailOperation_Print);
        command.WantsPriorityOverSystemBehavior = true;
        AddKeyCommand(command);
    }

    public override bool CanBecomeFirstResponder => true;

    public override bool CanPerform(Selector action, NSObject? withSender)
        => action.Name == PrintSelector
            ? !Released && ViewModel.PrintCalendarCommand.CanExecute(null)
            : base.CanPerform(action, withSender);

    [Export(PrintSelector)]
    private void PrintKey(UIKeyCommand command) => PrintCalendar();

    private void TakeKeyFocusForHardwareKeyboard()
    {
        if (Released || !ViewModel.CanPrintCalendar || GCKeyboard.CoalescedKeyboard is null || ViewIfLoaded?.Window is not { } window) return;
        if (IsFirstResponder || HasFirstResponder(window)) return;
        BecomeFirstResponder();
    }

    private static bool HasFirstResponder(UIView view)
    {
        if (view.IsFirstResponder) return true;
        foreach (var subview in view.Subviews)
            if (HasFirstResponder(subview)) return true;
        return false;
    }
}
