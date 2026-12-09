namespace Wino.Core.Domain.Models.Platform;

/// <summary>
/// Features that only Debug builds ship. Every head builds this project with its own configuration, so the value
/// follows the head's configuration; the heads that ship these features reference <c>Wino.Mail.Search</c> under the
/// same Debug condition.
/// </summary>
public static class ExperimentalFeatures
{
    /// <summary>Advanced Search (the local index, its page and search box results) and the background MIME backfill.</summary>
#if DEBUG
    public const bool LocalIntelligence = true;
#else
    public const bool LocalIntelligence = false;
#endif
}
