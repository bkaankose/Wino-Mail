namespace Wino.Core.Domain.Models.MailItem;

/// <summary>The answer of the block sender confirmation.</summary>
/// <param name="IsConfirmed">The user chose Block sender.</param>
/// <param name="MoveExisting">The sender's mail already in the Inbox moves to Deleted as well.</param>
public sealed record BlockSenderConfirmation(bool IsConfirmed, bool MoveExisting);
