using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Contacts;

public record ContactCreateDestination(
    Guid MailAccountId,
    Guid AddressBookId,
    ContactSourceKind SourceKind,
    string AccountName,
    string AddressBookName,
    bool IsDefault,
    bool IsReadOnly = false)
{
    public string DisplayName => $"{AccountName} · {AddressBookName}";

    // List controls name a data item by ToString; a record would otherwise print all of its members.
    public override string ToString() => DisplayName;
}
