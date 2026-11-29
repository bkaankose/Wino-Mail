namespace Wino.Core.Domain.Enums;

/// <summary>What Wino does when a message asks for a read receipt (RFC 8098).</summary>
public enum ReadReceiptResponseMode
{
    Ask = 0,
    AlwaysSend = 1,
    NeverSend = 2
}