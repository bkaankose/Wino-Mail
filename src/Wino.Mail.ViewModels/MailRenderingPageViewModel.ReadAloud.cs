#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Menus;

namespace Wino.Mail.ViewModels;

public partial class MailRenderingPageViewModel
{
    private readonly IReadAloudService? _readAloudService;
    private readonly IAppLockService? _appLockService;
    private CancellationTokenSource? _readAloudCancellation;

    private MailOperationMenuItem? CreateReadAloudMenuItem()
        => _readAloudService is null || CurrentRenderModel is null
            ? null
            : MailOperationMenuItem.Create(
                _readAloudCancellation is null ? MailOperation.ReadAloud : MailOperation.StopReadAloud,
                isSecondaryMenuItem: true);

    private void StartReadAloud()
    {
        if (_readAloudService is not { } service || CurrentRenderModel is null || _readAloudCancellation is not null)
            return;

        var sender = string.IsNullOrWhiteSpace(FromName) ? FromAddress : FromName;
        var text = string.Join('\n', Subject, sender, MessageReader?.GetCurrentMessageText());
        var cancellation = new CancellationTokenSource();

        _readAloudCancellation = cancellation;
        InitializeCommandBarItems();

        // Not awaited: the menu command stays busy while it is awaited, and the same command stops the reading.
        _ = ReadAloudAsync(service, text, cancellation);
    }

    private async Task ReadAloudAsync(IReadAloudService service, string text, CancellationTokenSource cancellation)
    {
        // Subscribed only while speaking: the app lock service outlives every reader.
        EventHandler stopWhenLocked = (_, _) =>
        {
            if (_appLockService?.IsLocked == true)
                _ = ExecuteUIThread(() =>
                {
                    if (ReferenceEquals(_readAloudCancellation, cancellation))
                        cancellation.Cancel();
                });
        };

        if (_appLockService is not null)
            _appLockService.StateChanged += stopWhenLocked;

        try
        {
            await service.SpeakAsync(text, cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Reading the message aloud failed.");
            _dialogService.InfoBarMessage(Translator.MailReadAloud_FailedTitle, ex.Message, InfoBarMessageType.Error);
        }
        finally
        {
            if (_appLockService is not null)
                _appLockService.StateChanged -= stopWhenLocked;
        }

        await ExecuteUIThread(() =>
        {
            if (ReferenceEquals(_readAloudCancellation, cancellation))
            {
                _readAloudCancellation = null;
                InitializeCommandBarItems();
            }

            cancellation.Dispose();
        });
    }

    private void StopReadAloud()
    {
        if (_readAloudCancellation is not { } cancellation)
            return;

        _readAloudCancellation = null;
        cancellation.Cancel();
    }
}
