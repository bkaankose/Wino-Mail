using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Graph;
using Microsoft.Graph.Models;
using Microsoft.Graph.Models.ODataErrors;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Serialization;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.SharedMailboxes;
using Wino.Core.Requests.Mail;
using Wino.Providers.Outlook.Extensions;
using Wino.Providers.Outlook.Outlook;
using FolderDeltaGetResponse = Microsoft.Graph.Me.MailFolders.Delta.DeltaGetResponse;
using MailBodyLocator = Wino.Core.Domain.Models.Intelligence.MailBodyLocator;

namespace Wino.Providers.Outlook.Synchronizers;

/// <summary>
/// Shared mailboxes of the account. Graph reaches another mailbox only as <c>/users/{address}</c>, cannot subscribe to
/// it with delegated permissions, and cannot list which mailboxes the user may open, so each one is added by its address
/// and polled with delta.
/// </summary>
public partial class OutlookSynchronizer
{
    // Exchange gives a delegate with full access every right; Graph has no call that reports them.
    private const string SharedMailboxFolderRights = "lrswipkxte";
    private const int RememberedAliasSendLimit = 50;

    private sealed record SharedMailboxWellKnownFolders(string RootFolderId, IReadOnlyDictionary<string, SpecialFolderType> Roles);

    private sealed record RememberedAliasSend(string InternetMessageId, string GraphMessageId, string AliasAddress);

    private readonly ConcurrentDictionary<string, SharedMailboxWellKnownFolders> _sharedMailboxWellKnownFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _sharedMailboxReachability = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _unreachableSharedMailboxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RememberedAliasSend> _rememberedAliasSends = [];
    private readonly object _rememberedAliasSendsGate = new();

    /// <summary>The shared mailbox that holds <paramref name="folder"/>; null for a folder of the signed-in mailbox.</summary>
    private static string MailboxOf(IMailItemFolder folder)
        => folder?.IsInSharedMailbox == true ? folder.MailboxAddress.Trim() : null;

    private static string MailboxOf(MailCopy mail) => MailboxOf(mail?.AssignedFolder);

    private static RequestInformation InMailbox(RequestInformation request, string mailboxAddress)
        => OutlookMailboxRoute.ToMailbox(request, mailboxAddress);

    /// <summary>The error mapping every generated Graph request builder sends with, so a routed call fails the same way.</summary>
    private static Dictionary<string, ParsableFactory<IParsable>> CreateGraphErrorMapping()
        => new() { { "XXX", ODataError.CreateFromDiscriminatorValue } };

    private Task<T> SendInMailboxAsync<T>(RequestInformation request, string mailboxAddress, ParsableFactory<T> factory, CancellationToken cancellationToken)
        where T : IParsable
        => _graphClient.RequestAdapter.SendAsync(InMailbox(request, mailboxAddress), factory, CreateGraphErrorMapping(), cancellationToken);

    private Task<Stream> SendStreamInMailboxAsync(RequestInformation request, string mailboxAddress, CancellationToken cancellationToken)
        => _graphClient.RequestAdapter.SendPrimitiveAsync<Stream>(InMailbox(request, mailboxAddress), CreateGraphErrorMapping(), cancellationToken);

    private Task SendNoContentInMailboxAsync(RequestInformation request, string mailboxAddress, CancellationToken cancellationToken)
        => _graphClient.RequestAdapter.SendNoContentAsync(InMailbox(request, mailboxAddress), CreateGraphErrorMapping(), cancellationToken);

    /// <summary>The mailbox of a reply or forward draft: where its local copy is, or else where the mail it answers is.</summary>
    private static string GetCreatedDraftMailbox(CreateDraftRequest request)
    {
        var preparation = request?.DraftPreperationRequest;

        return preparation?.CreatedLocalDraftCopy?.AssignedFolder != null
            ? MailboxOf(preparation.CreatedLocalDraftCopy)
            : MailboxOf(preparation?.ReferenceMailCopy);
    }

    private static string GetSentDraftMailbox(SendDraftRequest request)
    {
        var preparation = request?.Request;

        return preparation?.MailItem?.AssignedFolder != null
            ? MailboxOf(preparation.MailItem)
            : MailboxOf(preparation?.DraftFolder);
    }

