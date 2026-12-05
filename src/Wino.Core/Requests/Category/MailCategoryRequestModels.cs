using System.Collections.Generic;

namespace Wino.Core.Requests.Category;

/// <param name="MailboxAddress">The shared mailbox that holds the message; null for a message of the signed-in mailbox.</param>
public sealed record MailCategoryMessageUpdateTarget(string MessageId, IReadOnlyList<string> CategoryNames, string MailboxAddress = null);
