#nullable enable
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.AutomaticReplies;

namespace Wino.Core.Domain.Interfaces;

/// <summary>Reads and changes the server-side automatic reply of the synchronizer's mailbox.</summary>
public interface IProviderAutomaticReplySynchronizer
{
    Task<AutomaticReplySettings> GetAutomaticRepliesAsync(CancellationToken cancellationToken = default);

    /// <summary>Applies <paramref name="update"/> and returns what the server reports afterwards.</summary>
    Task<AutomaticReplySettings> SetAutomaticRepliesAsync(AutomaticReplyUpdate update, CancellationToken cancellationToken = default);
}
