using Wino.Core.Domain;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// A message the server holds until its send time (Windows MailRenderingPage ServerScheduledSendBar, macOS
/// <c>MailRenderingPageViewController.ScheduledSend</c>): an informational bar under the header with Cancel sending.
/// The ViewModel offers no other mail command for it.
/// </summary>
internal sealed partial class MailReaderView
{
    private WinoInfoBar? _serverScheduledBar;

    partial void BuildScheduledSend()
    {
        var bar = _serverScheduledBar = Bindings.Own(new WinoInfoBar(WinoInfoBarSeverity.Informational, null, Translator.SendLater_ServerScheduledReaderMessage)
        {
            ActionTitle = Translator.SendLater_CancelSending,
            IsClosable = false,
        });
        _scheduledSendSlot.SetChild(bar.Root);
        Action<WinoInfoBar> cancel = _ =>
        {
            if (!IsReleased && ViewModel.CancelServerScheduledSendCommand.CanExecute(null)) Observe(ViewModel.CancelServerScheduledSendCommand.ExecuteAsync(null));
        };
        bar.ActionInvoked += cancel;
        Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= cancel));
        Bind.Bind(nameof(MailRenderingPageViewModel.ServerScheduledSendTitle), static vm => vm.ServerScheduledSendTitle, title => bar.Title = title);
        Bind.Bind(nameof(MailRenderingPageViewModel.IsServerScheduledSend), static vm => vm.IsServerScheduledSend, scheduled =>
        {
            bar.IsOpen = scheduled;
            _scheduledSendSlot.SetVisible(scheduled);
        });
#if DEBUG
        WhenDescribing(() => $"serverScheduled={ViewModel.IsServerScheduledSend} at={ViewModel.ServerScheduledSendUtc:O} bar={bar.Describe()} visible={_scheduledSendSlot.GetVisible()}");
#endif
    }
}
