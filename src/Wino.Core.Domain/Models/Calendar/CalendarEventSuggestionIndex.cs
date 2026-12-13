using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Wino.Core.Domain.Models.Calendar;

/// <summary>One title used in one calendar, with the newest event that carries it there.</summary>
/// <param name="Occurrences">Events or series with the title; a recurring series counts once.</param>
public sealed record CalendarEventTitleUsage(
    string Title,
    Guid CalendarId,
    Guid AccountId,
    int Occurrences,
    DateTime LastStartDate,
    Guid TemplateItemId,
    string Location,
    double DurationInSeconds);

public sealed record CalendarEventLocationUsage(string Location, int Occurrences, DateTime LastStartDate);

/// <summary>
/// The titles and locations of past events, loaded once for a new event and matched on every keystroke.
/// Matching ignores case, accents and width in the user's language, which SQLite's LIKE cannot do.
/// Titles rank by match (exact, start, start of a word, anywhere), then the preferred calendar and its account,
/// then how often and how recently they were used.
/// </summary>
public sealed class CalendarEventSuggestionIndex
{
    private const CompareOptions MatchOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth;

    private readonly CompareInfo _compareInfo;
    private readonly List<TitleGroup> _titles;
    private readonly List<CalendarEventLocationUsage> _locations;

    public static CalendarEventSuggestionIndex Empty { get; } = new([], []);

    public CalendarEventSuggestionIndex(IEnumerable<CalendarEventTitleUsage> titles, IEnumerable<CalendarEventLocationUsage> locations)
    {
        var culture = CultureInfo.CurrentCulture;
        _compareInfo = culture.CompareInfo;
        var keyComparer = StringComparer.Create(culture, CompareOptions.IgnoreCase);

        _titles = titles
            .Where(usage => !string.IsNullOrWhiteSpace(usage.Title))
            .GroupBy(usage => usage.Title.Trim(), keyComparer)
            .Select(group => new TitleGroup(group.Key, [.. group]))
            .ToList();

        _locations = locations
            .Where(usage => !string.IsNullOrWhiteSpace(usage.Location))
            .GroupBy(usage => usage.Location.Trim(), keyComparer)
            .Select(group =>
            {
                var newest = group.OrderByDescending(usage => usage.LastStartDate).First();
                return new CalendarEventLocationUsage(newest.Location.Trim(), group.Sum(usage => usage.Occurrences), newest.LastStartDate);
            })
            .ToList();
    }

    public int TitleCount => _titles.Count;
    public int LocationCount => _locations.Count;

    public List<CalendarEventTitleMatch> FindTitles(string query, Guid? preferredCalendarId, Guid? preferredAccountId, int limit)
    {
        var text = query?.Trim() ?? string.Empty;
        if (text.Length == 0 || limit <= 0)
            return [];

        var ranked = new List<(CalendarEventTitleMatch Match, int Tier, int CalendarRank)>();

        foreach (var group in _titles)
        {
            var tier = GetMatchTier(group.Title, text);
            if (tier < 0)
                continue;

            var template = group.Usages
                .OrderBy(usage => GetCalendarRank(usage, preferredCalendarId, preferredAccountId))
                .ThenByDescending(usage => usage.LastStartDate)
                .First();

            var match = new CalendarEventTitleMatch(
                template.Title.Trim(),
                template.TemplateItemId,
                template.CalendarId,
                template.AccountId,
                group.Usages.Sum(usage => usage.Occurrences),
                group.Usages.Max(usage => usage.LastStartDate),
                template.Location ?? string.Empty,
                template.DurationInSeconds,
                IsAllDayRange(template.LastStartDate, template.DurationInSeconds));

            ranked.Add((match, tier, GetCalendarRank(template, preferredCalendarId, preferredAccountId)));
        }

        return ranked
            .OrderBy(item => item.Tier)
            .ThenBy(item => item.CalendarRank)
            .ThenByDescending(item => item.Match.Occurrences)
            .ThenByDescending(item => item.Match.LastStartDate)
            .Take(limit)
            .Select(item => item.Match)
            .ToList();
    }

    public List<string> FindLocations(string query, int limit)
    {
        var text = query?.Trim() ?? string.Empty;
        if (text.Length == 0 || limit <= 0)
            return [];

        return _locations
            .Select(usage => (Usage: usage, Tier: GetMatchTier(usage.Location, text)))
            .Where(item => item.Tier >= 0)
            .OrderBy(item => item.Tier)
            .ThenByDescending(item => item.Usage.Occurrences)
            .ThenByDescending(item => item.Usage.LastStartDate)
            .Take(limit)
            .Select(item => item.Usage.Location)
            .ToList();
    }

    /// <returns>0 for the whole value, 1 for its start, 2 for the start of a later word, 3 for anywhere, -1 for no match.</returns>
    private int GetMatchTier(string value, string query)
    {
        if (_compareInfo.Compare(value, query, MatchOptions) == 0)
            return 0;

        var index = _compareInfo.IndexOf(value, query, 0, MatchOptions);
        if (index < 0)
            return -1;

        if (index == 0)
            return 1;

        while (index > 0)
        {
            if (!char.IsLetterOrDigit(value[index - 1]))
                return 2;

            if (index + 1 >= value.Length)
                break;

            index = _compareInfo.IndexOf(value, query, index + 1, MatchOptions);
        }

        return 3;
    }

    private static int GetCalendarRank(CalendarEventTitleUsage usage, Guid? preferredCalendarId, Guid? preferredAccountId)
    {
        if (preferredCalendarId.HasValue && usage.CalendarId == preferredCalendarId.Value)
            return 0;

        if (preferredAccountId.HasValue && usage.AccountId == preferredAccountId.Value)
            return 1;

        return 2;
    }

    private static bool IsAllDayRange(DateTime start, double durationInSeconds)
        => start.TimeOfDay == TimeSpan.Zero && start.AddSeconds(durationInSeconds).TimeOfDay == TimeSpan.Zero;

    private sealed record TitleGroup(string Title, List<CalendarEventTitleUsage> Usages);
}
