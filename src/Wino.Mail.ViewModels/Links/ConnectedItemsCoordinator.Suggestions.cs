#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Links;
using Wino.Core.Requests.Tasks;

namespace Wino.Mail.ViewModels.Links;

/// <summary>What the account of a message can hold; a suggestion offers only what its own account can carry out.</summary>
public readonly record struct SuggestionAbilities(bool CanCreateTask, bool CanAddToCalendar);

public sealed partial class ConnectedItemsCoordinator
{
    public async Task<SuggestionAbilities> GetSuggestionAbilitiesAsync(Guid accountId)
    {
        if (accountId == Guid.Empty)
            return default;

        try
        {
            var account = await accountService.GetAccountAsync(accountId).ConfigureAwait(false);
            if (account is null)
                return default;

            var canCreateTask = account.IsTaskAccessEnabled && await GetDefaultTaskListAsync(accountId).ConfigureAwait(false) is not null;
            var canAddToCalendar = account.IsCalendarAccessEnabled && await GetDefaultWritableCalendarAsync(accountId).ConfigureAwait(false) is not null;
            return new SuggestionAbilities(canCreateTask, canAddToCalendar);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not read what account {AccountId} can hold for suggestions.", accountId);
            return default;
        }
    }

    /// <summary>
    /// Creates a task in the default list of the mail's own account, with no dialog and no message. Used for a choice
    /// the user made in a draft, once the message was sent.
    /// </summary>
    public async Task CreateTaskInDefaultListAsync(MailCopy mail, DateTime dueDate, string? title)
    {
        ArgumentNullException.ThrowIfNull(mail);

        var accountId = GetMailAccountId(mail);
        if (await GetDefaultTaskListAsync(accountId).ConfigureAwait(false) is not { } list)
            return;

        title = ResolveTitle(mail, title);
        var task = new AccountTask
        {
            Id = Guid.NewGuid(),
            MailAccountId = accountId,
            TaskListId = list.Id,
            SourceKind = list.SourceKind,
            Title = title,
            Notes = Snippet(mail.PreviewText),
            DueDate = dueDate.Date
        };

        itemLinks.ExpectLink(task.Id, CreateMailLink(mail, accountId, title, ItemLinkKind.Task, accountId));

        try
        {
            await requestDelegator.ExecuteAsync(accountId, (IRequestBase[])[new TaskActionRequest(accountId, TaskSynchronizerOperation.CreateTask, Task: task)]).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            itemLinks.DiscardPendingLinks(task.Id);
            _logger.Error(ex, "Could not queue the task chosen in a draft.");
        }
    }

    /// <summary>
    /// Creates an event in the default calendar of the mail's own account, with no page and no message. It has no
    /// attendees, so no invitation goes out.
    /// </summary>
    public async Task CreateEventInDefaultCalendarAsync(MailCopy mail, DateTime start, DateTime end, bool isAllDay, string? title, string? location)
    {
        ArgumentNullException.ThrowIfNull(mail);

        var accountId = GetMailAccountId(mail);
        if (await GetDefaultWritableCalendarAsync(accountId).ConfigureAwait(false) is not { } calendar)
            return;

        title = ResolveTitle(mail, title);
        var composeResult = new CalendarEventComposeResult
        {
            CalendarId = calendar.Id,
            AccountId = calendar.AccountId,
            Title = title,
            Location = location?.Trim() ?? string.Empty,
            HtmlNotes = ToHtmlParagraph(Snippet(mail.PreviewText)),
            StartDate = start,
            EndDate = end > start ? end : isAllDay ? start.Date.AddDays(1) : start.AddHours(1),
            IsAllDay = isAllDay,
            TimeZoneId = TimeZoneInfo.Local.Id,
            ShowAs = calendar.DefaultShowAs,
            SelectedReminders = calendar.ResolveDefaultReminder(preferencesService.DefaultReminderDurationInSeconds) is { } reminderSeconds
                ? [new Reminder { Id = Guid.NewGuid(), DurationInSeconds = reminderSeconds, ReminderType = CalendarItemReminderType.Popup }]
                : [],
            Attendees = [],
            Attachments = [],
            Recurrence = string.Empty,
            RecurrenceSummary = string.Empty,
            PendingLinks = [CreateMailLink(mail, accountId, title, ItemLinkKind.Event, calendar.AccountId)]
        };

        try
        {
            var result = await requestDelegator.ExecuteAsync(new CalendarOperationPreparationRequest(CalendarSynchronizerOperation.CreateEvent, ComposeResult: composeResult)).ConfigureAwait(false);
            if (result.Error is { } error)
                _logger.Warning(error, "The event chosen in a draft was not queued.");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not queue the event chosen in a draft.");
        }
    }

    private async Task<AccountTaskList?> GetDefaultTaskListAsync(Guid accountId)
    {
        var lists = await taskService.GetTaskListsAsync(accountId).ConfigureAwait(false) ?? [];
        return lists
            .Where(list => !list.IsReadOnly && list.MailAccountId == accountId)
            .OrderByDescending(static list => list.IsDefault)
            .ThenBy(static list => list.Title, StringComparer.CurrentCultureIgnoreCase)
            .FirstOrDefault();
    }

    private static string ResolveTitle(MailCopy mail, string? title)
        => !string.IsNullOrWhiteSpace(title) ? title.Trim()
            : string.IsNullOrWhiteSpace(mail.Subject) ? Translator.MailItemNoSubject : mail.Subject.Trim();

    private static ItemLink CreateMailLink(MailCopy mail, Guid accountId, string title, ItemLinkKind targetKind, Guid targetAccountId) => new()
    {
        SourceKind = ItemLinkKind.Mail,
        SourceAccountId = accountId,
        SourceKey = ItemLinkKeys.ForMail(mail),
        SourceTitle = title,
        SourceSubtitle = string.IsNullOrWhiteSpace(mail.FromName) ? mail.FromAddress ?? string.Empty : mail.FromName,
        TargetKind = targetKind,
        TargetAccountId = targetAccountId,
        TargetTitle = title,
        Relation = ItemLinkRelation.CreatedFrom
    };
}
