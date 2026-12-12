using Android.Graphics;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Android.MailList;
using Wino.Mail.Controls.Core;
using Wino.Mail.ViewModels.Collections;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Mail.Controls.Core.MailRow;

namespace Wino.Mail.Android.Views.Mail;

/// <summary>
/// Maps projected mail rows into the ViewModel-free <see cref="WinoMailRowModel"/> drawn by <c>WinoMailRowView</c> (the
/// UIKit and Mac MailRowMapper twin). Text, dates and aggregation come from the shared <see cref="MailRowPresentation"/>;
/// this adds Android colours and the density. Phones and tablets alike follow the density preference; a phone that
/// never chose one starts at Medium.
/// </summary>
public static class MailRowMapper
{
    public static WinoMailRowModel? TryMap(MailListRow row, IPreferencesService preferences, bool showAccountColor, WinoMailRowDensity density)
    {
        if (MailRowPresentation.Describe(row, preferences.MailTimeFormatPreference, preferences.AlwaysShowSenderAddress) is not { } content) return null;
        return new WinoMailRowModel
        {
            Kind = content.Kind,
            Sender = content.Sender,
            SenderAddress = content.SenderAddress,
            SenderAddressSuffix = content.SenderAddressSuffix,
            Subject = content.Subject,
            Preview = content.Preview,
            DateText = content.DateText,
            // In a virtual folder over several folders the account chip names each row's real folder ("Account · Folder"),
            // so the folder is not repeated beside the date.
            ConversationFolderText = MailRowPresentation.Leaves(row).FirstOrDefault() is { VirtualFolderLabel.Length: > 0 }
                ? string.Empty
                : content.ConversationFolderText,
            AccessibleDateText = content.AccessibleDateText,
            IsUnread = content.IsUnread,
            IsFlagged = content.IsFlagged,
            IsPinned = content.IsPinned,
            IsDraft = content.IsDraft,
            IsServerScheduledSend = content.IsServerScheduledSend,
            IsBusy = content.IsBusy,
            HasAttachments = content.HasAttachments,
            IsSnoozed = content.SnoozeText.Length > 0 || MailRowPresentation.Leaves(row).Any(static leaf => leaf.IsSendScheduled),
            IsIgnored = MailRowPresentation.Leaves(row).Any(static leaf => leaf.IsIgnoredThread),
            HasSenderWarning = content.HasSenderWarning,
            Tiles = MailRowPresentation.HasTiles(row) ? Tiles(MailRowPresentation.Leaves(row)) : Array.Empty<WinoMailRowTile>(),
            Density = density,
            ThreadCount = content.ThreadCount,
            IsThreadExpanded = content.IsThreadExpanded,
            AccountColor = showAccountColor ? WinoColors.FromHexString(content.AccountColorHex) : null,
            AccountNickname = content.AccountNickname,
            // The list decides where the account name shows (merged views and virtual folders over several accounts).
            NicknamePosition = MailRowPresentation.Leaves(row).FirstOrDefault()?.AccountNicknamePosition ?? preferences.AccountNicknamePosition,
            ShowPicture = preferences.IsShowSenderPicturesEnabled,
            ShowPreview = preferences.IsShowPreviewEnabled,
            DraftLabel = Translator.Draft,
            ScheduledLabel = MailRowPresentation.ScheduledTagText,
            AccessibilityText = content.AccessibilityText
        };
    }

    private static List<WinoMailRowTile> Tiles(MailItemViewModel[] leaves)
    {
        var tiles = new List<WinoMailRowTile>();
        foreach (var category in leaves.SelectMany(static leaf => leaf.Categories).Where(static category => category is not null).DistinctBy(static category => category.Id))
            tiles.Add(new WinoMailRowTile(category.Name ?? string.Empty, null, WinoColors.FromHexString(category.BackgroundColorHex), WinoColors.FromHexString(category.TextColorHex), false));
        foreach (var tile in leaves.Where(static leaf => leaf.HasRowIntelligenceTiles).SelectMany(static leaf => leaf.RowIntelligenceTiles).DistinctBy(static tile => tile.Text + tile.Glyph))
            tiles.Add(new WinoMailRowTile(tile.Text ?? string.Empty, tile.Glyph, null, null, true, tile.IsWarning, tile.AccessibleText));
        return tiles;
    }

    public static string GroupTitle(object? key) => key is null ? string.Empty : MailRowPresentation.GroupTitle(key);

    /// <summary>Hide at the trailing edge of the Back from snooze header (Windows BackFromSnoozeHideButton).</summary>
    public static string? GroupAction(object? key)
        => key is MailListProjectionGroupKey { IsBackFromSnooze: true } ? Translator.MailListGroup_BackFromSnoozeHide : null;
}
