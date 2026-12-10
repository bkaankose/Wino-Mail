#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Wino.AI;

namespace Wino.Mail.ViewModels.Helpers;

/// <summary>
/// The value of a date and a time written next to each other ("Tomorrow at 8 PM"), which the model reports as two
/// entities. The renderers mark it as one span; <see cref="DateTimeEntityMerge.Split"/> gives the two entities back.
/// </summary>
public sealed record PairedDateTimeValue(TextEntity First, TextEntity Second) : EntityValue;

public static class DateTimeEntityMerge
{
    /// <summary>
    /// Joins every date written next to its time into one <see cref="EntityKind.Date"/> entity that covers both, so
    /// the reader and the composer mark one detail. A pair never crosses a line break, which separates blocks.
    /// </summary>
    public static TextAnalysis Merge(TextAnalysis analysis, string text)
    {
        if (analysis.Entities is not { Count: > 1 } entities || string.IsNullOrEmpty(text))
            return analysis;

        var ordered = entities.OrderBy(static entity => entity.Start).ToList();
        var merged = new List<TextEntity>(ordered.Count);
        var changed = false;

        for (var i = 0; i < ordered.Count; i++)
        {
            var first = ordered[i];
            if (i + 1 < ordered.Count && ordered[i + 1] is var second && CanJoin(first, second, text))
            {
                merged.Add(new TextEntity(
                    first.Start,
                    second.End,
                    EntityKind.Date,
                    text[first.Start..second.End],
                    null,
                    System.Math.Min(first.Confidence, second.Confidence),
                    new PairedDateTimeValue(first, second)));
                changed = true;
                i++;
                continue;
            }

            merged.Add(first);
        }

        return changed ? analysis with { Entities = merged } : analysis;
    }

    /// <summary>The analysis with every joined pair as its two entities again.</summary>
    public static TextAnalysis Split(TextAnalysis analysis)
    {
        if (analysis.Entities is not { Count: > 0 } entities || !entities.Any(static entity => entity.Value is PairedDateTimeValue))
            return analysis;

        var split = new List<TextEntity>(entities.Count + 2);
        foreach (var entity in entities)
        {
            if (entity.Value is PairedDateTimeValue pair)
            {
                split.Add(pair.First);
                split.Add(pair.Second);
            }
            else
            {
                split.Add(entity);
            }
        }

        return analysis with { Entities = split };
    }

    private static bool CanJoin(TextEntity first, TextEntity second, string text)
        => DetectedDateMapping.CanPair(first.Value, second.Value)
           && DetectedDateMapping.AreAdjacent(first.End, second.Start)
           && first.Start >= 0 && second.End <= text.Length
           && text.AsSpan(first.End, second.Start - first.End).IndexOfAny('\n', '\r') < 0;
}

/// <summary>An analyser for a renderer: the inner analyser's answer with each date and its time joined.</summary>
public sealed class DateTimeMergingTextAnalyzer(ITextAnalyzer inner) : ITextAnalyzer
{
    public async System.Threading.Tasks.ValueTask<TextAnalysis> AnalyzeAsync(TextAnalysisRequest request, System.Threading.CancellationToken cancellationToken = default)
        => DateTimeEntityMerge.Merge(await inner.AnalyzeAsync(request, cancellationToken).ConfigureAwait(false), request.Text);
}
