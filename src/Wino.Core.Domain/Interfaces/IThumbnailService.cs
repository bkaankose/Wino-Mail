#nullable enable
using System;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Thumbnails;

namespace Wino.Core.Domain.Interfaces;

public interface IThumbnailService
{
    /// <summary>
    /// Clears the thumbnail cache.
    /// </summary>
    Task ClearCache();

    /// <summary>
    /// Gets thumbnail
    /// </summary>
    /// <param name="email">Address for thumbnail</param>
    /// <param name="awaitLoad">Force to wait for thumbnail loading.
    /// Should be used in non-UI threads or where delay is acceptable
    /// </param>
    ValueTask<ThumbnailResult?> GetThumbnailAsync(string email, bool awaitLoad = false);

    /// <summary>
    /// The picture of a message's sender: the sender's verified brand logo (BIMI) for this message first, then the
    /// address's Gravatar and favicon as <see cref="GetThumbnailAsync"/> gives them.
    /// </summary>
    ValueTask<ThumbnailResult?> GetSenderPictureAsync(string email, Guid accountId, Guid fileId, bool awaitLoad = false);
}
