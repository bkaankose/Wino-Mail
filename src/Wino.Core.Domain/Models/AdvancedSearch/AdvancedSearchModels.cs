#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.AdvancedSearch;

public enum AdvancedSearchChipKind
{
    From,
    To,
    Person,
    Date,
    AttachmentType,
    HasAttachment,
    Concept,
    Text,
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
}

/// <param name="Query">The text typed in the search box.</param>
/// <param name="FolderIds">Only mail in these folders is returned; empty means every folder.</param>
/// <param name="MaxResults">At most this many results.</param>
public sealed record AdvancedSearchRequest(string Query, IReadOnlyList<Guid> FolderIds, int MaxResults = 200);

/// <param name="UniqueIds">The mail copies of the message in the requested folders (one message can sit in several).</param>
public sealed record AdvancedSearchHit(Guid AccountId, Guid FileId, IReadOnlyList<Guid> UniqueIds, double Score);

public enum AdvancedSearchResultStatus
{
    Ok,
    Disabled,
    EmptyQuery,
    Unavailable,
    Failed,
}

public sealed record AdvancedSearchResult(AdvancedSearchResultStatus Status, AdvancedSearchQuery Query, IReadOnlyList<AdvancedSearchHit> Hits, TimeSpan Elapsed)
{
    public static AdvancedSearchResult Of(AdvancedSearchResultStatus status, AdvancedSearchQuery query)
        => new(status, query, [], TimeSpan.Zero);
}

public sealed record AdvancedSearchStatus(
    bool IsEnabled,
    bool IsIndexing,
    int IndexedMessages,
    int PendingMessages,
    long DiskBytes,
    string? LastError);
