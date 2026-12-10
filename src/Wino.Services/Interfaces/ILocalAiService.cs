#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.AI;

namespace Wino.Services.Interfaces;

/// <summary>
/// Wino's local models for the app: every call returns an empty result when the AI Features are not available (switch
/// off, not entitled, unsupported or failed runtime) or the model is not downloaded yet. Nothing here throws on content.
/// As an <see cref="ITextAnalyzer"/> it applies the same rules, so a control can take it directly.
/// </summary>
public interface ILocalAiService : ITextAnalyzer
{
    bool IsAvailable { get; }

    /// <summary>The user's clock, first day of week, time zone and languages, with <paramref name="referenceLocal"/> (now by default) as "now".</summary>
    AnalysisContext CreateContext(DateTime? referenceLocal = null);

    ValueTask<TextAnalysis> AnalyzeAsync(string text, AnalyzerProfile profile, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<(MailCategory Category, float Confidence)>> ClassifyAsync(
        IReadOnlyList<(string Subject, string Body)> messages,
        CancellationToken cancellationToken = default);
}
