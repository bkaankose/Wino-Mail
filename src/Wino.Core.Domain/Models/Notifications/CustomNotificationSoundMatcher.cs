#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Notifications;

public static class CustomNotificationSoundMatcher
{
    /// <summary>The first rule, in list order, that the mail meets, or null.</summary>
    public static CustomNotificationSoundRule? Match(IReadOnlyList<CustomNotificationSoundRule> rules, string? fromAddress, string? subject)
    {
        foreach (var rule in rules)
        {
            var value = rule.Value.Trim();

            if (value.Length == 0)
                continue;

            var isMatch = rule.Condition switch
            {
                CustomNotificationSoundCondition.Sender => IsSender(value, fromAddress?.Trim()),
                CustomNotificationSoundCondition.SubjectContains => subject?.Contains(value, StringComparison.OrdinalIgnoreCase) == true,
                _ => false
            };

            if (isMatch)
                return rule;
        }

        return null;
    }

    private static bool IsSender(string value, string? address)
    {
        if (string.IsNullOrEmpty(address))
            return false;

        if (!value.StartsWith('@'))
            return string.Equals(value, address, StringComparison.OrdinalIgnoreCase);

        var domainStart = address.LastIndexOf('@');

        return domainStart >= 0 && address.AsSpan(domainStart).Equals(value, StringComparison.OrdinalIgnoreCase);
    }
}
