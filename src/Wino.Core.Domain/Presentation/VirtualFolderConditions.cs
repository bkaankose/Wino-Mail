#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Models.Folders;

namespace Wino.Core.Domain.Presentation;

/// <summary>
/// The rules of virtual folder conditions in memory and the texts that describe a virtual folder. The mail service
/// builds the same rules in SQL; both must agree.
/// </summary>
public static class VirtualFolderConditions
{
    public const string Today = nameof(Today);
    public const string Last7Days = nameof(Last7Days);
    public const string Last30Days = nameof(Last30Days);
    public const string Last90Days = nameof(Last90Days);
    public const string ThisYear = nameof(ThisYear);

    public static IReadOnlyList<string> ReceivedPeriods { get; } = (string[])[Today, Last7Days, Last30Days, Last90Days, ThisYear];

    /// <summary>The fields offered by the virtual folder editor, in its order.</summary>
    public static IReadOnlyList<MailFilterConditionField> EditorFields { get; } = (MailFilterConditionField[])
    [
        MailFilterConditionField.FromAddress,
        MailFilterConditionField.FromName,
        MailFilterConditionField.Recipient,
        MailFilterConditionField.Subject,
        MailFilterConditionField.PreviewText,
        MailFilterConditionField.IsUnread,
        MailFilterConditionField.IsFlagged,
        MailFilterConditionField.HasAttachments,
        MailFilterConditionField.Importance,
        MailFilterConditionField.Received
    ];

    public static bool IsBooleanField(MailFilterConditionField? field)
        => field is MailFilterConditionField.HasAttachments or MailFilterConditionField.IsUnread or MailFilterConditionField.IsFlagged;

    /// <summary>Fields whose value is picked from a list; they only compare with Equals and NotEquals.</summary>
    public static bool IsChoiceField(MailFilterConditionField? field)
        => IsBooleanField(field) || field is MailFilterConditionField.Importance or MailFilterConditionField.Received;

    public static bool IsTextField(MailFilterConditionField? field) => field != null && !IsChoiceField(field);

    public static bool Matches(VirtualFolderQuery? query, MailCopy mail, DateTime nowLocal)
    {
        if (query == null || query.Conditions == null || query.Conditions.Count == 0)
            return true;

        var results = query.Conditions
            .OrderBy(condition => condition.Order)
            .Select(condition => Matches(condition, mail, nowLocal));

        return query.MatchMode == MailFilterMatchMode.Any ? results.Any(result => result) : results.All(result => result);
    }

