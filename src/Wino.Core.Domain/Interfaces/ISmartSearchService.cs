#nullable enable
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.SmartSearch;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Smart Search: a question about the user's own mail, answered from it. The Wino service turns the question into search
/// words, the local index finds the mails, and the service writes the answer from their text. Only the text of the best
/// mails leaves the device; attachments never do, only their names, types and sizes.
/// </summary>
public interface ISmartSearchService
{
    /// <summary>Whether the search box shows the Smart pill: this app has the local index and the user has Wino Intelligence. Never contacts the server.</summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);

    /// <summary>Answers a question. Throws only when <paramref name="cancellationToken"/> is cancelled.</summary>
    Task<SmartSearchResult> AskAsync(SmartSearchRequest request, CancellationToken cancellationToken = default);

    /// <summary>Keeps whom <paramref name="name"/> means in the memory that Smart Search and Wino Assistant share.</summary>
    Task RememberPersonAsync(string name, SmartSearchPerson person, CancellationToken cancellationToken = default);
}
