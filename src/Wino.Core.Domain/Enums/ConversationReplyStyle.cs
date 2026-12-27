namespace Wino.Core.Domain.Enums;

/// <summary>How the reader shows each earlier message of a conversation when they are folded separately.</summary>
public enum ConversationReplyStyle
{
    /// <summary>A bubble with the sender and the date in one line.</summary>
    OneLine = 0,

    /// <summary>A bubble with the sender's picture, the sender and the date below.</summary>
    PictureAndTwoLines = 1,

    /// <summary>One frame around all earlier messages, with the first words of each one.</summary>
    CompactGroup = 2
}
