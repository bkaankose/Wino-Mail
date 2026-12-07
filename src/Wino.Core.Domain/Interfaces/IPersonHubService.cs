#nullable enable
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.PersonHub;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Gathers what the app knows about one person: messages, files and meetings. One gathering runs per person at a
/// time and keeps running when the surface that started it closes; progress arrives as <c>PersonHubUpdated</c>.
/// </summary>
public interface IPersonHubService
{
    /// <summary>Resolves the person's key, returns the current snapshot at once (cached, or empty while gathering) and starts or joins the run.</summary>
    Task<PersonHubSnapshot> OpenAsync(PersonHubRequest request, CancellationToken cancellationToken = default);

    PersonHubSnapshot? GetSnapshot(string personKey);

    /// <summary>"Look in older mail": the next downloads for the same person. Joins a running run.</summary>
    Task ContinueAsync(string personKey);

    /// <summary>Re-reads messages, meetings and already indexed files without downloading.</summary>
    Task RefreshAsync(string personKey);
}
