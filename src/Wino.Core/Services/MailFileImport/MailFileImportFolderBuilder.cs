#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Requests.Folder;
using Wino.Core.Services.MailFileImport.Pst;
using Wino.Services.Interfaces;

namespace Wino.Core.Services.MailFileImport;

/// <summary>Finds or creates the folders of the account that receive the folders of a mail file.</summary>
internal sealed class MailFileImportFolderBuilder(
    ISynchronizationManager synchronizationManager,
    IFolderService folderService,
    IAppLockService appLockService,
    MailAccount account)
{
    private const int MaxNameLength = 100;

    private readonly ILogger _logger = Log.ForContext<MailFileImportFolderBuilder>();

    /// <summary>The receiving folder of each file folder in <paramref name="neededFolderIds"/>, and the one above them.</summary>
    public async Task<(MailItemFolder Root, Dictionary<uint, MailItemFolder> Targets)> BuildAsync(
        IReadOnlyList<PstFolder> folders, IReadOnlySet<uint> neededFolderIds, string rootName, CancellationToken cancellationToken)
    {
        var separator = await GetNameSeparatorAsync().ConfigureAwait(false);
        var root = (await EnsureAsync([(null, CleanName(rootName, separator))], cancellationToken).ConfigureAwait(false))[0];

        var targets = new Dictionary<uint, MailItemFolder>();
        var level = folders.Where(folder => IsNeeded(folder, neededFolderIds)).Select(folder => (Folder: folder, Parent: root)).ToList();

        while (level.Count > 0)
        {
            var created = await EnsureAsync(
                level.Select(entry => ((MailItemFolder?)entry.Parent, CleanName(entry.Folder.Name, separator))).ToList(),
                cancellationToken).ConfigureAwait(false);

            var next = new List<(PstFolder Folder, MailItemFolder Parent)>();

            for (var i = 0; i < level.Count; i++)
            {
                targets[level[i].Folder.NodeId] = created[i];
                next.AddRange(level[i].Folder.Children.Where(child => IsNeeded(child, neededFolderIds)).Select(child => (child, created[i])));
            }

            level = next;
        }

        return (root, targets);
    }

    private static bool IsNeeded(PstFolder folder, IReadOnlySet<uint> neededFolderIds)
        => neededFolderIds.Contains(folder.NodeId) || folder.Children.Any(child => IsNeeded(child, neededFolderIds));

    private async Task<List<MailItemFolder>> EnsureAsync(List<(MailItemFolder? Parent, string Name)> wanted, CancellationToken cancellationToken)
    {
        var known = await folderService.GetFoldersAsync(account.Id).ConfigureAwait(false);
        var missing = wanted
            .Where(folder => Find(known, folder.Parent, folder.Name) == null)
            .DistinctBy(folder => (folder.Parent?.Id, folder.Name.ToUpperInvariant()))
            .ToList();

        Exception? failure = null;

        foreach (var (parent, name) in missing)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Requests of one kind run as one group in which only the first folder is created, so each runs alone.
            IRequestBase request = parent == null
                ? new CreateRootFolderRequest(new MailItemFolder { MailAccountId = account.Id }, name)
                : new CreateImportFolderRequest(parent, name);

            using (appLockService.AllowActionsWhileLocked())
                await synchronizationManager.QueueRequestsAsync([request], account.Id, triggerSynchronization: false, allowUndo: false).ConfigureAwait(false);

            failure = (await SynchronizeAsync(MailSynchronizationType.ExecuteRequests, cancellationToken).ConfigureAwait(false)).Exception ?? failure;
        }

        if (missing.Count > 0)
        {
            await SynchronizeAsync(MailSynchronizationType.FoldersOnly, cancellationToken).ConfigureAwait(false);
            known = await folderService.GetFoldersAsync(account.Id).ConfigureAwait(false);
        }

        var found = new List<MailItemFolder>(wanted.Count);

        foreach (var (parent, name) in wanted)
        {
            var folder = Find(known, parent, name)
                ?? throw new MailFileImportFolderException("The account did not return a folder the import created.", failure);

            // "Only system folders" leaves new folders off, and imported mail would never show.
            if (!folder.IsSynchronizationEnabled)
            {
                await folderService.ChangeFolderSynchronizationStateAsync(folder.Id, true).ConfigureAwait(false);
                folder.IsSynchronizationEnabled = true;
            }

            found.Add(folder);
        }

        _logger.Information("Prepared {Count} import folder(s) of account {AccountId}, {Created} new.", wanted.Count, account.Id, missing.Count);
        return found;
    }

    private Task<MailSynchronizationResult> SynchronizeAsync(MailSynchronizationType type, CancellationToken cancellationToken)
        => synchronizationManager.SynchronizeMailAsync(new MailSynchronizationOptions { AccountId = account.Id, Type = type }, cancellationToken);

    private static MailItemFolder? Find(List<MailItemFolder> folders, MailItemFolder? parent, string name)
        => folders.FirstOrDefault(folder => !folder.IsInSharedMailbox
            && string.Equals(folder.FolderName, name, StringComparison.OrdinalIgnoreCase)
            && (parent == null
                // Some servers report the id of a root that is no folder of the account.
                ? string.IsNullOrEmpty(folder.ParentRemoteFolderId) || folders.All(other => other.RemoteFolderId != folder.ParentRemoteFolderId)
                : folder.ParentRemoteFolderId == parent.RemoteFolderId));

    /// <summary>The character an IMAP server puts between folder names, which no name may contain.</summary>
    private async Task<char?> GetNameSeparatorAsync()
    {
        if (account.ProviderType != MailProviderType.IMAP4)
            return null;

        foreach (var folder in await folderService.GetFoldersAsync(account.Id).ConfigureAwait(false))
        {
            if (!string.IsNullOrEmpty(folder.ParentRemoteFolderId)
                && folder.RemoteFolderId.Length > folder.ParentRemoteFolderId.Length
                && folder.RemoteFolderId.StartsWith(folder.ParentRemoteFolderId, StringComparison.Ordinal))
                return folder.RemoteFolderId[folder.ParentRemoteFolderId.Length];
        }

        // Unknown until the account has a nested folder. Besides the slash, servers use the dot.
        return '.';
    }

    private static string CleanName(string name, char? separator)
    {
        var characters = name.Select(character => character is '/' or '\\' || character == separator || char.IsControl(character) ? '-' : character).ToArray();
        var cleaned = new string(characters).Trim();

        if (cleaned.Length > MaxNameLength)
            cleaned = cleaned[..(char.IsHighSurrogate(cleaned[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength)].Trim();

        return cleaned.Length == 0 ? "-" : cleaned;
    }
}
