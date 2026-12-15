#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Connectivity;

public enum DnsRecordType
{
    A,
    AAAA,
    CNAME,
    MX,
    SRV,
    TXT
}

/// <summary>An MX record; a lower <see cref="Preference"/> is tried first.</summary>
public sealed record DnsMxRecord(ushort Preference, string Host);

/// <summary>An SRV record (RFC 2782): lower <see cref="Priority"/> wins, then higher <see cref="Weight"/>.</summary>
public sealed record DnsSrvRecord(ushort Priority, ushort Weight, int Port, string Target);

/// <summary>
/// The records of one query. <see cref="Answered"/> is false when the resolver could not be reached or failed, so an
/// empty <see cref="Values"/> says nothing about the name; true with no values means the name has no such record.
/// </summary>
public sealed record DnsAnswer(bool Answered, IReadOnlyList<string> Values)
{
    public static DnsAnswer Unanswered { get; } = new(false, Array.Empty<string>());

    public static DnsAnswer Empty { get; } = new(true, Array.Empty<string>());
}