    public static bool Matches(VirtualFolderCondition condition, MailCopy mail, DateTime nowLocal)
    {
        var negate = condition.Operator == MailFilterConditionOperator.NotEquals;

        switch (condition.Field)
        {
            case MailFilterConditionField.HasAttachments:
                return (mail.HasAttachments == ParseBoolean(condition.Value)) != negate;
            case MailFilterConditionField.IsUnread:
                return (!mail.IsRead == ParseBoolean(condition.Value)) != negate;
            case MailFilterConditionField.IsFlagged:
                return (mail.IsFlagged == ParseBoolean(condition.Value)) != negate;
            case MailFilterConditionField.Importance:
                return (mail.Importance == ParseImportance(condition.Value)) != negate;
            case MailFilterConditionField.Received:
                return (mail.CreationDate >= GetReceivedCutoffUtc(condition.Value, nowLocal)) != negate;
            case MailFilterConditionField.Recipient:
                return MatchesRecipients(condition, mail.Recipients);
        }

        var actual = condition.Field switch
        {
            MailFilterConditionField.FromAddress => mail.FromAddress,
            MailFilterConditionField.FromName => mail.FromName,
            MailFilterConditionField.Subject => mail.Subject,
            MailFilterConditionField.PreviewText => mail.PreviewText,
            _ => null
        } ?? string.Empty;
        var expected = condition.Value ?? string.Empty;

        return condition.Operator switch
        {
            MailFilterConditionOperator.Equals => string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
            MailFilterConditionOperator.NotEquals => !string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase),
            MailFilterConditionOperator.Contains => actual.Contains(expected, StringComparison.OrdinalIgnoreCase),
            MailFilterConditionOperator.NotContains => !actual.Contains(expected, StringComparison.OrdinalIgnoreCase),
            MailFilterConditionOperator.StartsWith => actual.StartsWith(expected, StringComparison.OrdinalIgnoreCase),
            MailFilterConditionOperator.EndsWith => actual.EndsWith(expected, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    /// <summary>Equals and NotEquals compare whole addresses; the other operators look at each address.</summary>
    private static bool MatchesRecipients(VirtualFolderCondition condition, string? recipients)
    {
        var expected = MailRecipientsText.Normalize(condition.Value);
        var addresses = MailRecipientsText.Split(recipients).ToList();

        return condition.Operator switch
        {
            MailFilterConditionOperator.Equals => addresses.Contains(expected, StringComparer.OrdinalIgnoreCase),
            MailFilterConditionOperator.NotEquals => !addresses.Contains(expected, StringComparer.OrdinalIgnoreCase),
            MailFilterConditionOperator.Contains => addresses.Any(address => address.Contains(expected, StringComparison.OrdinalIgnoreCase)),
            MailFilterConditionOperator.NotContains => !addresses.Any(address => address.Contains(expected, StringComparison.OrdinalIgnoreCase)),
            MailFilterConditionOperator.StartsWith => addresses.Any(address => address.StartsWith(expected, StringComparison.OrdinalIgnoreCase)),
            MailFilterConditionOperator.EndsWith => addresses.Any(address => address.EndsWith(expected, StringComparison.OrdinalIgnoreCase)),
            _ => false
        };
    }

    public static bool ParseBoolean(string? value) => bool.TryParse(value, out var parsed) && parsed;

    public static MailImportance ParseImportance(string? value)
        => Enum.TryParse<MailImportance>(value, true, out var importance) ? importance : MailImportance.Normal;

    /// <summary>The earliest receive time, in UTC, that a Received period includes. Unknown values mean the last 7 days.</summary>
    public static DateTime GetReceivedCutoffUtc(string? value, DateTime nowLocal)
    {
        var local = nowLocal.Kind == DateTimeKind.Utc ? nowLocal.ToLocalTime() : DateTime.SpecifyKind(nowLocal, DateTimeKind.Local);

        var cutoff = value switch
        {
            Today => local.Date,
            Last30Days => local.AddDays(-30),
            Last90Days => local.AddDays(-90),
            ThisYear => new DateTime(local.Year, 1, 1, 0, 0, 0, DateTimeKind.Local),
            _ => local.AddDays(-7)
        };

        return DateTime.SpecifyKind(cutoff, DateTimeKind.Local).ToUniversalTime();
    }

    public static string GetPeriodName(string? value) => value switch
    {
        Today => Translator.MailFilterReceived_Today,
        Last30Days => Translator.MailFilterReceived_Last30Days,
        Last90Days => Translator.MailFilterReceived_Last90Days,
        ThisYear => Translator.MailFilterReceived_ThisYear,
        _ => Translator.MailFilterReceived_Last7Days
    };

    public static string GetValueText(MailFilterConditionField field, string? value)
    {
        if (IsBooleanField(field))
            return ParseBoolean(value) ? Translator.Buttons_Yes : Translator.Buttons_No;

        return field switch
        {
            MailFilterConditionField.Importance => ParseImportance(value) switch
            {
                MailImportance.Low => Translator.MailFilterImportance_Low,
                MailImportance.High => Translator.MailFilterImportance_High,
                _ => Translator.MailFilterImportance_Normal
            },
            MailFilterConditionField.Received => GetPeriodName(value),
            _ => string.IsNullOrWhiteSpace(value) ? "…" : value.Trim()
        };
    }

    public static string GetFieldName(MailFilterConditionField field)
        => field == MailFilterConditionField.PreviewText ? Translator.VirtualFolderEditor_FieldPreview : MailFilterDisplay.GetFieldName(field);

    /// <summary>"all accounts", one name, "A and B", or "3 accounts".</summary>
    public static string GetAccountsText(bool isAllAccounts, IReadOnlyList<string> accountNames)
    {
        if (isAllAccounts)
            return Translator.VirtualFolderSummary_AllAccounts;

        return accountNames.Count switch
        {
            0 => Translator.VirtualFolderSummary_NoAccounts,
            1 => accountNames[0],
            2 => string.Format(Translator.VirtualFolderSummary_TwoAccounts, accountNames[0], accountNames[1]),
            _ => string.Format(Translator.VirtualFolderSummary_AccountCount, accountNames.Count)
        };
    }

    /// <summary>"the Inbox", "all folders", "folders named “Billing”" for the summary sentences.</summary>
    public static string GetWhereText(VirtualFolder folder) => folder.SourceKind switch
    {
        VirtualFolderSourceKind.Sent => Translator.VirtualFolderSummary_WhereSent,
        VirtualFolderSourceKind.Archive => Translator.VirtualFolderSummary_WhereArchive,
        VirtualFolderSourceKind.AllFolders => Translator.VirtualFolderSummary_WhereAllFolders,
        VirtualFolderSourceKind.NamedFolders => string.Format(Translator.VirtualFolderSummary_WhereNamed, string.IsNullOrWhiteSpace(folder.FolderNameMatch) ? "…" : folder.FolderNameMatch.Trim()),
        VirtualFolderSourceKind.PickedFolders => Translator.VirtualFolderSummary_WherePicked,
        _ => Translator.VirtualFolderSummary_WhereInbox
    };

    public static string GetConditionsSentence(MailFilterMatchMode matchMode, IEnumerable<VirtualFolderCondition> conditions)
    {
        var joiner = matchMode == MailFilterMatchMode.Any ? Translator.VirtualFolderSummary_JoinerAny : Translator.VirtualFolderSummary_JoinerAll;

        return string.Join(joiner, conditions.OrderBy(condition => condition.Order).Select(condition => string.Format(
            Translator.VirtualFolderSummary_Condition,
            GetFieldName(condition.Field).ToLowerInvariant(),
            MailFilterDisplay.GetOperatorName(condition.Operator).ToLowerInvariant(),
            GetValueText(condition.Field, condition.Value))));
    }

    /// <summary>The editor's sentence: "Mail in the Inbox of all accounts where unread equals “Yes”."</summary>
    public static string GetSummary(VirtualFolderDefinition definition, IReadOnlyList<string> accountNames)
    {
        var where = GetWhereText(definition.Folder);
        var accounts = GetAccountsText(definition.Folder.IsAllAccounts, accountNames);
        var conditions = GetConditionsSentence(definition.Folder.MatchMode, definition.Conditions);

        return string.IsNullOrEmpty(conditions)
            ? string.Format(Translator.VirtualFolderSummary_Sentence, where, accounts)
            : string.Format(Translator.VirtualFolderSummary_SentenceWithConditions, where, accounts, conditions);
    }

    /// <summary>The empty list's sentence: "It looks in the Inbox of 3 accounts for mail where …".</summary>
    public static string GetEmptyStateText(VirtualFolderDefinition definition, IReadOnlyList<string> accountNames)
    {
        var where = GetWhereText(definition.Folder);
        var accounts = GetAccountsText(definition.Folder.IsAllAccounts, accountNames);
        var conditions = GetConditionsSentence(definition.Folder.MatchMode, definition.Conditions);

        return string.IsNullOrEmpty(conditions)
            ? string.Format(Translator.VirtualFolderList_EmptySentence, where, accounts)
            : string.Format(Translator.VirtualFolderList_EmptySentenceWithConditions, where, accounts, conditions);
    }

    /// <summary>The one-line row summary: "All folders · all accounts · Unread".</summary>
    public static string GetRowSummary(VirtualFolderDefinition definition, IReadOnlyList<string> accountNames)
    {
        var folder = definition.Folder;
        var source = folder.SourceKind switch
        {
            VirtualFolderSourceKind.Sent => Translator.VirtualFolderEditor_SourceSent,
            VirtualFolderSourceKind.Archive => Translator.VirtualFolderEditor_SourceArchive,
            VirtualFolderSourceKind.AllFolders => Translator.VirtualFolderEditor_SourceAllFolders,
            VirtualFolderSourceKind.NamedFolders => string.Format(Translator.VirtualFolderSummary_RowNamed, string.IsNullOrWhiteSpace(folder.FolderNameMatch) ? "…" : folder.FolderNameMatch.Trim()),
            VirtualFolderSourceKind.PickedFolders => Translator.VirtualFolderSummary_RowPicked,
            _ => Translator.VirtualFolderEditor_SourceInbox
        };

        var accounts = folder.IsAllAccounts
            ? Translator.VirtualFolderSummary_AllAccounts
            : accountNames.Count <= 2 ? string.Join(", ", accountNames) : string.Format(Translator.VirtualFolderSummary_AccountCount, accountNames.Count);

        var joiner = folder.MatchMode == MailFilterMatchMode.Any ? Translator.VirtualFolderSummary_JoinerAny : Translator.VirtualFolderSummary_JoinerAll;
        var conditions = string.Join(joiner, definition.Conditions.OrderBy(condition => condition.Order).Select(condition =>
            IsBooleanField(condition.Field) && condition.Operator == MailFilterConditionOperator.Equals && ParseBoolean(condition.Value)
                ? GetFieldName(condition.Field)
                : $"{GetFieldName(condition.Field)} {MailFilterDisplay.GetOperatorName(condition.Operator).ToLowerInvariant()} {GetValueText(condition.Field, condition.Value)}"));

        var parts = new List<string> { source, accounts };
        if (!string.IsNullOrEmpty(conditions))
            parts.Add(conditions);

        return string.Join(Translator.VirtualFolderSummary_RowSeparator, parts.Where(part => !string.IsNullOrWhiteSpace(part)));
    }
}
