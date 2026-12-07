using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.PersonHub;

namespace Wino.Core.Domain.Interfaces;

/// <summary>The person hub's queries. Account names are left empty; the caller fills them.</summary>
public interface IPersonHubStore
{
    Task<List<PersonHubMessage>> GetMessagesAsync(IReadOnlyCollection<string> addresses, int limit, CancellationToken cancellationToken = default);
    Task<List<PersonHubFile>> GetIndexedFilesAsync(IReadOnlyCollection<string> addresses, int limit, CancellationToken cancellationToken = default);
    Task<List<PersonHubIndexCandidate>> GetUnindexedMailsAsync(IReadOnlyCollection<string> addresses, int parserVersion, bool withAttachmentsOnly, int limit, CancellationToken cancellationToken = default);
    Task<List<PersonHubMeeting>> GetMeetingsAsync(IReadOnlyCollection<string> addresses, DateTime fromUtc, DateTime toUtc, int limit, CancellationToken cancellationToken = default);
}
