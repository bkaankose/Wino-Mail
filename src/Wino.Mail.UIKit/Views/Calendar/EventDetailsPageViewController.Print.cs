using Foundation;
using GameController;
using ObjCRuntime;
using UIKit;
using Wino.Core.Domain;

namespace Wino.Mail.UIKit.Views.Calendar;

/// <summary>
/// Cmd+P prints the event (Windows EventDetailsPage Ctrl+P, Mac event details Cmd+P), like the Print action. While a
/// hardware keyboard is attached the page takes key focus when it appears, unless a text input is editing, so Cmd+P
/// prints the event and not the calendar behind it.
/// </summary>
public sealed partial class EventDetailsPageViewController
{
    private const string PrintSelector = "eventDetailsPrint:";
    private bool _printKeyCommandInstalled;

    private void InstallPrintKeyCommand()
    {
        if (_printKeyCommandInstalled || !ViewModel.CanPrintEvent) return;
        _printKeyCommandInstalled = true;
        var command = UIKeyCommand.Create(new NSString("p"), UIKeyModifierFlags.Command, new Selector(PrintSelector));
        command.DiscoverabilityTitle = new NSString(Translator.MailOperation_Print);
        command.WantsPriorityOverSystemBehavior = true;
        AddKeyCommand(command);
    }

    public override bool CanBecomeFirstResponder => true;

    public override bool CanPerform(Selector action, NSObject? withSender)
        => action.Name == PrintSelector
            ? !_released && ViewModel.PrintEventCommand.CanExecute(null)
            : base.CanPerform(action, withSender);

    [Export(PrintSelector)]
    private void PrintKey(UIKeyCommand command)
    {
        if (ViewModel.PrintEventCommand.CanExecute(null)) ViewModel.PrintEventCommand.Execute(null);
    }

    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        if (_released || !ViewModel.CanPrintEvent || GCKeyboard.CoalescedKeyboard is null || ViewIfLoaded?.Window is not { } window) return;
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
