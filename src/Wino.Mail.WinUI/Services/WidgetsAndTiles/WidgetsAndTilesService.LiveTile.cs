using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Wino.Core.Domain;
using Wino.Mail.WinUI.Activation;
using Wino.NotificationHost.Contracts;

namespace Wino.Mail.WinUI.Services.WidgetsAndTiles;

/// <summary>Which entries get a Live Tile: Wino Mail, Wino Calendar and Wino To Do.</summary>
public sealed record LiveTileModes(bool Mail, bool Calendar, bool Tasks);

/// <summary>
/// The Wino Mail, Wino Calendar and Wino To Do Start tiles, each updated through its own app entry from the same
/// snapshot as the widgets.
/// </summary>
public sealed partial class WidgetsAndTilesService
{
    private const string MailTag = "mail";
    private const string CalendarTag = "calendar";
    private const string TasksTag = "tasks";
    private const string ClearedFingerprint = "cleared";
    private const int MaximumTileTextLength = 64;
    private const int MaximumLargeTileMail = 3;
    private const int ElementNotFoundHResult = unchecked((int)0x80070490);

    private readonly Dictionary<string, string> _tileFingerprints = new(StringComparer.Ordinal);
    private readonly HashSet<string> _missingTileHosts = new(StringComparer.Ordinal);

    private bool HasWrittenTiles => _tileFingerprints.Count > 0;

    /// <summary>Returns a one-line description of what changed, or null when every tile already shows this content.</summary>
    private string? UpdateLiveTiles(WidgetSnapshot? snapshot, LiveTileModes modes, bool showDetails)
    {
        var ready = snapshot is { State: WidgetSnapshotState.Ready } ? snapshot : null;
        var now = DateTime.Now;
        var tomorrow = new DateTimeOffset(now.AddDays(1));

        var mail = ready != null && modes.Mail && ready.Mail.UnreadTotal > 0
            ? new TileContent(MailTag, CreateMailTile(ready.Mail), tomorrow, null)
            : null;
        var calendar = ready != null && modes.Calendar
            ? CreateCalendarContent(ready, now)
            : null;
        var tasks = ready != null && modes.Tasks && ready.Tasks.Total > 0
            ? new TileContent(TasksTag, CreateTasksTile(ready.Tasks, showDetails), tomorrow, null)
            : null;

        var changes = new[]
        {
            UpdateLiveTile(AppEntryConstants.MailApplicationId, "Wino Mail", mail),
            UpdateLiveTile(AppEntryConstants.CalendarApplicationId, "Wino Calendar", calendar),
            UpdateLiveTile(AppEntryConstants.ToDoApplicationId, "Wino To Do", tasks)
        }.OfType<string>().ToList();

        return changes.Count == 0 ? null : "Live Tiles: " + string.Join("; ", changes);
    }

    private string? UpdateLiveTile(string applicationId, string name, TileContent? content)
    {
        var fingerprint = content == null ? ClearedFingerprint : content.Xml + "\n" + content.Scheduled?.Xml;

        if (_tileFingerprints.TryGetValue(applicationId, out var published) && published == fingerprint)
            return null;

        // Parsed before the tile is cleared, so markup that fails to load leaves the previous tile in place.
        var document = content == null ? null : LoadTileXml(content.Xml);
        var scheduledDocument = content?.Scheduled == null ? null : LoadTileXml(content.Scheduled.Xml);

        try
        {
            var updater = TileUpdateManager.CreateTileUpdaterForApplication(applicationId);
            updater.Clear();
            foreach (var pending in updater.GetScheduledTileNotifications())
                updater.RemoveFromSchedule(pending);

            if (content != null && document != null)
            {
                updater.Update(new TileNotification(document)
                {
                    Tag = content.Tag,
                    ExpirationTime = content.Expires
                });

                if (content.Scheduled != null && scheduledDocument != null)
                {
                    updater.AddToSchedule(new ScheduledTileNotification(scheduledDocument, content.Scheduled.DeliveryTime)
                    {
                        Tag = content.Tag,
                        Id = content.Tag,
                        ExpirationTime = content.Scheduled.DeliveryTime.AddDays(1)
                    });
                }
            }
        }
        catch (Exception ex) when (ex.HResult == ElementNotFoundHResult)
        {
            // Windows reports no tile for the entry. The content is kept as published, so the next attempt waits for
            // a change instead of retrying, and only the change into this state is logged.
            _tileFingerprints[applicationId] = fingerprint;
            return _missingTileHosts.Add(applicationId)
                ? $"Windows has no tile for {name} (0x{ex.HResult:X8}), its updates are skipped until it has one"
                : null;
        }

        _tileFingerprints[applicationId] = fingerprint;
        var change = content == null ? $"{name} cleared" : $"{name} updated";
        return _missingTileHosts.Remove(applicationId) ? change + " (Windows has a tile for it again)" : change;
    }

