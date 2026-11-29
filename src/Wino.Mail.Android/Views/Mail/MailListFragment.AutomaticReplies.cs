using Android.Views;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;

namespace Wino.Mail.Android.Views.Mail;

/// <summary>
/// "Automatic replies are on" above the list (Windows AutomaticRepliesInfoBar) over the shared
/// <see cref="AutomaticReplyNoticeViewModel"/>: the account (and the end of a scheduled period) as the message, Turn off as
/// the action, and the close button, which keeps the notice closed until that account's state changes.
/// </summary>
public sealed partial class MailListFragment
{
    private void BuildAutomaticRepliesBar(View view, MailListPageViewModel viewModel, IDispatcher dispatcher)
    {
        if (view.FindViewById<WinoInfoBar>(Resource.Id.mail_auto_reply_bar) is not { } bar) return;
        var notice = viewModel.AutomaticRepliesNotice;

        bar.Severity = WinoInfoBarSeverity.Informational;
        bar.Title = Translator.AutomaticReplies_NoticeTitle;
        bar.ActionTitle = Translator.AutomaticReplies_TurnOff;
        bar.IsClosable = true;
        bar.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        bar.ActionInvoked += (_, _) =>
        {
            if (notice.TurnOffCommand.CanExecute(null)) Observe(notice.TurnOffCommand.ExecuteAsync(null));
        };
        bar.Closed += (_, args) =>
        {
            if (args.Reason == WinoInfoBarCloseReason.CloseButton) notice.Dismiss();
        };

        Bindings.Own(new PropertyBinding<AutomaticReplyNoticeViewModel, string>(notice, nameof(AutomaticReplyNoticeViewModel.Message),
            static n => n.Message, message => bar.Message = message, dispatcher, ReportError));
        Bindings.Own(new PropertyBinding<AutomaticReplyNoticeViewModel, bool>(notice, nameof(AutomaticReplyNoticeViewModel.IsOpen),
            static n => n.IsOpen, open => bar.IsOpen = open, dispatcher, ReportError));
    }
}
