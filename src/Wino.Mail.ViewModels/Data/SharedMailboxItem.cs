#nullable enable
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;

namespace Wino.Mail.ViewModels.Data;

/// <summary>One row of the shared mailboxes page. The page reloads the list after every change, so a row never changes.</summary>
public sealed class SharedMailboxItem(SharedMailbox mailbox)
{
    public SharedMailbox Mailbox { get; } = mailbox;

    public string Address => Mailbox.Address ?? string.Empty;

    public string DisplayName => string.IsNullOrWhiteSpace(Mailbox.DisplayName) ? Address : Mailbox.DisplayName;

    public bool HasSeparateName => !string.Equals(DisplayName, Address, System.StringComparison.OrdinalIgnoreCase);

    public string RowAutomationName => HasSeparateName ? $"{DisplayName}, {Address}" : Address;

    public string RenameAutomationName => string.Format(Translator.SharedMailboxes_RenameAutomationName, DisplayName);

    public string RemoveAutomationName => string.Format(Translator.SharedMailboxes_RemoveAutomationName, DisplayName);

    public string RowAutomationId => $"SharedMailboxRow_{Address}";

    public override string ToString() => RowAutomationName;
}
