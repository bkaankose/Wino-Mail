#nullable enable
using System.Collections.Generic;
using Wino.Core.Domain.Entities.Shared;

namespace Wino.Core.Domain.Models.PersonHub;

/// <param name="Contact">The saved contact with its addresses, phones and postal addresses; null for an auto-collected or unknown person.</param>
/// <param name="Addresses">Display-cased and distinct.</param>
/// <param name="Messages">Newest first.</param>
/// <param name="Files">Newest first.</param>
/// <param name="Meetings">Upcoming ascending, then recent descending.</param>
public sealed record PersonHubSnapshot(string Key, long Revision, string DisplayName, string PrimaryAddress,
    AccountContact? Contact,
    IReadOnlyList<string> Addresses,
    IReadOnlyList<PersonHubMessage> Messages,
    IReadOnlyList<PersonHubFile> Files,
    IReadOnlyList<PersonHubMeeting> Meetings,
    PersonHubGatherState State);
