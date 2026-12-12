using UIKit;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core;
using Wino.Presentation.UIKit;
using Wino.Mail.Controls.Core.MailRow;

namespace Wino.Mail.Controls.UIKit.MailList;

/// <summary>
/// One tile on a mail row (the Windows RowTiles): a category (coloured, text) or an intelligence tile (glyph or dot on
/// a subtle fill). Compact rows collapse categories to a dot and intelligence tiles to a round icon.
/// </summary>
public sealed record WinoMailRowTile(string Text, string? Glyph, UIColor? Background, UIColor? Foreground, bool IsIntelligence, bool IsWarning = false, string? Tooltip = null);

/// <summary>
/// Everything a <see cref="WinoMailRowCell"/> shows (UIKit twin of the AppKit <c>WinoMailRowModel</c>, same members).
/// The cell knows nothing about ViewModels; the page maps its mail item into this immutable snapshot.
/// </summary>
public sealed record WinoMailRowModel
{
    public WinoMailRowKind Kind { get; init; }
    public WinoMailRowDensity Density { get; init; } = WinoMailRowDensity.Medium;
    public string Sender { get; init; } = string.Empty;
    public string SenderAddress { get; init; } = string.Empty;
    public string SenderAddressSuffix { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
    public string DateText { get; init; } = string.Empty;
    public string AccessibleDateText { get; init; } = string.Empty;

    /// <summary>The folder of a conversation child that lives outside the viewed folder; empty for every other row.</summary>
    public string ConversationFolderText { get; init; } = string.Empty;
    public bool IsUnread { get; init; }
    public bool IsFlagged { get; init; }
    public bool IsPinned { get; init; }
    public bool IsDraft { get; init; }

    /// <summary>The server holds the message until its send time: the row shows <see cref="ScheduledTagText"/> before the sender.</summary>
    public bool IsServerScheduledSend { get; init; }
    public string ScheduledTagText { get; init; } = "[Scheduled]";
    public bool IsBusy { get; init; }
    public bool HasAttachments { get; init; }

    /// <summary>"Snoozed until …" or "Back from snooze"; empty when the conversation is not snoozed.</summary>
    public string SnoozeText { get; init; } = string.Empty;

    /// <summary>The ignored-conversation text; empty when the conversation is not ignored.</summary>
    public string IgnoredText { get; init; } = string.Empty;

    /// <summary>The user's organization flagged the sender ("{organization} flagged this sender"); empty otherwise.</summary>
    public string SenderWarningText { get; init; } = string.Empty;

    public bool HasSenderWarning => SenderWarningText.Length > 0;
    public IReadOnlyList<WinoMailRowTile> Tiles { get; init; } = Array.Empty<WinoMailRowTile>();
    public int ThreadCount { get; init; }
    public bool IsThreadExpanded { get; init; }
    public UIColor? AccountColor { get; init; }
    public string? AccountNickname { get; init; }
    public AccountNicknamePosition NicknamePosition { get; init; } = AccountNicknamePosition.None;
    public UIImage? Picture { get; init; }
    public bool ShowPicture { get; init; } = true;
    public bool ShowPreview { get; init; } = true;
    public string DraftLabel { get; init; } = "Draft";
    public string AccessibilityText { get; init; } = string.Empty;

    /// <summary>Detailed rows add a tile line under the preview when categories or intelligence tiles exist.</summary>
    public bool HasTileLine => Tiles.Count > 0 && Density != WinoMailRowDensity.Compact;

    public bool ShowNickname => !string.IsNullOrWhiteSpace(AccountNickname) && NicknamePosition != AccountNicknamePosition.None;

    /// <summary>
    /// Row height for a row whose text column is <paramref name="textWidth"/> wide (<see cref="WinoMailRowPhoneMetrics"/>
    /// with UIKit text measurement). Detailed rows add one tile line per wrapped line of tiles.
    /// </summary>
    public static double HeightFor(WinoMailRowDensity density, IReadOnlyList<WinoMailRowTile> tiles, double textWidth)
        => WinoMailRowPhoneMetrics.HeightFor(density, density == WinoMailRowDensity.Compact ? 0 : WinoMailRowMeasure.TileLines(tiles, textWidth), WinoMailRowMeasure.LineHeight);
}

/// <summary>
/// UIKit text measurement for the shared <see cref="WinoMailRowMetrics"/>: label line heights (scaled for the user's
/// text size) and detailed tile widths, measured once and cached per text size.
/// </summary>
public static class WinoMailRowMeasure
{
    private static readonly Dictionary<double, double> LineHeights = new();
    private static readonly Dictionary<(string Text, string Glyph, bool Intelligence), double> TileWidths = new();
    private static string? _contentSize;
    private static WinoChipView? _tilePrototype;

