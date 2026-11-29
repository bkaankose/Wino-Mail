namespace Wino.Core.Domain.Enums;

/// <summary>How a reply shows the message it answers. Forwards always use <see cref="HeaderBlock"/>.</summary>
public enum ReplyQuoteStyle
{
    /// <summary>A rule and the original's From, Sent, To and Subject lines above it, as Outlook writes it.</summary>
    HeaderBlock = 0,

    /// <summary>An "On … wrote:" line and the original in a cited blockquote.</summary>
    Quoted = 1
}
