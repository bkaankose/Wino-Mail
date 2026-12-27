#nullable enable
using System;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Models.Reader;

namespace Wino.Core.Domain.Models.MailItem;

/// <summary>The newest stored mail of a mailing list, as a scan found it.</summary>
/// <param name="RecipientAddress">The account's own address the mail was sent to; null when the mail names none.</param>
public sealed record MailingListScanItem(Guid AccountId, MailCopy Mail, UnsubscribeInfo Info, string? RecipientAddress);
