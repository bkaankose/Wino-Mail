using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.MailList;
using Wino.Mail.Controls.Core;
using Wino.Mail.ViewModels.Collections;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Core.Domain;
using Wino.Mail.Controls.Core.MailRow;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// Maps projected mail rows into the ViewModel-free row snapshot drawn by <see cref="WinoMailRowView"/>.
/// Text, dates and aggregation come from the shared <see cref="MailRowPresentation"/>; this adds AppKit colours.
/// </summary>
internal static class MailRowMapper
{
    public static WinoMailRowDensity Density(IPreferencesService preferences) => MailRowPresentation.Density(preferences.MailItemDisplayMode);

    public static bool IsSingleLine(IPreferencesService preferences) => preferences.MailItemDisplayMode == MailListDisplayMode.SingleLine;

    /// <summary>True when a detailed row needs the extra tile line (categories or intelligence tiles).</summary>
    public static bool HasTiles(MailListRow row) => MailRowPresentation.HasTiles(row);

    /// <summary>The row's category and intelligence tiles, as the row shows them (thread heads merge their leaves).</summary>
    public static IReadOnlyList<WinoMailRowTile> Tiles(MailListRow row)
        => HasTiles(row) ? Tiles(MailRowPresentation.Leaves(row)) : Array.Empty<WinoMailRowTile>();

    private static List<WinoMailRowTile> Tiles(MailItemViewModel[] leaves)
    {
        var tiles = new List<WinoMailRowTile>();
        foreach (var category in leaves.SelectMany(static leaf => leaf.Categories).Where(static category => category is not null).DistinctBy(static category => category.Id))
        {
            var background = WinoStyle.FromHexString(category.BackgroundColorHex);
            tiles.Add(new WinoMailRowTile(category.Name ?? string.Empty, null, background, WinoStyle.FromHexString(category.TextColorHex), false));
        }
        foreach (var tile in leaves.Where(static leaf => leaf.HasRowIntelligenceTiles).SelectMany(static leaf => leaf.RowIntelligenceTiles).DistinctBy(static tile => tile.Text + tile.Glyph))
            tiles.Add(new WinoMailRowTile(tile.Text ?? string.Empty, tile.Glyph, null, null, true, tile.IsWarning, tile.AccessibleText));
        return tiles;
    }

    /// <param name="showFolderLabel">True in a virtual folder over several folders: every row names its real folder.</param>
    /// <param name="singleLineOverride">Debug: forces Single Line Mode on or off whatever the setting says.</param>
    public static WinoMailRowModel Map(MailListRow row, IPreferencesService preferences, bool showAccountColor, WinoMailRowDensity? densityOverride = null, bool showFolderLabel = false, bool? singleLineOverride = null)
    {
        var lead = MailRowPresentation.Leaves(row).FirstOrDefault();
        var content = MailRowPresentation.Describe(row, preferences.MailTimeFormatPreference, preferences.AlwaysShowSenderAddress)
            ?? throw new InvalidOperationException("A mail list row must stand for a mail item.");

        return new WinoMailRowModel
        {
            Kind = content.Kind,
            Sender = content.Sender,
            SenderAddress = content.SenderAddress,
            SenderAddressSuffix = content.SenderAddressSuffix,
            Subject = content.Subject,
            Preview = content.Preview,
            IsSearchReason = content.IsSearchReason,
            DateText = content.DateText,
            // In a virtual folder over several folders the account chip names each row's real folder ("Account · Folder"),
            // so the folder is not repeated beside the date.
            ConversationFolderText = lead is { VirtualFolderLabel.Length: > 0 }
                ? string.Empty
                : showFolderLabel && content.ConversationFolderText.Length == 0 && row.Kind != MailListRowKind.ThreadHead
                    ? lead?.OutsideViewedFolderName ?? string.Empty
                    : content.ConversationFolderText,
            AccessibleDateText = content.AccessibleDateText,
            IsUnread = content.IsUnread,
            IsFlagged = content.IsFlagged,
            IsPinned = content.IsPinned,
            IsDraft = content.IsDraft,
            IsServerScheduledSend = content.IsServerScheduledSend,
            ScheduledLabel = MailRowPresentation.ScheduledTagText,
            TakesNoActions = MailRowPresentation.Leaves(row) is { Length: > 0 } leaves && leaves.All(static leaf => leaf.TakesNoActions),
            IsBusy = content.IsBusy,
            HasAttachments = content.HasAttachments,
            SnoozeText = content.SnoozeText.Length > 0
                ? content.SnoozeText
                : MailRowPresentation.Leaves(row).FirstOrDefault(static leaf => leaf.IsSendScheduled)?.ScheduledSendIndicatorText ?? string.Empty,
            IgnoredText = MailRowPresentation.Leaves(row).Any(static leaf => leaf.IsIgnoredThread) ? Translator.MailIgnore_RowTooltip : string.Empty,
            Tiles = Tiles(MailRowPresentation.Leaves(row)),
            Density = densityOverride ?? Density(preferences),
            IsSingleLine = singleLineOverride ?? (densityOverride is null && IsSingleLine(preferences)),
            ThreadCount = content.ThreadCount,
            IsThreadExpanded = content.IsThreadExpanded,
            AccountColor = showAccountColor ? WinoStyle.FromHexString(content.AccountColorHex) : null,
            AccountNickname = content.AccountNickname,
            // The list decides per view (a virtual folder over several accounts always names the account).
            NicknamePosition = showAccountColor && lead is not null ? lead.AccountNicknamePosition : preferences.AccountNicknamePosition,
            ShowPicture = preferences.IsShowSenderPicturesEnabled,
            ShowPreview = preferences.IsShowPreviewEnabled || content.IsSearchReason,
            DraftLabel = Translator.Draft,
            AccessibilityText = content.AccessibilityText
        };
    }

    /// <summary>Shared list date (<see cref="MailRowPresentation.FormatListDate"/>).</summary>
    public static string FormatListDate(DateTime value, TimeFormatPreference timeFormat = TimeFormatPreference.UseLanguageCulture)
        => MailRowPresentation.FormatListDate(value, timeFormat);

    /// <summary>Shared reader date (<see cref="MailRowPresentation.FormatReaderDate"/>).</summary>
    public static string FormatReaderDate(DateTime value, TimeFormatPreference timeFormat = TimeFormatPreference.UseLanguageCulture)
        => MailRowPresentation.FormatReaderDate(value, timeFormat);

    public static string GroupTitle(object key) => MailRowPresentation.GroupTitle(key);
}
