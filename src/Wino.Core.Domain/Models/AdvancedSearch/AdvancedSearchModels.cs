#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.AdvancedSearch;

public enum AdvancedSearchChipKind
{
    Person,
    Text,
    From,
    To,
    Cc,
    Bcc,
    HasAttachment,
    FileName,
}

/// <summary>
/// One recognized part of a query. <see cref="Start"/> and <see cref="Length"/> point into the query text, so removing
/// a chip is removing that span from the text and searching again.
/// </summary>
public sealed record AdvancedSearchChip(AdvancedSearchChipKind Kind, string Label, string Value, int Start, int Length);

public sealed record AdvancedSearchQuery(string Text, IReadOnlyList<AdvancedSearchChip> Chips)
{
    public static AdvancedSearchQuery Empty { get; } = new(string.Empty, []);

    /// <summary>The query text without the chip, with white space tidied.</summary>
    public string Without(AdvancedSearchChip chip)
    {
        if (chip.Start < 0 || chip.Start + chip.Length > Text.Length)
            return Text;

        var text = Text.Remove(chip.Start, chip.Length);
        return string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// What the keyword search runs for this query: the text without its operators (<c>from:</c>, <c>has:attachment</c>
    /// and the others), with <c>from:</c> and <c>has:attachment</c> carried over as the keyword search's own filters.
    /// </summary>
    public AdvancedSearchKeywordQuery ToKeywordQuery()
    {
        var operators = new List<AdvancedSearchChip>();
        foreach (var chip in Chips)
        {
            if (chip.Kind is not (AdvancedSearchChipKind.Person or AdvancedSearchChipKind.Text))
                operators.Add(chip);
        }

        if (operators.Count == 0)
            return new AdvancedSearchKeywordQuery(Text, string.Empty, false, false);

        operators.Sort((a, b) => b.Start.CompareTo(a.Start));
        var text = Text;
        var sender = string.Empty;
        var senders = 0;
        var requireAttachments = false;
        var unmapped = false;
        foreach (var chip in operators)
        {
            if (chip.Start >= 0 && chip.Start + chip.Length <= text.Length)
                text = text.Remove(chip.Start, chip.Length);

            switch (chip.Kind)
            {
                case AdvancedSearchChipKind.From:
                    sender = chip.Value;
                    senders++;
                    break;
                case AdvancedSearchChipKind.HasAttachment:
                    requireAttachments = true;
                    break;
                default:
                    unmapped = true;
                    break;
            }
        }

        if (senders > 1)
        {
            sender = string.Empty;
            unmapped = true;
        }

        text = string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return new AdvancedSearchKeywordQuery(text, sender, requireAttachments, unmapped);
    }
}

/// <param name="Text">The plain words of the query.</param>
/// <param name="Sender">The value of a single <c>from:</c> operator; empty when there is none.</param>
/// <param name="RequireAttachments">The query has <c>has:attachment</c>.</param>
/// <param name="HasUnmappedOperators">The query has operators the keyword search cannot apply (<c>to:</c>, <c>cc:</c>, <c>bcc:</c>, <c>filename:</c>, several <c>from:</c>).</param>
public sealed record AdvancedSearchKeywordQuery(string Text, string Sender, bool RequireAttachments, bool HasUnmappedOperators)
{
    /// <summary>Only operators the keyword search cannot apply are left, so it would list everything: it is skipped.</summary>
    public bool SkipsKeywordSearch => HasUnmappedOperators && string.IsNullOrWhiteSpace(Text) && string.IsNullOrWhiteSpace(Sender) && !RequireAttachments;
}

/// <param name="Query">The text typed in the search box.</param>
/// <param name="FolderIds">Only mail in these folders is returned; empty means every folder.</param>
/// <param name="MaxResults">At most this many results.</param>
public sealed record AdvancedSearchRequest(string Query, IReadOnlyList<Guid> FolderIds, int MaxResults = 200);

/// <summary>Any of the words may match; mail with the rare ones comes first. Smart Search uses it.</summary>
/// <param name="FolderIds">Only mail in these folders is returned.</param>
/// <param name="After">First local day the mail was sent, or null.</param>
/// <param name="Before">Last local day the mail was sent, or null.</param>
/// <param name="Senders">Only mail from these addresses, and then every such mail counts: one without any of the words comes after the others, newest first.</param>
public sealed record AdvancedSearchWordsRequest(IReadOnlyList<string> Words, IReadOnlyList<Guid> FolderIds, DateOnly? After = null, DateOnly? Before = null, int MaxResults = 50, IReadOnlyList<string>? Senders = null);

/// <summary>Who with this name sent mail of the folders in the period.</summary>
/// <param name="Name">One name word or more; a sender matches when the display name, or else the address, has each of them.</param>
public sealed record AdvancedSearchSendersRequest(string Name, IReadOnlyList<Guid> FolderIds, DateOnly? After = null, DateOnly? Before = null);

/// <param name="Name">The display name, or empty.</param>
public sealed record AdvancedSearchSender(string Address, string Name, int MailCount);

/// <param name="UniqueIds">The mail copies of the message in the requested folders (one message can sit in several).</param>
public sealed record AdvancedSearchHit(Guid AccountId, Guid FileId, IReadOnlyList<Guid> UniqueIds, double Score);

public enum AdvancedSearchResultStatus
{
    Ok,
    EmptyQuery,
    Unavailable,
    Failed,
    Cancelled,
}

public sealed record AdvancedSearchResult(AdvancedSearchResultStatus Status, AdvancedSearchQuery Query, IReadOnlyList<AdvancedSearchHit> Hits, TimeSpan Elapsed)
{
    public static AdvancedSearchResult Of(AdvancedSearchResultStatus status, AdvancedSearchQuery query)
        => new(status, query, [], TimeSpan.Zero);
}
