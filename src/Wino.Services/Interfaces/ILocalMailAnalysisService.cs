#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.AI;

namespace Wino.Services.Interfaces;

/// <summary>
/// Runs the on-device model once over every stored mail (labels and insights) and keeps the result in the intelligence
/// database, so the mail list and the reader never start the model for a mail it already read.
/// </summary>
public interface ILocalMailAnalysisService
{
    /// <summary>A mail's MIME was saved. Queues it and returns at once.</summary>
    void MimeStored(Guid accountId, Guid fileId);

    /// <summary>
    /// The stored insights of a mail, with offsets into its current-message text. A mail the model has not read yet is
    /// analysed now and stored. Null when the mail cannot be analysed here (no remote identity, AI Features off).
    /// </summary>
    ValueTask<TextAnalysis?> GetInsightsAsync(Guid accountId, Guid fileId, CancellationToken cancellationToken = default);
}
