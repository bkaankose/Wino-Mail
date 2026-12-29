using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.MailRow;

namespace Wino.Mail.Controls.Linux.MailList;

/// <summary>Everything a <see cref="WinoMailRow"/> shows. The row knows no ViewModel; the page maps its mail item into this snapshot.</summary>
public sealed record WinoMailRowModel
{
    public WinoMailRowKind Kind { get; init; }
    public WinoMailRowDensity Density { get; init; } = WinoMailRowDensity.Medium;

    /// <summary>Single Line Mode: sender, subject, preview and date on one line, with <see cref="Density"/> Compact.</summary>
    public bool SingleLine { get; init; }
    public string Sender { get; init; } = string.Empty;
    public string SenderAddress { get; init; } = string.Empty;
    public string SenderAddressSuffix { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;

    /// <summary>The text colour when <see cref="Preview"/> is the reason a Smart Search answer names this mail; null for a normal preview.</summary>
    public string? ReasonColorHex { get; init; }
    public string DateText { get; init; } = string.Empty;

    /// <summary>The folder of a conversation child that lives outside the viewed folder (Sent, Archive...); empty otherwise.</summary>
    public string ConversationFolderText { get; init; } = string.Empty;
    public bool IsUnread { get; init; }
    public bool IsFlagged { get; init; }
    public bool IsPinned { get; init; }
    public bool IsDraft { get; init; }

    /// <summary>The server holds the message until its send time: the row shows <see cref="ScheduledLabel"/> and offers no actions.</summary>
    public bool IsServerScheduledSend { get; init; }
    public string ScheduledLabel { get; init; } = string.Empty;

    /// <summary>True when the row offers no hover or swipe actions (every message in it is held by the server until its send time).</summary>
    public bool TakesNoActions { get; init; }
    public bool IsBusy { get; init; }
    public bool HasAttachments { get; init; }
    public int ThreadCount { get; init; }
    public bool IsThreadExpanded { get; init; }

    /// <summary>"Snoozed until …" or "Back from snooze"; empty hides the clock.</summary>
    public string SnoozeText { get; init; } = string.Empty;

    /// <summary>The conversation is ignored: its replies are archived and marked as read.</summary>
    public bool IsIgnored { get; init; }

    /// <summary>Null outside a merged view.</summary>
    public string? AccountColorHex { get; init; }
    public string? AccountNickname { get; init; }
    /// <summary>The chip reads "Account · Folder" (a virtual folder over several folders): it keeps the folder end visible.</summary>
    public bool NicknameNamesFolder { get; init; }
    public AccountNicknamePosition NicknamePosition { get; init; } = AccountNicknamePosition.None;
    public Gdk.Texture? Picture { get; init; }
    public bool ShowPicture { get; init; } = true;
    public bool ShowPreview { get; init; } = true;
    public string AccessibilityText { get; init; } = string.Empty;

    /// <summary>Categories first, then intelligence tiles; the row shows at most <c>WinoMailRowMetrics.MaxTiles</c>.</summary>
    public WinoMailRowTile[] Tiles { get; init; } = [];

    public bool ShowNickname => !string.IsNullOrWhiteSpace(AccountNickname) && NicknamePosition != AccountNicknamePosition.None;
    public bool ShowChevron => Kind == WinoMailRowKind.ThreadHead && ThreadCount > 1;
}

/// <summary>One tile of a mail row: a category (colours, text) or an intelligence indicator (glyph, text).</summary>
public sealed record WinoMailRowTile(string Text, string? Glyph, string? BackgroundHex, string? ForegroundHex,
    bool IsIntelligence, bool IsWarning = false, string? Tooltip = null);
