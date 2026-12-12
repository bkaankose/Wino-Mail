using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// Shows the <see cref="InfoBarMessageRequested"/> messages of the shared services and ViewModels inline (Windows
/// ShellWindow, Linux InfoBarMessageRelay), such as the offer to create a task after sending a promise, and closes a
/// keyed one on <see cref="InfoBarCloseRequested"/>. The messenger holds it weakly; the container keeps the singleton.
/// </summary>
internal sealed class MacInfoBarMessageRelay
{
    private readonly AppKitDialogService _dialogs;
    private readonly IDispatcher _dispatcher;

    public MacInfoBarMessageRelay(IMessenger messenger, IMailDialogService dialogs, IDispatcher dispatcher)
    {
        _dialogs = (AppKitDialogService)dialogs;
        _dispatcher = dispatcher;
        messenger.Register<MacInfoBarMessageRelay, InfoBarMessageRequested>(this, static (relay, message) => relay._dialogs.ShowRequestedInfoBar(message));
        messenger.Register<MacInfoBarMessageRelay, InfoBarCloseRequested>(this, static (relay, message) => relay.Close(message.CloseKey));
    }

    private void Close(string closeKey) => _ = _dispatcher.ExecuteOnUIThread(() => InlineInfoBarPresenter.Close(closeKey));
}
