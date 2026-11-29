using System;
using SQLite;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Entities.Mail;

/// <summary>
/// The answer to a message's read-receipt request. Keyed by account and Message-ID, not by mail copy: one message can
/// have several copies (labels, moves, a new synchronization) and gets at most one receipt.
/// </summary>
public class ReadReceiptResponse
{
    [PrimaryKey]
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    /// <summary>Normalized with <c>MailHeaderExtensions.NormalizeMessageId</c>.</summary>
    public string MessageId { get; set; } = string.Empty;

    public ReadReceiptAnswer Answer { get; set; }

    public DateTime AnsweredAtUtc { get; set; }

    public static ReadReceiptResponse Create(Guid accountId, string messageId, ReadReceiptAnswer answer) => new()
    {
        Id = Guid.NewGuid(),
        AccountId = accountId,
        MessageId = messageId,
        Answer = answer,
        AnsweredAtUtc = DateTime.UtcNow
    };
}