#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using MailKit;
using MailKit.Net.Imap;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.AppLock;
using Wino.Core.Domain.Models.MailFileImport;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Services.MailFileImport.Pst;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Core.Services.MailFileImport;

public sealed class MailFileImportService(
    ISynchronizationManager synchronizationManager,
    IFolderService folderService,
    IAccountService accountService,
    IAccountProviderFeatureService featureService,
    IProviderFeatureAuthorizationService featureAuthorization,
    IMailProviderRegistry providers,
    IAppLockService appLockService,
    IApplicationConfiguration configuration,
    IMessenger messenger) : IMailFileImportService
{
    private const int MaxConsecutiveFailures = 10;
    private const int SynchronizationBatchSize = 500;
    private const int ErrorSharingViolation = unchecked((int)0x80070020);
    private const int ErrorLockViolation = unchecked((int)0x80070021);

    // Aborting an upload leaves open whether the server stored the message, and the next import would store it again.
    private static readonly TimeSpan CancellationGracePeriod = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);

    private readonly ILogger _logger = Log.ForContext<MailFileImportService>();
    private readonly object _lock = new();
    private CancellationTokenSource? _cancellation;
    private long _lastReportTicks;

    public MailFileImportProgress? Progress { get; private set; }

    public Task<MailFileImportContent> ReadContentAsync(string filePath, CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            try
            {
                using var store = PstMailStore.Open(filePath);
                var folders = store.ReadFolders(cancellationToken);
                var deletedItemsId = store.DeletedItemsNodeId;

                return new MailFileImportContent(
                    filePath,
                    folders.Select(folder => ToModel(folder, deletedItemsId)).ToList(),
                    Flatten(folders).Sum(folder => folder.OtherItemCount));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                _logger.Warning(ex, "The mail file could not be read.");
                throw new MailFileImportFileException(
                    ex.HResult is ErrorSharingViolation or ErrorLockViolation ? MailFileImportFileError.InUse : MailFileImportFileError.Unreadable, ex);
            }
        }, cancellationToken);

    public async Task<IReadOnlyList<MailAccount>> GetTargetAccountsAsync()
    {
        var targets = new List<MailAccount>();

        foreach (var account in await accountService.GetAccountsAsync().ConfigureAwait(false))
        {
            if (account.IsMailAccessGranted
                && account.AttentionReason == AccountAttentionReason.None
                && await synchronizationManager.CanImportMailAsync(account.Id).ConfigureAwait(false))
                targets.Add(account);
        }

        return targets;
    }

    public async Task StartAsync(MailFileImportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (appLockService.AreActionsRefused)
            throw new AppLockedException();

        var account = await accountService.GetAccountAsync(request.AccountId).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Account {request.AccountId} does not exist.");

        if (providers.GetTraits(account.ProviderType).MailImportRequiresAuthorization
            && !await featureService.IsEnabledAsync(account.Id, ProviderFeature.CrossAccountMoveImport).ConfigureAwait(false))
            throw new MailOperationDecisionRequiredException(MailOperationDecision.AuthorizeMailImport);

        CancellationTokenSource cancellation;

        lock (_lock)
        {
            if (_cancellation != null)
                throw new InvalidOperationException("Another import is running.");

            _cancellation = cancellation = new CancellationTokenSource();
        }

        Report(new MailFileImportProgress(MailFileImportState.PreparingFolders, Path.GetFileName(request.FilePath), account.Name, 0), force: true);

        _ = Task.Run(() => RunAsync(request, account, cancellation));
    }

    public void Cancel()
    {
        lock (_lock)
            _cancellation?.Cancel();
    }

    private async Task RunAsync(MailFileImportRequest request, MailAccount account, CancellationTokenSource cancellation)
    {
        var state = MailFileImportState.Stopped;
        var reason = MailFileImportStopReason.None;

        try
        {
            reason = await ImportAsync(request, account, cancellation.Token).ConfigureAwait(false);

            if (reason == MailFileImportStopReason.None)
                state = MailFileImportState.Completed;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            state = MailFileImportState.Canceled;
        }
        catch (MailImportUnavailableException ex)
        {
            _logger.Warning(ex, "Account {AccountId} cannot receive imported mail ({Reason}).", account.Id, ex.Reason);
            reason = ex.Reason == MailImportUnavailableReason.AuthorizationRequired
                ? MailFileImportStopReason.PermissionRequired
                : MailFileImportStopReason.SignInRejected;

            if (reason == MailFileImportStopReason.PermissionRequired)
                await MarkReauthorizationRequiredAsync(account.Id).ConfigureAwait(false);
        }
        catch (MailFileImportFolderException ex)
        {
            _logger.Error(ex, "The import folders of account {AccountId} could not be created.", account.Id);
            reason = MailFileImportStopReason.FolderCreationFailed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger.Error(ex, "The mail file could not be read during the import.");
            reason = MailFileImportStopReason.FileUnreadable;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "The mail file import into account {AccountId} failed.", account.Id);
            reason = MailFileImportStopReason.TooManyFailures;
        }

        lock (_lock)
            _cancellation = null;

        cancellation.Dispose();

        var result = Progress! with { State = state, StopReason = reason };
        Report(result, force: true);

        _logger.Information("Mail file import into account {AccountId} ended as {State} ({Reason}): {Imported} imported, {Already} already there, {Failed} failed of {Total}.",
            account.Id, state, reason, result.ImportedCount, result.AlreadyImportedCount, result.FailedCount, result.TotalCount);

        if (state != MailFileImportState.Canceled)
        {
            var isClean = state == MailFileImportState.Completed && result.FailedCount == 0;

            messenger.Send(new InfoBarMessageRequested(
                isClean ? InfoBarMessageType.Success : InfoBarMessageType.Warning,
                isClean ? Translator.MailFileImport_FinishedTitle : Translator.MailFileImport_IncompleteTitle,
                MailFileImportText.Describe(result)));
        }
    }

    private async Task<MailFileImportStopReason> ImportAsync(MailFileImportRequest request, MailAccount account, CancellationToken cancellationToken)
    {
        using var store = PstMailStore.Open(request.FilePath);

        var folders = store.ReadFolders(cancellationToken);
        var selectedIds = request.FolderIds.ToHashSet();
        var selected = Flatten(folders).Where(folder => folder.Messages.Count > 0 && selectedIds.Contains(folder.NodeId)).ToList();

        Report(Progress! with { TotalCount = selected.Sum(folder => folder.Messages.Count) }, force: true);

        if (selected.Count == 0)
            return MailFileImportStopReason.None;

        var builder = new MailFileImportFolderBuilder(synchronizationManager, folderService, appLockService, account);
        var (root, targets) = await builder
            .BuildAsync(folders, selected.Select(folder => folder.NodeId).ToHashSet(), request.RootFolderName, cancellationToken)
            .ConfigureAwait(false);

        // Without the store's own key the path stands for the file.
        using var journal = MailFileImportJournal.Open(
            Path.Combine(configuration.ApplicationDataFolderPath, "MailFileImport"),
            store.RecordKey ?? Path.GetFullPath(request.FilePath),
            account.Id,
            root.Id);

        await using var session = await synchronizationManager.OpenMailImportSessionAsync(account.Id).ConfigureAwait(false);

        using var uploadCancellation = new CancellationTokenSource();
        using var graceRegistration = cancellationToken.Register(() => uploadCancellation.CancelAfter(CancellationGracePeriod));

        var changedFolderIds = new HashSet<Guid>();
        var unsynchronizedCount = 0;
        var consecutiveFailures = 0;

        Report(Progress! with { State = MailFileImportState.Importing }, force: true);

        try
        {
            foreach (var folder in selected)
            {
                var target = targets[folder.NodeId];

                foreach (var entry in folder.Messages)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (journal.Contains(entry.NodeId))
                    {
                        Report(Progress! with { AlreadyImportedCount = Progress.AlreadyImportedCount + 1 });
                        continue;
                    }

                    PstMessage message;

                    try
                    {
                        message = store.ReadMessage(entry.NodeId);
                    }
                    catch (Exception ex) when (ex is PstFormatException or InvalidDataException or FormatException or ArgumentException)
                    {
                        _logger.Warning(ex, "Message {NodeId} of the mail file is damaged.", entry.NodeId);
                        Report(Progress! with { FailedCount = Progress.FailedCount + 1 });
                        continue;
                    }

                    using (message.Mime)
                    {
                        try
                        {
                            await StoreAsync(session, account, target, message, consecutiveFailures == 0 ? 3 : 2, uploadCancellation.Token, cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is not MailImportUnavailableException)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            _logger.Error(ex, "Message {NodeId} of the mail file could not be stored in account {AccountId}.", entry.NodeId, account.Id);
                            Report(Progress! with { FailedCount = Progress.FailedCount + 1 });

                            if (++consecutiveFailures >= MaxConsecutiveFailures)
                                return MailFileImportStopReason.TooManyFailures;

                            continue;
                        }
                    }

                    consecutiveFailures = 0;
                    journal.Add(entry.NodeId);
                    changedFolderIds.Add(target.Id);
                    Report(Progress! with { ImportedCount = Progress.ImportedCount + 1 });

                    if (++unsynchronizedCount >= SynchronizationBatchSize)
                    {
                        RequestSynchronization(account.Id, changedFolderIds);
                        unsynchronizedCount = 0;
                    }
                }
            }
        }
        finally
        {
            RequestSynchronization(account.Id, changedFolderIds);
        }

        return MailFileImportStopReason.None;
    }

    private async Task StoreAsync(
        IMailImportSession session, MailAccount account, MailItemFolder target, PstMessage message, int attempts,
        CancellationToken uploadCancellationToken, CancellationToken cancellationToken)
    {
        // Older mail never notifies; the memory of announced mail is small, so it only takes what could.
        if (message.Mime.MessageId is { } messageId && (account.CreatedAt is not { } createdAt || message.ReceivedUtc >= createdAt.AddDays(-2)))
            synchronizationManager.SuppressNewMailNotification(account.Id, messageId);

        var package = new MailImportPackage(message.Mime, target, message.IsRead, message.IsFlagged, message.ReceivedUtc);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await session.ImportMailAsync(package, uploadCancellationToken).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (attempt < attempts && !cancellationToken.IsCancellationRequested && MayWorkLater(ex))
            {
                _logger.Warning(ex, "Storing an imported message failed on attempt {Attempt}.", attempt);
                await Task.Delay(TimeSpan.FromSeconds(attempt == 1 ? 2 : 15), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // An answer that refuses the message itself stays the same. MailKit's "not connected" is an InvalidOperationException too.
    private static bool MayWorkLater(Exception exception)
        => exception is ServiceNotConnectedException or ServiceNotAuthenticatedException
           || exception is not (MailImportUnavailableException or ImapCommandException or InvalidOperationException or NotSupportedException);

    private void RequestSynchronization(Guid accountId, HashSet<Guid> folderIds)
    {
        if (folderIds.Count == 0)
            return;

        messenger.Send(new NewMailSynchronizationRequested(new MailSynchronizationOptions
        {
            AccountId = accountId,
            Type = MailSynchronizationType.CustomFolders,
            SynchronizationFolderIds = folderIds.ToList(),
            ExcludeMustHaveFolders = true
        }));

        folderIds.Clear();
    }

    private async Task MarkReauthorizationRequiredAsync(Guid accountId)
    {
        try
        {
            await featureAuthorization.MarkReauthorizationRequiredAsync(accountId, ProviderFeature.CrossAccountMoveImport).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not record that account {AccountId} needs the mail import permission again.", accountId);
        }
    }

    private void Report(MailFileImportProgress progress, bool force = false)
    {
        Progress = progress;

        if (!force && Environment.TickCount64 - _lastReportTicks < ProgressInterval.TotalMilliseconds)
            return;

        _lastReportTicks = Environment.TickCount64;
        messenger.Send(new MailFileImportProgressChanged(progress));
    }

    private static MailFileImportFolder ToModel(PstFolder folder, uint? deletedItemsId)
        => new(
            folder.NodeId,
            folder.Name,
            folder.Messages.Count,
            folder.Messages.Min(message => message.ReceivedUtc),
            folder.NodeId == deletedItemsId,
            folder.Children.Select(child => ToModel(child, deletedItemsId)).ToList());

    private static IEnumerable<PstFolder> Flatten(IEnumerable<PstFolder> folders)
        => folders.SelectMany(folder => Flatten(folder.Children).Prepend(folder));
}
