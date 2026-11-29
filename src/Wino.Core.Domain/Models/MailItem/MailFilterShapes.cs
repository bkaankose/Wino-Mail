#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.MailItem;

/// <summary>
/// Filters with a fixed meaning that Wino recognizes by their shape, not by their editable name. A blocked sender is a
/// Wino-created filter with one "From address equals" condition and one action that moves the mail to Deleted.
/// </summary>
public static class MailFilterShapes
{
    public static MailFilter CreateSenderBlock(Guid accountId, string address, string inboxRemoteFolderId, string deletedRemoteFolderId, int sequence)
    {
        var now = DateTime.UtcNow;

        return new MailFilter
        {
            Id = Guid.NewGuid(),
            MailAccountId = accountId,
            ManagementType = MailFilterManagementType.WinoLocal,
            Name = string.Format(Translator.BlockSender_FilterName, address),
            SourceRemoteFolderId = inboxRemoteFolderId,
            MatchMode = MailFilterMatchMode.All,
            IsEnabled = true,
            Sequence = sequence,
            StopProcessing = true,
            IsWinoCreated = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Conditions =
            [
                new MailFilterCondition
                {
                    Id = Guid.NewGuid(),
                    Field = MailFilterConditionField.FromAddress,
                    Operator = MailFilterConditionOperator.Equals,
                    Value = address
                }
            ],
            Actions =
            [
                new MailFilterAction
                {
                    Id = Guid.NewGuid(),
                    Type = MailFilterActionType.SoftDelete,
                    TargetRemoteFolderId = deletedRemoteFolderId
                }
            ]
        };
    }

    /// <summary>True when <paramref name="filter"/> blocks one sender; <paramref name="address"/> is that sender.</summary>
    public static bool TryGetBlockedAddress(MailFilter? filter, out string address)
    {
        address = string.Empty;

        if (filter is not { IsWinoCreated: true } || filter.Conditions?.Count != 1 || filter.Actions?.Count != 1)
            return false;

        var condition = filter.Conditions[0];
        if (condition.Field != MailFilterConditionField.FromAddress
            || condition.Operator != MailFilterConditionOperator.Equals
            || string.IsNullOrWhiteSpace(condition.Value)
            || filter.Actions[0].Type != MailFilterActionType.SoftDelete)
        {
            return false;
        }

        address = condition.Value.Trim();
        return true;
    }

    public static string NormalizeAddress(string? address) => address?.Trim().ToLowerInvariant() ?? string.Empty;

    public static IEnumerable<string> BlockedAddresses(IEnumerable<MailFilter> filters)
        => filters
            .Where(filter => filter.IsEnabled)
            .Select(filter => TryGetBlockedAddress(filter, out var address) ? NormalizeAddress(address) : string.Empty)
            .Where(address => address.Length > 0);
}
