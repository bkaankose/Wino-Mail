#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace Wino.Core.Domain.Extensions;

/// <summary>
/// The value of <see cref="Entities.Mail.MailCopy.Recipients"/>: the lower-case To and Cc addresses, each wrapped
/// in ';' (";a@x.com;b@y.com;"), so a whole address is matched with LIKE '%;address;%'.
/// </summary>
public static class MailRecipientsText
{
    public const char Delimiter = ';';

    public static string? Build(IEnumerable<string?>? addresses)
    {
        if (addresses is null)
            return null;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var builder = new StringBuilder();

        foreach (var address in addresses)
        {
            var normalized = Normalize(address);
            if (normalized.Length == 0 || !seen.Add(normalized))
                continue;

            if (builder.Length == 0)
                builder.Append(Delimiter);

            builder.Append(normalized).Append(Delimiter);
        }

        return builder.Length == 0 ? null : builder.ToString();
    }

    public static string Normalize(string? address)
        => string.IsNullOrWhiteSpace(address)
            ? string.Empty
            : address.Trim().Replace(Delimiter.ToString(), string.Empty, StringComparison.Ordinal).ToLowerInvariant();

    public static IEnumerable<string> Split(string? recipients)
        => string.IsNullOrEmpty(recipients)
            ? Array.Empty<string>()
            : recipients.Split(Delimiter, StringSplitOptions.RemoveEmptyEntries);
}
