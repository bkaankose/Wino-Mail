using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using SQLite;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Core.Domain.Models.Calendar;

namespace Wino.Services;

public partial class CalendarService
{
    public Task<List<AddedCalendarSource>> GetAddedCalendarSourcesAsync()
        => Connection.Table<AddedCalendarSource>().ToListAsync();

    public Task<AddedCalendarSource> GetAddedCalendarSourceAsync(Guid accountCalendarId)
        => Connection.FindAsync<AddedCalendarSource>(accountCalendarId);

    public Task<List<CalendarItem>> GetStoredCalendarItemsAsync(Guid accountCalendarId)
        => Connection.Table<CalendarItem>().Where(item => item.CalendarId == accountCalendarId).ToListAsync();

    public async Task InsertAddedCalendarAsync(AccountCalendar accountCalendar, AddedCalendarSource source, IReadOnlyList<CalendarItemRow> events)
    {
        await Connection.RunInTransactionAsync(transaction =>
        {
            transaction.Insert(accountCalendar, typeof(AccountCalendar));
            transaction.Insert(source, typeof(AddedCalendarSource));
            InsertRows(transaction, events);
        }).ConfigureAwait(false);

        Messenger.Send(new CalendarListAdded(accountCalendar));
    }

    public async Task ApplyCalendarItemChangesAsync(CalendarItemChangeSet changes)
    {
        ArgumentNullException.ThrowIfNull(changes);

        var isRemoved = false;

        await Connection.RunInTransactionAsync(transaction =>
        {
            // The calendar was removed while the changes were prepared.
            if (changes.Source != null && transaction.Update(changes.Source, typeof(AddedCalendarSource)) == 0)
            {
                isRemoved = true;
                return;
            }

            foreach (var item in changes.Deleted)
            {
                DeleteItemDetails(transaction, item.Id);
                transaction.Execute("DELETE FROM CalendarAttachment WHERE CalendarItemId = ?", item.Id);
                transaction.Execute("DELETE FROM CalendarItem WHERE Id = ?", item.Id);
            }

            foreach (var row in changes.Updated)
            {
                DeleteItemDetails(transaction, row.Item.Id);
                transaction.Update(row.Item, typeof(CalendarItem));
                InsertDetails(transaction, row);
            }

            InsertRows(transaction, changes.Added);
        }).ConfigureAwait(false);

        if (!isRemoved)
            await NotifyChangesAsync(changes).ConfigureAwait(false);
    }

    // The calendar page reloads its period for a changed series master, so the occurrences need no message of their own.
    private async Task NotifyChangesAsync(CalendarItemChangeSet changes)
    {
        var deletedIds = changes.Deleted.Select(item => item.Id).ToHashSet();

        foreach (var item in changes.Deleted.Where(item => !item.IsRecurringChild))
            Messenger.Send(new CalendarItemDeleted(item, EntityUpdateSource.Server));

        foreach (var row in changes.Added.Where(row => !row.Item.IsRecurringChild))
            Messenger.Send(new CalendarItemAdded(row.Item, EntityUpdateSource.Server));

        foreach (var row in changes.Updated.Where(row => !row.Item.IsRecurringChild))
            Messenger.Send(new CalendarItemUpdated(row.Item, EntityUpdateSource.Server));

        var changedSeries = changes.Added.Concat(changes.Updated)
            .Select(row => row.Item)
            .Concat(changes.Deleted)
            .Select(item => item.RecurringCalendarItemId)
            .OfType<Guid>()
            .Distinct()
            .Where(id => !deletedIds.Contains(id));

        foreach (var seriesId in changedSeries)
        {
            if (await GetCalendarItemAsync(seriesId).ConfigureAwait(false) is { } master)
                Messenger.Send(new CalendarItemUpdated(master, EntityUpdateSource.Server));
        }
    }

    private static void InsertRows(SQLiteConnection transaction, IReadOnlyList<CalendarItemRow> rows)
    {
        foreach (var row in rows)
        {
            transaction.Insert(row.Item, typeof(CalendarItem));
            InsertDetails(transaction, row);
        }
    }

    private static void InsertDetails(SQLiteConnection transaction, CalendarItemRow row)
    {
        foreach (var attendee in row.Attendees)
            transaction.Insert(attendee, typeof(CalendarEventAttendee));

        foreach (var reminder in row.Reminders)
            transaction.Insert(reminder, typeof(Reminder));
    }

    private static void DeleteItemDetails(SQLiteConnection transaction, Guid calendarItemId)
    {
        transaction.Execute("DELETE FROM CalendarEventAttendee WHERE CalendarItemId = ?", calendarItemId);
        transaction.Execute("DELETE FROM Reminder WHERE CalendarItemId = ?", calendarItemId);
    }
}
