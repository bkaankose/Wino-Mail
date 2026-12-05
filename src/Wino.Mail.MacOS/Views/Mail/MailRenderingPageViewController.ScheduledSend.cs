using Wino.Core.Domain;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// A message the server holds until its send time (Windows MailRenderingPage ServerScheduledSendBar): an informational
/// bar under the header with Cancel sending. The reader offers no other mail command for it.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private WinoInfoBar _serverScheduledBar = null!;

    private WinoInfoBar BuildServerScheduledSendBar()
    {
        _serverScheduledBar = new WinoInfoBar(WinoInfoBarSeverity.Informational, null, Translator.SendLater_ServerScheduledReaderMessage)
        {
            ActionTitle = Translator.SendLater_CancelSending,
            IsClosable = false,
            Hidden = true
        };
        _serverScheduledBar.ActionInvoked += (_, _) =>
        {
            if (ViewModel.CancelServerScheduledSendCommand.CanExecute(null))
                Observe(ViewModel.CancelServerScheduledSendCommand.ExecuteAsync(null));
        };
        return _serverScheduledBar;
    }

    private void BindServerScheduledSend()
    {
        Bind(nameof(ViewModel.ServerScheduledSendTitle), vm => vm.ServerScheduledSendTitle, title => _serverScheduledBar.Title = title);
        Bind(nameof(ViewModel.IsServerScheduledSend), vm => vm.IsServerScheduledSend, scheduled =>
        {
            _serverScheduledBar.Hidden = !scheduled;
            UpdateCommandBar();
        });

        var command = ViewModel.CancelServerScheduledSendCommand;
        EventHandler canExecuteChanged = (_, _) => _ = Dispatcher.ExecuteOnUIThread(UpdateServerScheduledSendAction);
        command.CanExecuteChanged += canExecuteChanged;
        Bindings.Own(new ActionDisposable(() => command.CanExecuteChanged -= canExecuteChanged));
        UpdateServerScheduledSendAction();
    }

    private void UpdateServerScheduledSendAction()
        => _serverScheduledBar.IsActionEnabled = ViewModel.CancelServerScheduledSendCommand.CanExecute(null);
}