    /// <summary>The shared mailbox of every shared folder of the account, by the folder's remote id.</summary>
    private async Task<Dictionary<string, string>> GetSharedMailboxesByRemoteFolderIdAsync()
    {
        var folders = await _outlookChangeProcessor.GetLocalFoldersAsync(Account.Id).ConfigureAwait(false);

        return folders
            .Where(folder => folder.IsInSharedMailbox && !string.IsNullOrEmpty(folder.RemoteFolderId))
            .GroupBy(folder => folder.RemoteFolderId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => MailboxOf(group.First()), StringComparer.Ordinal);
    }

    private static string MailboxOf(IReadOnlyDictionary<string, string> mailboxesByRemoteFolderId, MailBodyLocator locator)
        => !string.IsNullOrEmpty(locator?.RemoteFolderId) && mailboxesByRemoteFolderId.TryGetValue(locator.RemoteFolderId, out var mailbox)
            ? mailbox
            : null;

    /// <summary>The mailbox of a mail whose folder may not be loaded with it.</summary>
    private async Task<string> ResolveMailboxAsync(MailCopy mail)
    {
        if (mail == null)
            return null;

        if (mail.AssignedFolder != null)
            return MailboxOf(mail.AssignedFolder);

        var folders = await _outlookChangeProcessor.GetLocalFoldersAsync(Account.Id).ConfigureAwait(false);
        return MailboxOf(folders.Find(folder => folder.Id == mail.FolderId));
    }

