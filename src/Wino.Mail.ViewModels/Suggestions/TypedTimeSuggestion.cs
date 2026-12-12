#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wino.AI;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.Helpers;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>A date and time read from typed text ("friday 9am", "tomorrow", "in 2 hours"), in local time.</summary>
public sealed record TypedTime(DateTime Local, string ValueText, string SourceText, float Confidence, bool IsPast)
{
    public SuggestionConfidenceBand Band => SuggestionConfidence.GetBand(Confidence);
}

/// <summary>Reads a moment out of typed text with the local model. Pure analysis: it fills nothing.</summary>
public static class TypedTimeSuggestion
{
    // The NLU models learned dates inside sentences and often find nothing in a bare "tomorrow" or "in 2 hours"; framed
    // as a reminder they read it reliably in every pack language (checked 10 Dec 2026 on nlu-all). The frame never
    // reaches the user: entity offsets are moved back onto the typed text.
    private const string Frame = "Remind me ";

    /// <summary>
    /// Asks the local model what <paramref name="text"/> says about a moment. Null when it names none or the model is
    /// not sure enough to keep it.
    /// </summary>
    public static async Task<TypedTime?> ReadAsync(ILocalAiService localAi, string text, TimeOnly defaultTime, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(localAi);

        if (string.IsNullOrWhiteSpace(text))
            return null;

        var framed = await localAi.AnalyzeAsync(Frame + text, AnalyzerProfile.QuickAdd, cancellationToken).ConfigureAwait(false);
        var result = Resolve(text, Unframe(framed), localAi.CreateContext(), defaultTime);
        return result is { Band: SuggestionConfidenceBand.Dropped } ? null : result;
    }

    /// <summary>
    /// What <paramref name="analysis"/> says about a moment: a date with its time, a date at <paramref name="defaultTime"/>,
    /// a time today (tomorrow when it already passed), or now plus a duration. Null when it names none.
    /// </summary>
    public static TypedTime? Resolve(string text, TextAnalysis analysis, AnalysisContext context, TimeOnly defaultTime)
    {
        var now = context.ReferenceLocal;
        var dateEntity = analysis.Entities.FirstOrDefault(static entity => entity.Value is DateValue or DateRangeValue);
        var timeEntity = analysis.Entities.FirstOrDefault(static entity => entity.Value is TimeValue { Time: not null })
                         ?? analysis.Entities.FirstOrDefault(static entity => entity.Value is TimeRangeValue);
        var durationEntity = analysis.Entities.FirstOrDefault(static entity => entity.Value is DurationValue { Duration.Ticks: > 0 });

        DateOnly? date = dateEntity?.Value switch
        {
            DateValue value => value.Date,
            DateRangeValue range => range.Start,
            _ => null
        };

        TimeOnly? time = timeEntity?.Value switch
        {
            TimeValue { RelativeOffset: { } offset } => TimeOnly.FromDateTime(now.Add(offset)),
            TimeValue value => SmartTextDetails.ResolveTime(value, date is not null, now),
            TimeRangeValue range => range.Start,
            _ => null
        };

        var used = new List<TextEntity>(3);
        DateTime local;

        if (timeEntity?.Value is TimeValue { RelativeOffset: { } relative } && date is null)
        {
            local = now.Add(relative);
            used.Add(timeEntity);
        }
        else if (date is DateOnly day)
        {
            local = day.ToDateTime(time ?? defaultTime);
            used.Add(dateEntity!);
            if (time is not null && timeEntity is not null)
                used.Add(timeEntity);
        }
        else if (time is TimeOnly onlyTime && timeEntity is not null)
        {
            local = DateOnly.FromDateTime(now).ToDateTime(onlyTime);
            if (local <= now)
                local = local.AddDays(1);

            used.Add(timeEntity);
        }
        else if (durationEntity?.Value is DurationValue duration)
        {
            local = now.Add(duration.Duration);
            used.Add(durationEntity);
        }
        else
        {
            return null;
        }

        local = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0, DateTimeKind.Unspecified);

        return new TypedTime(
            local,
            Format(local, now, context),
            SmartTextDetails.SourceOf(text, used),
            used.Min(static entity => entity.Confidence),
            local <= now);
    }


    private static TextAnalysis Unframe(TextAnalysis framed)
    {
        var entities = new List<TextEntity>(framed.Entities.Count);
        foreach (var entity in framed.Entities)
        {
            if (entity.Start >= Frame.Length)
                entities.Add(entity with { Start = entity.Start - Frame.Length, End = entity.End - Frame.Length });
        }

        return framed with { Entities = entities, CleanTitle = null };
    }

    private static string Format(DateTime local, DateTime now, AnalysisContext context)
    {
        var culture = CultureInfo.CurrentCulture;
        var days = DateOnly.FromDateTime(local).DayNumber - DateOnly.FromDateTime(now).DayNumber;
        var day = days switch
        {
            0 => Translator.Today,
            1 => Translator.ToDoPage_DuePresetTomorrow,
            _ => $"{local.ToString("ddd", culture)}, {local.ToString("M", culture)}"
        };

        return $"{day}, {local.ToString(context.Uses24HourClock ? "HH:mm" : "h:mm tt", culture)}";
    }

}
