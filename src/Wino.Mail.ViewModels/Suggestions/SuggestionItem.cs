#nullable enable
using System;
using System.Collections.Generic;
using Wino.AI;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>The field of a page that one detected detail fills. Date and time are always one <see cref="When"/>.</summary>
public enum SuggestionField
{
    Title,
    When,
    Repeat,
    Location,
    Priority
}

/// <summary>How sure the model is of a detail: below <see cref="SuggestionConfidence.MinimumConfidence"/> it is dropped.</summary>
public enum SuggestionConfidenceBand
{
    Dropped,
    Unsure,
    Sure
}

public static class SuggestionConfidence
{
    /// <summary>Below this a detail is dropped.</summary>
    public const float MinimumConfidence = 0.5f;

    /// <summary>Below this a detail may only be asked about, never used on its own.</summary>
    public const float SureConfidence = 0.8f;

    public static SuggestionConfidenceBand GetBand(float confidence)
        => confidence >= SureConfidence ? SuggestionConfidenceBand.Sure
            : confidence >= MinimumConfidence ? SuggestionConfidenceBand.Unsure
            : SuggestionConfidenceBand.Dropped;
}

/// <summary>
/// One detail for one field of the page. <paramref name="Label"/> names the field ("Due date"), <paramref name="ValueText"/>
/// is what it becomes ("Tomorrow, 20:00"), <paramref name="SourceText"/> is the typed text it was read from.
/// </summary>
public sealed record SuggestionItem(
    SuggestionField Field,
    string Label,
    string ValueText,
    string SourceText,
    float Confidence)
{
    public SuggestionConfidenceBand Band => SuggestionConfidence.GetBand(Confidence);

    /// <summary>The recognized words this detail was read from, which leave the title when it is used.</summary>
    public IReadOnlyList<TextEntity> Entities { get; init; } = Array.Empty<TextEntity>();
}
