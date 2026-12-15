#nullable enable
using System;
using Wino.Core.Domain.Extensions;
using Wino.Mail.Controls.Core;

namespace Wino.Mail.ViewModels.Data;

/// <summary>
/// The message a sender picture is shown for, so the picture may be the sender's brand logo (BIMI) for that message.
/// A row that shows someone other than its own message's sender (a thread head naming another party) gets none.
/// </summary>
public static class SenderPictureMessages
{
    public static SenderMessageKey? For(object? item, string? senderAddress = null)
    {
        if (item is not MailItemViewModel { MailCopy: { } mail } || mail.FileId == Guid.Empty)
            return null;

        if (senderAddress is not null &&
            !string.Equals(mail.FromAddress?.Trim(), senderAddress.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var accountId = MailConversationIdentity.AccountId(mail);
        return accountId == Guid.Empty ? null : new SenderMessageKey(accountId, mail.FileId);
    }

    public static SenderMessageKey? For(Guid? accountId, Guid? fileId)
        => accountId is { } account && account != Guid.Empty && fileId is { } file && file != Guid.Empty ? new SenderMessageKey(account, file) : null;
}