    /// <summary>The row font at a shared metrics point size, scaled with Dynamic Type.</summary>
    public static UIFont Font(double pointSize, UIFontWeight weight = UIFontWeight.Regular) => WinoStyle.Scaled(pointSize, weight);

    /// <summary>Lines the detailed tile row wraps onto in <paramref name="width"/> (same rule as <see cref="WinoFlowView"/>).</summary>
    public static int TileLines(IReadOnlyList<WinoMailRowTile> tiles, double width)
    {
        int count = Math.Min(tiles.Count, WinoMailRowMetrics.MaxTiles);
        var widths = new double[count];
        if (width > 0)
        {
            for (int index = 0; index < count; index++) widths[index] = TileWidth(tiles[index]);
        }
        return WinoMailRowMetrics.TileLines(widths, width);
    }

    /// <summary>Fitting width of a detailed tile, measured once per text and glyph on a prototype chip.</summary>
    public static double TileWidth(WinoMailRowTile tile)
    {
        var key = (tile.Text ?? string.Empty, tile.Glyph ?? string.Empty, tile.IsIntelligence);
        if (TileWidths.TryGetValue(key, out var cached)) return cached;
        if (TileWidths.Count > 512) TileWidths.Clear();
        _tilePrototype = WinoMailRowCell.DetailedTile(tile, _tilePrototype);
        double width = Math.Ceiling(_tilePrototype.FittingSize.Width);
        TileWidths[key] = width;
        return width;
    }

    /// <summary>True when two tile lists lay out the same (same texts and glyphs), whatever their colours.</summary>
    public static bool SameTileLayout(IReadOnlyList<WinoMailRowTile> left, IReadOnlyList<WinoMailRowTile> right)
    {
        if (left.Count != right.Count) return false;
        for (int index = 0; index < left.Count; index++)
            if (left[index].Text != right[index].Text || left[index].Glyph != right[index].Glyph || left[index].IsIntelligence != right[index].IsIntelligence)
                return false;
        return true;
    }

    /// <summary>Height of a one-line label at the given point size (scaled for the current text size).</summary>
    public static double LineHeight(double pointSize)
    {
        ResetOnTextSizeChange();
        if (LineHeights.TryGetValue(pointSize, out var cached)) return cached;
        double height = Math.Ceiling(Font(pointSize).LineHeight);
        LineHeights[pointSize] = height;
        return height;
    }

    /// <summary>The iOS date header is 13pt (iOS refresh, 14 Nov 2026), larger than the desktop's shared 11pt.</summary>
    public const double GroupHeaderFontSize = 13;

    /// <summary>Group header height: 32pt at the default text size, growing with Dynamic Type.</summary>
    public static double GroupRowHeight => Math.Max(32, LineHeight(GroupHeaderFontSize) + 14);

    private static void ResetOnTextSizeChange()
    {
        var current = UITraitCollection.CurrentTraitCollection.PreferredContentSizeCategory.ToString();
        if (current == _contentSize) return;
        _contentSize = current;
        LineHeights.Clear();
        TileWidths.Clear();
    }
}