    /// <summary>
    /// The server refused to open the mailbox or the folder, or does not know it. For a shared mailbox this means the
    /// user lost access or the mailbox is gone; it never means the account's own sign-in failed.
    /// </summary>
    private static bool IsMailboxAccessError(Exception exception)
    {
        if (exception is not ApiException apiException)
            return false;

        if (apiException.ResponseStatusCode is 403 or 404)
            return true;

        var code = (exception as ODataError)?.Error?.Code;

        return code is not null
               && (code.Equals("ErrorAccessDenied", StringComparison.OrdinalIgnoreCase)
                   || code.Equals("ErrorItemNotFound", StringComparison.OrdinalIgnoreCase)
                   || code.Equals("ErrorNonExistentMailbox", StringComparison.OrdinalIgnoreCase)
                   || code.Equals("MailboxNotEnabledForRESTAPI", StringComparison.OrdinalIgnoreCase)
                   || code.Equals("ResourceNotFound", StringComparison.OrdinalIgnoreCase)
                   || code.Equals("Request_ResourceNotFound", StringComparison.OrdinalIgnoreCase)
                   || code.Equals("ErrorInvalidUser", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSharedMailboxAccessError(IMailItemFolder folder, Exception exception)
        => folder?.IsInSharedMailbox == true && IsMailboxAccessError(exception);

    private static string GetGraphErrorMessage(Exception exception)
        => (exception as ODataError)?.Error?.Message ?? exception?.Message;

    public override async Task<SharedMailboxProbeResult> ProbeSharedMailboxAsync(string address, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(address))
            return new SharedMailboxProbeResult(SharedMailboxProbeStatus.NoAccess);

        var mailboxAddress = address.Trim();
        MailFolder inbox;

        try
        {
            inbox = await SendInMailboxAsync(
                _graphClient.Me.MailFolders[INBOX_NAME].ToGetRequestInformation(config => config.QueryParameters.Select = ["id", "parentFolderId"]),
                mailboxAddress,
                MailFolder.CreateFromDiscriminatorValue,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsMailboxAccessError(ex))
        {
            return new SharedMailboxProbeResult(SharedMailboxProbeStatus.NoAccess, ErrorMessage: GetGraphErrorMessage(ex));
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Probing a shared mailbox for {AccountName} failed.", Account.Name);
            return new SharedMailboxProbeResult(SharedMailboxProbeStatus.Failed, ErrorMessage: GetGraphErrorMessage(ex));
        }

        if (string.IsNullOrWhiteSpace(inbox?.ParentFolderId))
            return new SharedMailboxProbeResult(SharedMailboxProbeStatus.Failed, ErrorMessage: "Outlook returned no folder root for the mailbox.");

        var displayName = await TryGetMailboxDisplayNameAsync(mailboxAddress, cancellationToken).ConfigureAwait(false);

        return new SharedMailboxProbeResult(SharedMailboxProbeStatus.Accessible, inbox.ParentFolderId, displayName);
    }

    /// <summary>
    /// Best effort: reading another user's profile needs a directory permission the app does not ask for, so this
    /// usually fails, and a failure only means the caller falls back to another name.
    /// </summary>
    private async Task<string> TryGetMailboxDisplayNameAsync(string mailboxAddress, CancellationToken cancellationToken)
    {
        try
        {
            var user = await _graphClient.Users[mailboxAddress]
                .GetAsync(config => config.QueryParameters.Select = ["displayName"], cancellationToken)
                .ConfigureAwait(false);

            return string.IsNullOrWhiteSpace(user?.DisplayName) ? null : user.DisplayName.Trim();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Synchronizes the folder tree of every shared mailbox of the account after its own folders. A mailbox that cannot
    /// be read keeps its local data and is skipped for the rest of the round; the account and the other mailboxes go on.
    /// </summary>
    private async Task SynchronizeSharedMailboxFoldersAsync(CancellationToken cancellationToken)
    {
        _unreachableSharedMailboxes.Clear();

        var mailboxes = await _outlookChangeProcessor.GetSharedMailboxesAsync(Account.Id).ConfigureAwait(false);

        if (mailboxes == null || mailboxes.Count == 0)
            return;

        var localFolders = await _outlookChangeProcessor.GetLocalFoldersAsync(Account.Id).ConfigureAwait(false);

        foreach (var mailbox in mailboxes)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(mailbox?.Address))
                continue;

            var address = mailbox.Address.Trim();

            try
            {
                var mailboxFolders = localFolders
                    .Where(folder => string.Equals(MailboxOf(folder), address, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                await SynchronizeSharedMailboxFolderTreeAsync(mailbox, address, mailboxFolders, cancellationToken).ConfigureAwait(false);
                ReportSharedMailboxReachable(address);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _unreachableSharedMailboxes[address] = 0;
                ReportSharedMailboxUnreachable(address, ex);
            }
        }
    }

    private async Task SynchronizeSharedMailboxFolderTreeAsync(SharedMailbox mailbox,
                                                               string address,
                                                               List<MailItemFolder> localFolders,
                                                               CancellationToken cancellationToken)
    {
        var wellKnownFolders = await GetSharedMailboxWellKnownFoldersAsync(address, cancellationToken).ConfigureAwait(false);
        var rootFolderId = wellKnownFolders.RootFolderId;
        var isFullListing = !IsDeltaLink(mailbox.FolderDeltaLink);

        var request = isFullListing
            ? CreateSharedMailboxFolderListingRequest(address)
            : CreateDeltaLinkRequest(mailbox.FolderDeltaLink);

        var listedFolders = new List<MailFolder>();
        string deltaLink;

        try
        {
            var firstPage = await _graphClient.RequestAdapter.SendAsync(request,
                FolderDeltaGetResponse.CreateFromDiscriminatorValue,
                CreateGraphErrorMapping(),
                cancellationToken).ConfigureAwait(false);

            var iterator = PageIterator<MailFolder, FolderDeltaGetResponse>.CreatePageIterator(_graphClient, firstPage, folder =>
            {
                listedFolders.Add(folder);
                return true;
            });

            await iterator.IterateAsync(cancellationToken).ConfigureAwait(false);
            deltaLink = iterator.Deltalink;
        }
        catch (ApiException ex) when (ex.ResponseStatusCode == 410)
        {
            _logger.Information("The folder list state of a shared mailbox of {AccountName} expired. It is listed in full next round.", Account.Name);
            await StoreSharedMailboxStateAsync(mailbox.Id, address, string.Empty, rootFolderId).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrEmpty(deltaLink))
            throw new InvalidOperationException("Outlook returned no final folder-list delta link for a shared mailbox.");

        var containerRemoteIds = localFolders
            .Where(folder => folder.IsContainer && !string.IsNullOrEmpty(folder.RemoteFolderId))
            .Select(folder => folder.RemoteFolderId)
            .ToHashSet(StringComparer.Ordinal);

        var localByRemoteId = localFolders
            .Where(folder => !folder.IsContainer && !string.IsNullOrEmpty(folder.RemoteFolderId))
            .GroupBy(folder => folder.RemoteFolderId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var listedIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var graphFolder in listedFolders)
        {
            if (string.IsNullOrEmpty(graphFolder?.Id)
                || graphFolder.Id == rootFolderId
                || containerRemoteIds.Contains(graphFolder.Id))
            {
                continue;
            }

            if (IsResourceDeleted(graphFolder.AdditionalData))
            {
                if (localByRemoteId.Remove(graphFolder.Id))
                {
                    await _outlookChangeProcessor.DeleteFolderAsync(Account.Id, graphFolder.Id).ConfigureAwait(false);
                    _isFolderStructureChanged = true;
                }

                continue;
            }

            listedIds.Add(graphFolder.Id);

            localByRemoteId.TryGetValue(graphFolder.Id, out var existing);
            var folder = CreateSharedMailboxFolder(graphFolder, address, rootFolderId, wellKnownFolders, existing);

            if (existing != null && IsSameSharedMailboxFolder(existing, folder))
                continue;

            await _outlookChangeProcessor.InsertFolderAsync(folder).ConfigureAwait(false);
            _isFolderStructureChanged = true;
        }

        if (isFullListing)
        {
            foreach (var stale in localByRemoteId.Values.Where(folder => !listedIds.Contains(folder.RemoteFolderId)))
            {
                await _outlookChangeProcessor.DeleteFolderAsync(Account.Id, stale.RemoteFolderId).ConfigureAwait(false);
                _isFolderStructureChanged = true;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        await StoreSharedMailboxStateAsync(mailbox.Id, address, deltaLink, rootFolderId).ConfigureAwait(false);
    }

    private RequestInformation CreateSharedMailboxFolderListingRequest(string address)
    {
        var request = _graphClient.Me.MailFolders.Delta.ToGetRequestInformation();
        request.UrlTemplate = request.UrlTemplate.Insert(request.UrlTemplate.Length - 1, ",includehiddenfolders");
        request.QueryParameters.Add("includehiddenfolders", "true");

        return InMailbox(request, address);
    }

    private MailItemFolder CreateSharedMailboxFolder(MailFolder graphFolder,
                                                     string address,
                                                     string rootFolderId,
                                                     SharedMailboxWellKnownFolders wellKnownFolders,
                                                     MailItemFolder existing)
    {
        var role = wellKnownFolders.Roles.TryGetValue(graphFolder.Id, out var wellKnownRole) ? wellKnownRole : SpecialFolderType.Other;
        var folder = graphFolder.GetLocalFolder(Account.Id);

        if (existing != null)
            folder.Id = existing.Id;

        if (string.IsNullOrEmpty(folder.ParentRemoteFolderId))
            folder.ParentRemoteFolderId = rootFolderId;

        folder.MailboxAddress = address;
        folder.MailboxRole = role;
        folder.Scope = MailFolderScope.Shared;
        folder.SpecialFolderType = SpecialFolderType.Other;
        folder.IsSystemFolder = role != SpecialFolderType.Other;
        folder.IsSticky = false;
        folder.IsSynchronizationEnabled = existing?.IsSynchronizationEnabled ?? true;
        folder.ShowUnreadCount = role is SpecialFolderType.Inbox or SpecialFolderType.Other;
        folder.MyRights = SharedMailboxFolderRights;

        return folder;
    }

    private static bool IsSameSharedMailboxFolder(MailItemFolder existing, MailItemFolder folder)
        => string.Equals(existing.FolderName, folder.FolderName, StringComparison.Ordinal)
           && string.Equals(existing.ParentRemoteFolderId, folder.ParentRemoteFolderId, StringComparison.Ordinal)
           && string.Equals(existing.MailboxAddress, folder.MailboxAddress, StringComparison.Ordinal)
           && string.Equals(existing.MyRights, folder.MyRights, StringComparison.Ordinal)
           && existing.MailboxRole == folder.MailboxRole
           && existing.IsSystemFolder == folder.IsSystemFolder
           && existing.Scope == folder.Scope;

    /// <summary>
    /// The folder root and the ids of the well-known folders of a shared mailbox. Any of them except the Inbox may be
    /// missing. Kept for the synchronizer's lifetime once every folder answered.
    /// </summary>
    private async Task<SharedMailboxWellKnownFolders> GetSharedMailboxWellKnownFoldersAsync(string address, CancellationToken cancellationToken)
    {
        if (_sharedMailboxWellKnownFolders.TryGetValue(address, out var cached))
            return cached;

        var inbox = await SendInMailboxAsync(
            _graphClient.Me.MailFolders[INBOX_NAME].ToGetRequestInformation(config => config.QueryParameters.Select = ["id", "parentFolderId"]),
            address,
            MailFolder.CreateFromDiscriminatorValue,
            cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(inbox?.Id) || string.IsNullOrWhiteSpace(inbox.ParentFolderId))
            throw new InvalidOperationException("Outlook returned no Inbox for a shared mailbox.");

        var roles = new Dictionary<string, SpecialFolderType>(StringComparer.Ordinal) { [inbox.Id] = SpecialFolderType.Inbox };
        var otherFolders = new (string WellKnownName, SpecialFolderType Role)[]
        {
            (DRAFTS_NAME, SpecialFolderType.Draft),
            (SENT_NAME, SpecialFolderType.Sent),
            (DELETED_NAME, SpecialFolderType.Deleted),
            (JUNK_NAME, SpecialFolderType.Junk),
            (ARCHIVE_NAME, SpecialFolderType.Archive)
        };

        var batchContent = new BatchRequestContentCollection(_graphClient);
        var rolesByStepId = new Dictionary<string, SpecialFolderType>(StringComparer.Ordinal);

        foreach (var (wellKnownName, role) in otherFolders)
        {
            var request = InMailbox(_graphClient.Me.MailFolders[wellKnownName].ToGetRequestInformation(config => config.QueryParameters.Select = ["id"]), address);
            rolesByStepId[await batchContent.AddBatchRequestStepAsync(request).ConfigureAwait(false)] = role;
        }

        var batchResponse = await _graphClient.Batch.PostAsync(batchContent, cancellationToken).ConfigureAwait(false);
        var hasEveryAnswer = true;

        foreach (var (stepId, role) in rolesByStepId)
        {
            using var response = await batchResponse.GetResponseByIdAsync(stepId).ConfigureAwait(false);

            if (response == null || (!response.IsSuccessStatusCode && response.StatusCode != System.Net.HttpStatusCode.NotFound))
            {
                hasEveryAnswer = false;
                continue;
            }

            if (!response.IsSuccessStatusCode)
                continue;

            var folder = await batchResponse.GetResponseByIdAsync<MailFolder>(stepId).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(folder?.Id))
                roles.TryAdd(folder.Id, role);
        }

        var result = new SharedMailboxWellKnownFolders(inbox.ParentFolderId, roles);

        if (hasEveryAnswer)
            _sharedMailboxWellKnownFolders[address] = result;

        return result;
    }

    /// <summary>
    /// Stores the mailbox's folder-list state and folder root. A mailbox removed while it was synchronized loses the
    /// folders this round stored for it.
    /// </summary>
    private async Task StoreSharedMailboxStateAsync(Guid mailboxId, string address, string deltaLink, string rootFolderId)
    {
        var mailboxes = await _outlookChangeProcessor.GetSharedMailboxesAsync(Account.Id).ConfigureAwait(false);
        var stored = mailboxes?.Find(mailbox => mailbox.Id == mailboxId);

        if (stored == null)
        {
            var leftovers = (await _outlookChangeProcessor.GetLocalFoldersAsync(Account.Id).ConfigureAwait(false))
                .Where(folder => string.Equals(MailboxOf(folder), address, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(folder.RemoteFolderId))
                .ToList();

            foreach (var folder in leftovers)
                await _outlookChangeProcessor.DeleteFolderAsync(Account.Id, folder.RemoteFolderId).ConfigureAwait(false);

            if (leftovers.Count > 0)
                _isFolderStructureChanged = true;

            return;
        }

        var hasNewRoot = !string.IsNullOrWhiteSpace(rootFolderId) && !string.Equals(stored.RootFolderId, rootFolderId, StringComparison.Ordinal);

        if (string.Equals(stored.FolderDeltaLink ?? string.Empty, deltaLink ?? string.Empty, StringComparison.Ordinal) && !hasNewRoot)
            return;

        stored.FolderDeltaLink = deltaLink;

        if (hasNewRoot)
        {
            _logger.Information("The folder root of a shared mailbox of {AccountName} changed. Its container is moved to the new root.", Account.Name);
            stored.RootFolderId = rootFolderId;
            _isFolderStructureChanged = true;
        }

        await _outlookChangeProcessor.UpdateSharedMailboxAsync(stored).ConfigureAwait(false);
    }

    private void ReportSharedMailboxReachable(string address)
    {
        if (_sharedMailboxReachability.TryGetValue(address, out var wasReachable) && !wasReachable)
            _logger.Information("A shared mailbox of {AccountName} can be read again.", Account.Name);

        _sharedMailboxReachability[address] = true;
    }

    /// <summary>Logs only when the mailbox goes from readable (or unknown) to unreadable.</summary>
    private void ReportSharedMailboxUnreachable(string address, Exception exception)
    {
        if (IsMailboxAccessError(exception))
            _sharedMailboxWellKnownFolders.TryRemove(address, out _);

        if (_sharedMailboxReachability.TryGetValue(address, out var wasReachable) && !wasReachable)
            return;

        _sharedMailboxReachability[address] = false;
        _logger.Warning(exception, "A shared mailbox of {AccountName} cannot be read. Its local mail is kept. Status: {StatusCode}, error code: {ErrorCode}",
            Account.Name, (exception as ApiException)?.ResponseStatusCode, (exception as ODataError)?.Error?.Code);
    }

    private bool IsSharedMailboxSkippedThisRound(MailItemFolder folder)
        => MailboxOf(folder) is { } address && _unreachableSharedMailboxes.ContainsKey(address);

    /// <summary>
    /// Remembers a sent message whose From was an alias other than the account's own address, so the Sent folder
    /// synchronization can tell whether the server kept the alias.
    /// </summary>
    private void RememberAliasSend(SendDraftRequest request)
    {
        var alias = request?.Request?.SendingAlias;

        if (alias == null || alias.IsRootAlias || string.IsNullOrWhiteSpace(alias.AliasAddress))
            return;

        string internetMessageId = null;

        try
        {
            internetMessageId = MailHeaderExtensions.NormalizeMessageId(request.Request.Mime?.MessageId);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "The sent message's Message-ID could not be read.");
        }

        var remembered = new RememberedAliasSend(internetMessageId, request.Request.MailItem?.Id, alias.AliasAddress.Trim());

        lock (_rememberedAliasSendsGate)
        {
            _rememberedAliasSends.RemoveAll(entry => !string.IsNullOrEmpty(entry.GraphMessageId) && entry.GraphMessageId == remembered.GraphMessageId);
            _rememberedAliasSends.Add(remembered);

            if (_rememberedAliasSends.Count > RememberedAliasSendLimit)
                _rememberedAliasSends.RemoveRange(0, _rememberedAliasSends.Count - RememberedAliasSendLimit);
        }
    }

    /// <summary>
    /// Compares the From of a message found in a Sent folder with the alias it was sent from. Exchange replaces an alias
    /// with the primary address without an error when the organization does not allow sending from aliases.
    /// </summary>
    private async Task CheckSentAliasAsync(Message message, MailItemFolder folder)
    {
        if (message == null || folder?.RoleInMailbox != SpecialFolderType.Sent)
            return;

        RememberedAliasSend match;
        var internetMessageId = MailHeaderExtensions.NormalizeMessageId(message.InternetMessageId);

        lock (_rememberedAliasSendsGate)
        {
            if (_rememberedAliasSends.Count == 0)
                return;

            match = _rememberedAliasSends.Find(entry =>
                (!string.IsNullOrEmpty(entry.InternetMessageId) && string.Equals(entry.InternetMessageId, internetMessageId, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrEmpty(entry.GraphMessageId) && string.Equals(entry.GraphMessageId, message.Id, StringComparison.Ordinal)));

            if (match == null)
                return;

            _rememberedAliasSends.Remove(match);
        }

        var fromAddress = message.From?.EmailAddress?.Address?.Trim();

        if (string.IsNullOrEmpty(fromAddress))
            return;

        if (string.Equals(fromAddress, match.AliasAddress, StringComparison.OrdinalIgnoreCase))
        {
            await _outlookChangeProcessor.UpdateAliasSendCapabilityAsync(Account.Id, match.AliasAddress, AliasSendCapability.Confirmed).ConfigureAwait(false);
            return;
        }

        _logger.Information("Outlook sent a message of {AccountName} from another address than the chosen alias.", Account.Name);

        await _outlookChangeProcessor.UpdateAliasSendCapabilityAsync(Account.Id, match.AliasAddress, AliasSendCapability.Rewritten).ConfigureAwait(false);

        Messenger.Send(new InfoBarMessageRequested(
            InfoBarMessageType.Warning,
            Translator.Info_AliasRewrittenTitle,
            string.Format(Translator.Info_AliasRewrittenMessage, fromAddress, match.AliasAddress)));
    }
}
