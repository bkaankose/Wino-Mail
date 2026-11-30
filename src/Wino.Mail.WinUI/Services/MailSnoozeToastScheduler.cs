using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.NotificationHost.Contracts;
using Wino.Platform.Windows.Services;

namespace Wino.Mail.WinUI.Services;

/// <summary>
/// Hands the wake time of every snoozed conversation to Windows as a scheduled toast under the Mail notification
/// identity, the way calendar reminders are planned, so the toast fires while Wino is closed. Windows shows it, so the
/// in-process wake only refreshes the lists. The plan is rebuilt at start and after every snooze change.
/// </summary>
public sealed class MailSnoozeToastScheduler : IRecipient<MailSnoozeChanged>
{
    private const string TagPrefix = "mail-snooze-";

    // Windows keeps a limited number of scheduled toasts per application; calendar reminders share the budget.
    private const int MaximumScheduledSnoozes = 100;
    private static readonly TimeSpan PlanningLead = TimeSpan.FromSeconds(10);

    private readonly IMailSnoozeService _snoozeService;
    private readonly INotificationBuilder _notificationBuilder;
    private readonly INotificationHostClient _notificationHostClient;
    private readonly IMessenger _messenger;
    private readonly ILogger _logger = Log.ForContext<MailSnoozeToastScheduler>();
    private readonly SemaphoreSlim _planLock = new(1, 1);
    private int _isStarted;
    private int _lastLoggedCount = -1;

    public MailSnoozeToastScheduler(
        IMailSnoozeService snoozeService,
        INotificationBuilder notificationBuilder,
        INotificationHostClient notificationHostClient,
        IMessenger messenger)
    {
        _snoozeService = snoozeService;
        _notificationBuilder = notificationBuilder;
        _notificationHostClient = notificationHostClient;
        _messenger = messenger;
    }

    public async Task StartAsync()
    {
        if (Interlocked.Exchange(ref _isStarted, 1) == 0)
            _messenger.Register<MailSnoozeChanged>(this);

        try
        {
            await _snoozeService.InitializeAsync().ConfigureAwait(false);

            // Conversations moved or deleted on another device while Wino was closed leave no Back from snooze entry.
            await _snoozeService.RemoveOrphansAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not load the snoozed conversations.");
        }

        await ReplanAsync().ConfigureAwait(false);
    }

    public void Receive(MailSnoozeChanged message)
    {
        // A wake changes nothing Windows has planned. A follow-up is created already due, so Windows never had it
        // planned; it is shown from here, while Wino runs.
        if (message.Reason == MailSnoozeChangeReason.Woke)
        {
            foreach (var row in message.Rows.Where(static row => row.Kind == MailSnoozeKind.FollowUp))
            {
                _ = ShowFollowUpAsync(row);
            }

            return;
        }

        _ = ReplanAsync();
    }

    private async Task ShowFollowUpAsync(MailSnooze row)
    {
        try
        {
            if (await _snoozeService.GetRepresentativeMailIdAsync(row).ConfigureAwait(false) is { } mailUniqueId)
                await _notificationBuilder.CreateMailFollowUpNotificationAsync(mailUniqueId, $"mail-followup-{row.Id:N}").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not show the no-reply notification of a follow-up.");
        }
    }

    public async Task ReplanAsync()
    {
        if (_notificationBuilder is not NotificationBuilder builder)
            return;

        await _planLock.WaitAsync().ConfigureAwait(false);

        try
        {
            var dueBefore = DateTimeOffset.Now + PlanningLead;
            var snoozes = await _snoozeService.GetAllAsync().ConfigureAwait(false);
            var upcoming = snoozes
                .Where(snooze => new DateTimeOffset(DateTime.SpecifyKind(snooze.SnoozedUntilUtc, DateTimeKind.Utc)) > dueBefore)
                .OrderBy(snooze => snooze.SnoozedUntilUtc)
                .Take(MaximumScheduledSnoozes)
                .ToList();

            // Every planned toast is replaced, so an undone or moved snooze never fires with its old time.
            foreach (var (tag, delivery) in _notificationHostClient.GetScheduled(NotificationHostApplication.Mail))
            {
                if (tag.StartsWith(TagPrefix, StringComparison.Ordinal) && delivery > dueBefore)
                    _notificationHostClient.RemoveScheduled(NotificationHostApplication.Mail, tag);
            }

            var planned = 0;
            Exception? scheduleFailure = null;
            foreach (var snooze in upcoming)
            {
                var mailUniqueId = await _snoozeService.GetRepresentativeMailIdAsync(snooze).ConfigureAwait(false);
                if (mailUniqueId is not { } uniqueId)
                    continue;

                var delivery = new DateTimeOffset(DateTime.SpecifyKind(snooze.SnoozedUntilUtc, DateTimeKind.Utc));
                var notification = await builder
                    .BuildScheduledMailSnoozeAsync(uniqueId, delivery, $"{TagPrefix}{snooze.Id:N}")
                    .ConfigureAwait(false);
                if (notification == null)
                    continue;

                try
                {
                    _notificationHostClient.Schedule(NotificationHostApplication.Mail, notification, delivery);
                    planned++;
                }
                catch (Exception ex)
                {
                    scheduleFailure ??= ex;
                }
            }

            if (scheduleFailure != null)
                _logger.Warning(scheduleFailure, "Windows refused some snooze toasts; {Planned} of {Total} were planned.", planned, upcoming.Count);

            if (planned != _lastLoggedCount)
            {
                _lastLoggedCount = planned;
                _logger.Information("Snooze toasts planned with Windows: {Planned}.", planned);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not plan snooze toasts.");
        }
        finally
        {
            _planLock.Release();
        }
    }
}
