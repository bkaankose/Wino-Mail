using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.UIKit.Views.Mail.Compose;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Mail;

/// <summary>
/// Send later (Windows Send split button and ScheduledSendInfoBar): a long press on Send opens a menu with Send later,
/// and a bar above the fields shows when a queued draft goes out, or that sending it failed, with Cancel.
/// </summary>
public sealed partial class ComposePageViewController
{
    private readonly WinoInfoBar _scheduledSendBar = new(WinoInfoBarSeverity.Informational) { IsClosable = false, ActionTitle = Translator.SendLater_CancelSchedule };
    private readonly UIView _scheduledSendHost = new() { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };

    private void BuildScheduledSendBar()
    {
        _scheduledSendBar.TranslatesAutoresizingMaskIntoConstraints = false;
        _scheduledSendBar.ActionInvoked += (_, _) =>
        {
            if (ViewModel.CancelScheduledSendCommand.CanExecute(null)) Observe(ViewModel.CancelScheduledSendCommand.ExecuteAsync(null));
        };
        WinoLayout.Fill(_scheduledSendBar, _scheduledSendHost, 10, 12, 4, 12);
    }

    private void BindScheduledSend()
    {
        Bind(nameof(ViewModel.IsSendScheduled), vm => vm.IsSendScheduled, _ => UpdateScheduledSendBar());
        Bind(nameof(ViewModel.IsScheduledSendFailed), vm => vm.IsScheduledSendFailed, _ => UpdateScheduledSendBar());
        Bind(nameof(ViewModel.ScheduledSendInfoTitle), vm => vm.ScheduledSendInfoTitle, _ => UpdateScheduledSendBar());
        Bind(nameof(ViewModel.ScheduledSendInfoMessage), vm => vm.ScheduledSendInfoMessage, _ => UpdateScheduledSendBar());
    }

    private void UpdateScheduledSendBar()
    {
        var scheduled = ViewModel.IsSendScheduled;
        _scheduledSendBar.Severity = ViewModel.IsScheduledSendFailed ? WinoInfoBarSeverity.Warning : WinoInfoBarSeverity.Informational;
        _scheduledSendBar.Title = ViewModel.ScheduledSendInfoTitle;
        _scheduledSendBar.Message = ViewModel.ScheduledSendInfoMessage;
        if (_scheduledSendHost.Hidden == !scheduled) return;
        _scheduledSendHost.Hidden = !scheduled;
        if (scheduled) UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new Foundation.NSString($"{ViewModel.ScheduledSendInfoTitle}. {ViewModel.ScheduledSendInfoMessage}"));
    }

    /// <summary>The menu a long press on Send opens; a tap still sends.</summary>
    private UIMenu SendMenu()
        => UIMenu.Create(string.Empty, null, UIMenuIdentifier.None, UIMenuOptions.DisplayInline,
            [UIDeferredMenuElement.CreateUncached(completion =>
            {
                var upload = ViewModel.ShouldShowSendToServerButton && !ViewModel.ShouldShowSendButton;
                completion([EditorFormatToolbar.Action(Translator.Buttons_SendLater, () => Observe(SendLaterAsync()),
                    enabled: !upload && ViewModel.SendLaterCommand.CanExecute(null), image: WinoIcons.Image(WinoIconGlyph.Clock, 16))]);
            })]);

    private async Task SendLaterAsync()
    {
        await SyncAllRecipientsAsync();
        if (ViewModel.SendLaterCommand.CanExecute(null)) await ViewModel.SendLaterCommand.ExecuteAsync(null);
    }
}
