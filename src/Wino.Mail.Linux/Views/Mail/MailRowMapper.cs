using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Core;
using Wino.Mail.Controls.Core.MailRow;
using Wino.Mail.Controls.Linux.MailList;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.Collections;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>Maps a projected mail row into the snapshot <see cref="WinoMailRow"/> draws (the macOS mapper).</summary>
internal static class MailRowMapper
{
    public static WinoMailRowDensity Density(IPreferencesService preferences) => MailRowPresentation.Density(preferences.MailItemDisplayMode);

    /// <summary>Null when the row does not stand for a mail item. An unknown sender picture starts a lookup that raises <see cref="LinuxSenderPictureProvider.PictureChanged"/>.</summary>
    public static WinoMailRowModel? Map(MailListRow row, IPreferencesService preferences, bool showAccountColor, LinuxSenderPictureProvider? pictures, WinoMailRowDensity? densityOverride = null)
    {
        if (MailRowPresentation.Describe(row, preferences.MailTimeFormatPreference, preferences.AlwaysShowSenderAddress) is not { } content) return null;
        var leaves = MailRowPresentation.Leaves(row);
        return new WinoMailRowModel
        {
            Kind = content.Kind,
            // Compact rows have no text line; the reason of a Smart Search result needs one.
            Density = densityOverride ?? (content.IsSearchReason && preferences.MailItemDisplayMode == MailListDisplayMode.Compact ? WinoMailRowDensity.Medium : Density(preferences)),
            SingleLine = densityOverride is null && preferences.MailItemDisplayMode == MailListDisplayMode.SingleLine,
            Sender = content.Sender,
            SenderAddress = content.SenderAddress,
            SenderAddressSuffix = content.SenderAddressSuffix,
            Subject = content.Subject,
            Preview = content.Preview,
            ReasonColorHex = content.IsSearchReason ? WinoStyle.SmartColorHex : null,
            DateText = content.DateText,
            // In a virtual folder over several folders the account chip names each row's real folder ("Account · Folder"),
            // so the folder is not repeated beside the date. Without a chip (one account) the folder stays beside the date.
            ConversationFolderText = leaves.Length > 0 && leaves[0] is { VirtualFolderLabel.Length: > 0, AccountNicknamePosition: not AccountNicknamePosition.None }
                ? string.Empty
                : content.ConversationFolderText.Length > 0 ? content.ConversationFolderText
                    : row.SourceItem is MailItemViewModel { OutsideViewedFolderName.Length: > 0 } outside ? outside.OutsideViewedFolderName : string.Empty,
            IsUnread = content.IsUnread,
            IsFlagged = content.IsFlagged,
            IsPinned = content.IsPinned,
            IsDraft = content.IsDraft,
            IsServerScheduledSend = content.IsServerScheduledSend,
            ScheduledLabel = MailRowPresentation.ScheduledTagText,
            TakesNoActions = leaves.Length > 0 && leaves.All(static leaf => leaf.TakesNoActions),
            IsBusy = content.IsBusy,
            HasAttachments = content.HasAttachments,
            ThreadCount = content.ThreadCount,
            IsThreadExpanded = content.IsThreadExpanded,
            SnoozeText = content.SnoozeText.Length > 0
                ? content.SnoozeText
                : leaves.FirstOrDefault(static leaf => leaf.IsSendScheduled)?.ScheduledSendIndicatorText ?? string.Empty,
            IsIgnored = leaves.Any(static leaf => leaf.IsIgnoredThread),
            AccountColorHex = showAccountColor ? content.AccountColorHex : null,
            AccountNickname = content.AccountNickname,
            NicknameNamesFolder = leaves.Length > 0 && leaves[0].VirtualFolderLabel.Length > 0,
            // The ViewModel decides per view: the merged inbox follows the preference, a virtual folder over several accounts
            // shows the chip even when the preference is off, a single folder never.
            NicknamePosition = leaves.Length > 0 ? leaves[0].AccountNicknamePosition : AccountNicknamePosition.None,
            Picture = preferences.IsShowSenderPicturesEnabled ? pictures?.Get(content.SenderAddress, SenderPictureMessages.For(row.SourceItem, content.SenderAddress)) : null,
            ShowPicture = preferences.IsShowSenderPicturesEnabled,
            ShowPreview = preferences.IsShowPreviewEnabled,
            AccessibilityText = content.AccessibilityText,
            Tiles = Tiles(row)
        };
    }

    /// <summary>Categories of the row's leaves (distinct by id), then their intelligence tiles (distinct by text and glyph).</summary>
    public static WinoMailRowTile[] Tiles(MailListRow row)
    {
        if (!MailRowPresentation.HasTiles(row)) return [];
        var leaves = MailRowPresentation.Leaves(row);
        var tiles = new List<WinoMailRowTile>();
        var categories = new HashSet<Guid>();
        foreach (var leaf in leaves)
        {
            foreach (var category in leaf.Categories)
            {
                if (category is null || !categories.Add(category.Id)) continue;
                tiles.Add(new WinoMailRowTile(category.Name ?? string.Empty, null, category.BackgroundColorHex, category.TextColorHex, false));
            }
        }
        var intelligence = new HashSet<string>(StringComparer.Ordinal);
        foreach (var leaf in leaves)
        {
            if (!leaf.HasRowIntelligenceTiles) continue;
            foreach (var tile in leaf.RowIntelligenceTiles)
            {
                if (!intelligence.Add(tile.Text + tile.Glyph)) continue;
                tiles.Add(new WinoMailRowTile(tile.Text ?? string.Empty, tile.Glyph, null, null, true, tile.IsWarning,
                    string.IsNullOrEmpty(tile.AccessibleText) ? null : tile.AccessibleText));
            }
        }
        return [.. tiles];
    }
}