    private static TileContent CreateCalendarContent(WidgetSnapshot snapshot, DateTime now)
    {
        var events = snapshot.Calendar.Events;
        var today = events.Where(static item => !item.IsTomorrow).ToList();
        var tomorrowEvents = events.Where(static item => item.IsTomorrow).ToList();
        var midnight = now.Date.AddDays(1);

        return new TileContent(
            CalendarTag,
            CreateCalendarTile(now, today, events),
            new DateTimeOffset(midnight),
            new ScheduledTileFrame(CreateCalendarTile(midnight, tomorrowEvents, tomorrowEvents), new DateTimeOffset(midnight)));
    }

    /// <summary>
    /// Small and medium show the unread count, as the badge does. Wide shows the newest unread mail and large the
    /// newest three, also with Show details off: items the snapshot masked arrive as "New message" and show only
    /// their time.
    /// </summary>
    private static string CreateMailTile(WidgetMailSection mail)
    {
        var unread = string.Format(Translator.LiveTiles_UnreadFormat, mail.UnreadTotal);
        var countOnly = TileText(unread, "subtitle");
        var items = mail.Items;

        if (items.Count == 0)
            return Tile(countOnly, countOnly, countOnly);

        var wide = MailLines(items[0]);
        var large = TileText(unread, "captionSubtle") + string.Concat(items.Take(MaximumLargeTileMail).Select(MailLines));

        return Tile(countOnly, wide, large);
    }

    private static string MailLines(WidgetMailItem item)
    {
        var sender = TileText(item.Sender, "base");
        return item.IsHidden
            ? sender + TileText(item.Time, "captionSubtle")
            : sender + TileText(item.Subject, "caption") + TileText(item.Preview, "captionSubtle");
    }

    private static string CreateCalendarTile(DateTime day, List<WidgetEventItem> dayEvents, List<WidgetEventItem> upcoming)
    {
        var dayNumber = TileText(day.Day.ToString(CultureInfo.CurrentCulture), "title");
        var dayName = TileText(day.ToString("dddd", CultureInfo.CurrentCulture), "captionSubtle");
        var count = string.Format(Translator.LiveTiles_EventsTodayFormat, dayEvents.Count);

        if (upcoming.Count == 0)
        {
            var empty = dayNumber + dayName + TileText(Translator.LiveTiles_NoMoreEventsToday, "caption");
            return Tile(empty, empty, empty);
        }

        var next = upcoming.FirstOrDefault(static item => !item.IsAllDay) ?? upcoming[0];
        var medium = dayNumber + dayName + TileText(next.Title, "base") + TileText($"{FormatStart(next, day)} · {count}", "captionSubtle");
        var wide =
            "<group><subgroup hint-weight=\"30\">" + dayNumber + dayName + "</subgroup><subgroup>" +
            string.Concat(upcoming.Take(2).Select(item => TileText(item.Title, "base") + TileText(FormatRange(item, day), "captionSubtle"))) +
            "</subgroup></group>";
        var large = dayNumber + TileText(day.ToString("D", CultureInfo.CurrentCulture), "captionSubtle") +
            string.Concat(upcoming.Take(4).Select(item => TileText(item.Title, "base") + TileText(FormatRange(item, day), "captionSubtle")));

        return Tile(medium, wide, large);
    }

