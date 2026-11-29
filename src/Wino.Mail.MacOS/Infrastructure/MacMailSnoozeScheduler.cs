using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using UserNotifications;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Platform.Apple.Services;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// Hands the wake time of every snoozed conversation to the notification center, the way
/// <see cref="MacCalendarReminderScheduler"/> plans calendar reminders, so the notification fires while Wino is closed
/// (Windows MailSnoozeToastScheduler). The plan is rebuilt at start and after every snooze change.
/// </summary>
public sealed class MacMailSnoozeScheduler : IRecipient<MailSnoozeChanged>
{
    private const string IdentifierPrefix = "mail-snooze-";

    // Calendar reminders share the notification center's pending budget; the next ones are planned as these fire or change.
    private const int MaximumScheduledSnoozes = 20;
    private static readonly TimeSpan PlanningLead = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PendingListTimeout = TimeSpan.FromSeconds(10);

    private readonly IMailSnoozeService _snoozeService;
    private readonly AppleNotificationBuilder? _builder;
    private readonly IMessenger _messenger;
    private readonly SemaphoreSlim _planLock = new(1, 1);
    private int _isStarted;

    public MacMailSnoozeScheduler(IMailSnoozeService snoozeService, INotificationBuilder notificationBuilder, IMessenger messenger)
    {
        _snoozeService = snoozeService;
        _builder = notificationBuilder as AppleNotificationBuilder;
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
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Could not load the snoozed conversations.");
        }

        await ReplanAsync().ConfigureAwait(false);
    }

    // A wake also replans, so a snooze beyond the planned window takes the place of the one that fired.
    public void Receive(MailSnoozeChanged message) => _ = ReplanAsync();

    public async Task ReplanAsync()
    {
        if (_builder is null) return;

        await _planLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var dueAfterUtc = DateTime.UtcNow + PlanningLead;
            var snoozes = await _snoozeService.GetAllAsync().ConfigureAwait(false);
            var upcoming = snoozes
                .Where(snooze => DateTime.SpecifyKind(snooze.SnoozedUntilUtc, DateTimeKind.Utc) > dueAfterUtc)
                .OrderBy(snooze => snooze.SnoozedUntilUtc)
                .Take(MaximumScheduledSnoozes)
                .ToList();

            var wanted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var snooze in upcoming)
            {
                if (await _snoozeService.GetRepresentativeMailIdAsync(snooze).ConfigureAwait(false) is not { } mailUniqueId) continue;

                var identifier = $"{IdentifierPrefix}{snooze.Id:N}";
                var triggerLocal = DateTime.SpecifyKind(snooze.SnoozedUntilUtc, DateTimeKind.Utc).ToLocalTime();
                try
                {
                    if (await _builder.ScheduleMailSnoozeAsync(mailUniqueId, identifier, triggerLocal).ConfigureAwait(false))
                        wanted.Add(identifier);
                }
                catch (Exception exception)
                {
                    Serilog.Log.Warning(exception, "The notification center refused a snooze notification.");
                }
            }

            // An undone or moved snooze never fires with its old time: every pending request that is not wanted goes.
            var pending = await PendingSnoozesAsync().ConfigureAwait(false);
            if (pending is null)
            {
                Serilog.Log.Warning("The notification center did not list its pending requests; stale snooze notifications are not removed.");
            }
            else
            {
                var stale = pending.Where(identifier => !wanted.Contains(identifier)).ToArray();
                if (stale.Length > 0)
                    UNUserNotificationCenter.Current.RemovePendingNotificationRequests(stale);
            }

            Serilog.Log.Information("Snooze notifications planned with the notification center: {Planned}.", wanted.Count);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Could not plan snooze notifications with the notification center.");
        }
        finally
        {
            _planLock.Release();
        }
    }

    private static async Task<string[]?> PendingSnoozesAsync()
    {
        var completion = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        UNUserNotificationCenter.Current.GetPendingNotificationRequests(requests => completion.TrySetResult(requests
            .Where(request => request.Identifier.StartsWith(IdentifierPrefix, StringComparison.Ordinal))
            .Select(request => request.Identifier)
            .ToArray()));
        var finished = await Task.WhenAny(completion.Task, Task.Delay(PendingListTimeout)).ConfigureAwait(false);
        return finished == completion.Task ? await completion.Task.ConfigureAwait(false) : null;
    }
}
