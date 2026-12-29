#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.SmartSearch;

/// <param name="Question">What the user typed.</param>
/// <param name="Folders">The folders whose mail may answer it, with the account of each. Drafts, Junk and Deleted are left out by the service.</param>
/// <param name="People">Whom the user means, when they said so for this search.</param>
public sealed record SmartSearchRequest(string Question, IReadOnlyList<Entities.Mail.MailItemFolder> Folders, SmartSearchPeopleChoice? People = null);

/// <param name="Name">The display name, or the address when there is none.</param>
/// <param name="Addresses">Every address the person sent mail from, the one with the most mail first.</param>
public sealed record SmartSearchPerson(string Name, IReadOnlyList<string> Addresses);

/// <param name="Person">The person the user picked; null searches mail from everybody the name can mean.</param>
public sealed record SmartSearchPeopleChoice(SmartSearchPerson? Person);

/// <summary>Several people answer to the name in the question.</summary>
/// <param name="Name">The name as the question says it.</param>
/// <param name="Options">Who it can mean, the one with the most mail first.</param>
/// <param name="Choice">Whom the answer is about, picked now or before; null when the user has not said, and the answer covers all of them.</param>
public sealed record SmartSearchPeople(string Name, IReadOnlyList<SmartSearchPerson> Options, SmartSearchPeopleChoice? Choice);

public enum SmartSearchStatus
{
    /// <summary>An answer and the mails it comes from.</summary>
    Answered,

    /// <summary>The search ran and no mail answers the question.</summary>
    NotFound,

    /// <summary>Wino Intelligence is off for every account that was searched.</summary>
    TurnedOff,

    /// <summary>The mail on this device is not indexed yet.</summary>
    NotReady,

    /// <summary>The service could not answer; <see cref="SmartSearchResult.ErrorCode"/> says why.</summary>
    Failed,
}

/// <param name="UniqueIds">The copies of the message in the searched folders.</param>
/// <param name="Reason">The fact in this mail that answers the question.</param>
public sealed record SmartSearchMailResult(IReadOnlyList<Guid> UniqueIds, string Reason);

/// <param name="Mails">The mails that answer the question, the most useful first.</param>
/// <param name="IsMailMissing">Wino is still downloading mail of a searched account, so an older mail can be missing.</param>
public sealed record SmartSearchResult(
    SmartSearchStatus Status,
    string Answer,
    IReadOnlyList<SmartSearchMailResult> Mails,
    bool IsMailMissing = false,
    string? ErrorCode = null)
{
    /// <summary>Set when the name in the question can mean several people.</summary>
    public SmartSearchPeople? People { get; init; }

    public static SmartSearchResult Of(SmartSearchStatus status, bool isMailMissing = false, string? errorCode = null)
        => new(status, string.Empty, [], isMailMissing, errorCode);
}
