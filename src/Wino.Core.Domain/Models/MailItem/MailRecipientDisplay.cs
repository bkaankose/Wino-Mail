#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.MailItem;

/// <summary>The To recipients of a mail as one short line for the mail list: names where known, addresses otherwise.</summary>
public static class MailRecipientDisplay
{
    private const int MaxLength = 200;

    public static string? Format(IEnumerable<(string? Name, string? Address)>? recipients)
    {
        if (recipients is null)
            return null;

        var parts = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var length = 0;
        foreach (var (name, address) in recipients)
        {
            var text = !string.IsNullOrWhiteSpace(name) ? name.Trim().Trim('"', '\'').Trim() : address?.Trim();
            if (string.IsNullOrWhiteSpace(text) || !seen.Add(text))
                continue;

            parts.Add(text);
            length += text.Length + 2;
            if (length >= MaxLength)
                break;
        }

        if (parts.Count == 0)
            return null;

        var joined = string.Join(", ", parts);
        return joined.Length <= MaxLength ? joined : joined[..MaxLength];
    }

    /// <summary>Sent and draft mail show who it went to instead of the user's own name.</summary>
    public static bool ShowsRecipients(MailCopy mail)
        => mail?.AssignedFolder?.RoleInMailbox is SpecialFolderType.Sent or SpecialFolderType.Draft;
}
