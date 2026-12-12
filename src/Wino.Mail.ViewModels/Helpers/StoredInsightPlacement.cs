#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Wino.AI;

namespace Wino.Mail.ViewModels.Helpers;

/// <summary>
/// Places a stored analysis, whose offsets point into the current-message text it was made from, into the text a
/// reader shows. Each entity is found again by its text, in order; an entity the shown text does not contain is dropped.
/// </summary>
public static class StoredInsightPlacement
{
    public static TextAnalysis Place(TextAnalysis stored, string text)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (stored.Entities.Count == 0 || string.IsNullOrEmpty(text))
            return stored with { Entities = Array.Empty<TextEntity>() };

        var placed = new List<TextEntity>(stored.Entities.Count);
        var searchFrom = 0;
        foreach (var entity in stored.Entities.OrderBy(static entity => entity.Start))
        {
            if (string.IsNullOrEmpty(entity.Text))
                continue;

            var index = searchFrom < text.Length ? text.IndexOf(entity.Text, searchFrom, StringComparison.Ordinal) : -1;
            if (index < 0)
                index = text.IndexOf(entity.Text, StringComparison.Ordinal);

            if (index < 0 || placed.Any(other => other.Start < index + entity.Text.Length && index < other.End))
                continue;

            placed.Add(entity with { Start = index, End = index + entity.Text.Length });
            searchFrom = index + entity.Text.Length;
        }

        placed.Sort(static (left, right) => left.Start.CompareTo(right.Start));
        return stored with { Entities = placed.ToArray() };
    }
}