    private static string CreateTasksTile(WidgetTasksSection tasks, bool showDetails)
    {
        var header = TileText(Translator.ToDoPage_MyDay, "base") + TileText(tasks.ProgressText, "captionSubtle");

        if (!showDetails || tasks.Items.Count == 0)
        {
            var left = header + TileText(string.Format(Translator.LiveTiles_TasksLeftFormat, tasks.Total - tasks.Completed), "caption");
            return Tile(left, left, left);
        }

        var medium = header + TileText(tasks.Items[0].Title, "caption");
        var wide = header + string.Concat(tasks.Items.Take(3).Select(static task => TileText(task.Title, "captionSubtle")));
        var large = header + string.Concat(tasks.Items.Take(5).Select(static task => TileText(task.Title, "caption")));
        return Tile(medium, wide, large);
    }

    private static string FormatStart(WidgetEventItem item, DateTime day)
    {
        var start = item.IsAllDay ? item.TimeText : item.Start.ToString("t", CultureInfo.CurrentCulture);
        return item.Start.Date > day.Date
            ? $"{Translator.ToDoPage_DuePresetTomorrow} {start}"
            : start;
    }

    private static string FormatRange(WidgetEventItem item, DateTime day)
        => item.IsAllDay
            ? FormatStart(item, day)
            : $"{FormatStart(item, day)} – {item.End.ToString("t", CultureInfo.CurrentCulture)}";

    private static string Tile(string medium, string wide, string large)
    {
        var builder = new StringBuilder("<tile><visual branding=\"name\">");
        builder.Append("<binding template=\"TileMedium\">").Append(medium).Append("</binding>");
        builder.Append("<binding template=\"TileWide\">").Append(wide).Append("</binding>");
        builder.Append("<binding template=\"TileLarge\">").Append(large).Append("</binding>");
        return builder.Append("</visual></tile>").ToString();
    }

    private static string TileText(string value, string style)
    {
        var text = EscapeTileText(value);
        return string.IsNullOrWhiteSpace(text)
            ? string.Empty
            : $"<text hint-style=\"{style}\" hint-wrap=\"false\">{text}</text>";
    }

    /// <summary>
    /// Escapes the text for XML, drops characters XML forbids (including a surrogate left alone by a preview cut
    /// mid-emoji), turns line breaks and other control characters into spaces, and stops at a length that keeps the
    /// fullest tile well under the tile payload limit even in multi-byte scripts.
    /// </summary>
    private static string EscapeTileText(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var builder = new StringBuilder(Math.Min(value.Length, MaximumTileTextLength) + 8);
        for (var i = 0; i < value.Length && builder.Length < MaximumTileTextLength; i++)
        {
            var character = value[i];

            if (char.IsHighSurrogate(character))
            {
                if (i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                {
                    if (builder.Length + 2 > MaximumTileTextLength)
                        break;

                    builder.Append(character).Append(value[i + 1]);
                    i++;
                }

                continue;
            }

            if (char.IsLowSurrogate(character))
                continue;

            if (char.IsControl(character))
            {
                builder.Append(' ');
                continue;
            }

            if (!global::System.Xml.XmlConvert.IsXmlChar(character))
                continue;

            switch (character)
            {
                case '&': builder.Append("&amp;"); break;
                case '<': builder.Append("&lt;"); break;
                case '>': builder.Append("&gt;"); break;
                case '"': builder.Append("&quot;"); break;
                case '\'': builder.Append("&apos;"); break;
                default: builder.Append(character); break;
            }
        }

        return builder.ToString();
    }

    // Built from markup on purpose, as the badge is: node casts are not projected under Native AOT.
    private static XmlDocument LoadTileXml(string xml)
    {
        var document = new XmlDocument();
        document.LoadXml(xml);
        return document;
    }

    private sealed record TileContent(string Tag, string Xml, DateTimeOffset Expires, ScheduledTileFrame? Scheduled);

    private sealed record ScheduledTileFrame(string Xml, DateTimeOffset DeliveryTime);
}
