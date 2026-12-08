using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Snoozed conversations leave the folder lists until their time and come back in the Back from snooze group. The
/// query hides them; this part keeps a loaded list in step with snooze changes and runs the Snoozed view.
/// </summary>
public partial class MailListPageViewModel
{
    private readonly IMailSnoozeService _snoozeService;
    private readonly IIgnoredThreadService _ignoredThreads;
    private readonly ISenderBlockService _senderBlocks;

    public async void Receive(IgnoredThreadChanged message)
    {
        try
        {
            await ExecuteUIThread(() =>
            {
                foreach (var item in ((IEnumerable<MailItemViewModel>)MailCollection.Items).ToList())
                {
                    if (item.MailCopy is { } mail
                        && string.Equals(mail.ThreadId, message.ThreadId, StringComparison.Ordinal)
                        && MailConversationIdentity.AccountId(mail) == message.AccountId)
                    {
                        item.IsIgnoredThread = message.IsIgnored;
                    }
                }
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not show an ignored conversation change in the mail list.");
        }
    }

    public bool IsSnoozedView => ActiveFolder is ISnoozedMenuItem;

    public string EmptyFolderText => IsSnoozedView
        ? Translator.MailSnooze_EmptyTitle
        : IsVirtualFolderView ? Translator.VirtualFolderList_EmptyTitle : Translator.NoMessageEmptyFolder;

    public bool IsSnoozedEmptyDescriptionVisible => IsSnoozedView && IsFolderEmpty;

    private void ApplySnoozeState(MailItemViewModel item)
    {
        if (_snoozeService == null || item?.MailCopy == null) return;

        item.ApplySnooze(_snoozeService.Find(item.MailCopy), DateTime.UtcNow);
    }

    /// <summary>A live-added mail joins the Snoozed view only when snoozed, and any other folder only when not hidden.</summary>
    private bool MatchesSnoozeView(MailCopy mail)
    {
        if (_snoozeService == null || mail == null) return true;

        var snooze = _snoozeService.Find(mail);
        if (IsSnoozedView) return snooze != null;

        return snooze == null || IsInSearchMode || snooze.IsDue(DateTime.UtcNow);
    }

    /// <summary>Hide on the Back from snooze header: the conversations return to their date position.</summary>
    [RelayCommand]
    private async Task HideBackFromSnoozeAsync()
    {
        var folder = ActiveFolder;
        if (_snoozeService == null || folder == null) return;

        var accountIds = folder.HandlingFolders.Select(handlingFolder => handlingFolder.MailAccountId).Distinct().ToList();

        try
        {
            await _snoozeService.ClearDueAsync(accountIds);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not hide the Back from snooze group.");
        }
    }

    private void ClearBackFromSnoozeOnOpen(MailItemViewModel item)
    {
        if (_snoozeService == null || item?.IsBackFromSnooze != true) return;

        _ = ClearBackFromSnoozeAsync(item.MailCopy);
    }

    private async Task ClearBackFromSnoozeAsync(MailCopy mail)
    {
        try
        {
            await _snoozeService.UnsnoozeAsync(new[] { mail }, MailSnoozeChangeReason.Cleared).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not clear the Back from snooze state of an opened mail.");
        }
    }

    /// <summary>
    /// A follow-up brought a sent mail into a folder it is not in; once the follow-up ends, a conversation with no mail of
    /// its own in the folder leaves the list.
    /// </summary>
    private async Task RemoveFollowUpSentRowsAsync(IBaseFolderMenuItem folder, List<MailCopy> matched)
    {
        if (matched.Count == 0) return;

        var folderIds = folder.HandlingFolders.Select(handlingFolder => handlingFolder.Id).ToHashSet();
        var foreign = matched
            .Where(mail => !folderIds.Contains(mail.FolderId))
            .Where(mail => !matched.Any(other => folderIds.Contains(other.FolderId)
                && MailConversationIdentity.AccountId(other) == MailConversationIdentity.AccountId(mail)
                && !string.IsNullOrWhiteSpace(mail.ThreadId)
                && string.Equals(other.ThreadId, mail.ThreadId, StringComparison.Ordinal)))
            .ToList();

        if (foreign.Count > 0)
            await MailCollection.RemoveRangeAsync(foreign);
    }

    public async void Receive(MailSnoozeChanged message)
    {
        try
        {
            await ApplySnoozeChangeAsync(message);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not apply a snooze change to the mail list.");
        }
    }

    private async Task ApplySnoozeChangeAsync(MailSnoozeChanged message)
    {
        var folder = ActiveFolder;
        if (folder == null || message.Rows.Count == 0) return;

        var listedAccounts = folder.HandlingFolders.Select(handlingFolder => handlingFolder.MailAccountId).ToHashSet();
        if (!message.AccountIds.Any(listedAccounts.Contains)) return;

        var isRemoval = message.Reason is MailSnoozeChangeReason.Unsnoozed
            or MailSnoozeChangeReason.Cleared
            or MailSnoozeChangeReason.Ended
            or MailSnoozeChangeReason.Dropped;
        var now = DateTime.UtcNow;
        var matched = new List<MailCopy>();

        await ExecuteUIThread(() =>
        {
            foreach (var item in ((IEnumerable<MailItemViewModel>)MailCollection.Items).ToList())
            {
                var mail = item.MailCopy;
                if (mail == null) continue;

                var accountId = MailConversationIdentity.AccountId(mail);
                var row = message.Rows.FirstOrDefault(snooze => snooze.Matches(accountId, mail));
                if (row == null) continue;

                matched.Add(mail);
                item.ApplySnooze(isRemoval ? null : row, now);
            }
        });

        var isSnoozedView = IsSnoozedView;
        var isSearch = IsInSearchMode;

        switch (message.Reason)
        {
            case MailSnoozeChangeReason.Snoozed when isSnoozedView:
                await InitializeFolderAsync();
                break;
            case MailSnoozeChangeReason.Snoozed when !isSearch:
                if (matched.Count > 0)
                    await MailCollection.RemoveRangeAsync(matched);
                break;
            case MailSnoozeChangeReason.Unsnoozed or MailSnoozeChangeReason.Ended or MailSnoozeChangeReason.Cleared or MailSnoozeChangeReason.Dropped when isSnoozedView:
                if (matched.Count > 0)
                    await MailCollection.RemoveRangeAsync(matched);
                break;
            case MailSnoozeChangeReason.Unsnoozed or MailSnoozeChangeReason.Ended or MailSnoozeChangeReason.Woke when !isSnoozedView && !isSearch:
                // The conversations were left out of the query; only a reload brings them back.
                await InitializeFolderAsync();
                break;
        }

        // Unsnoozed and Ended reload the folder above, and the reloaded list no longer carries the sent mail.
        if (message.Reason is MailSnoozeChangeReason.Cleared or MailSnoozeChangeReason.Dropped && !isSnoozedView && !isSearch
            && message.Rows.Any(static row => row.Kind == MailSnoozeKind.FollowUp))
            await RemoveFollowUpSentRowsAsync(folder, matched);

        await ExecuteUIThread(NotifyItemFoundState);
    }
}
