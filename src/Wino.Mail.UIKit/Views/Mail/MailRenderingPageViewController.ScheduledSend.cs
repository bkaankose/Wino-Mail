using Wino.Core.Domain;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.UIKit.Infrastructure;

namespace Wino.Mail.UIKit.Views.Mail;

/// <summary>
/// A message the server holds until its send time (Windows ServerScheduledSendBar): "Scheduled to send …" under the
/// header with Cancel sending, and no other mail commands while it shows.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private readonly WinoInfoBar _scheduledSendBar = new(WinoInfoBarSeverity.Informational, null, Translator.SendLater_ServerScheduledReaderMessage)
    {
        ActionTitle = Translator.SendLater_CancelSending,
        IsClosable = false,
        Hidden = true
    };

    private WinoInfoBar BuildScheduledSendBar()
    {
        _scheduledSendBar.ActionInvoked += (_, _) =>
        {
            if (ViewModel.CancelServerScheduledSendCommand.CanExecute(null)) Observe(ViewModel.CancelServerScheduledSendCommand.ExecuteAsync(null));
        };
        return _scheduledSendBar;
    }

    private void BindScheduledSend()
    {
        Bind(nameof(ViewModel.ServerScheduledSendUtc), vm => vm.ServerScheduledSendUtc, _ =>
        {
            _scheduledSendBar.Title = ViewModel.ServerScheduledSendTitle;
            _scheduledSendBar.Hidden = !ViewModel.IsServerScheduledSend;
            UpdateCommandBar();
        });
        var command = ViewModel.CancelServerScheduledSendCommand;
        EventHandler canExecuteChanged = (_, _) => _ = Dispatcher.ExecuteOnUIThread(UpdateScheduledSendAction);
        command.CanExecuteChanged += canExecuteChanged;
        Bindings.Own(new ActionDisposable(() => command.CanExecuteChanged -= canExecuteChanged));
        UpdateScheduledSendAction();
    }

    private void UpdateScheduledSendAction()
    {
        if (Bindings.IsDisposed) return;
        _scheduledSendBar.IsActionEnabled = ViewModel.CancelServerScheduledSendCommand.CanExecute(null);
    }
}
