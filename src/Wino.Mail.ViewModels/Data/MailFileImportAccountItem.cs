#nullable enable
using System;
using Wino.Core.Domain.Entities.Shared;

namespace Wino.Mail.ViewModels.Data;

public sealed class MailFileImportAccountItem(MailAccount account)
{
    public MailAccount Account { get; } = account;

    public string DisplayName => string.IsNullOrWhiteSpace(Account.Address) || string.Equals(Account.Name, Account.Address, StringComparison.OrdinalIgnoreCase)
        ? Account.Name
        : $"{Account.Name} ({Account.Address})";

    public override string ToString() => DisplayName;
}
