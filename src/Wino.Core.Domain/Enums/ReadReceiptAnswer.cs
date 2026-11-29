namespace Wino.Core.Domain.Enums;

/// <summary>How a read-receipt request was answered. Stored per account and Message-ID.</summary>
public enum ReadReceiptAnswer
{
    Sent = 0,
    Declined = 1
}