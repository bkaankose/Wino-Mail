using Android.App;
using Android.Content;
using AndroidX.Core.App;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;

namespace Wino.Platform.Android.Notifications;

/// <summary>
/// Wakes the app when a snoozed conversation comes back, the way <see cref="AndroidReminderScheduler"/> wakes it for
/// calendar reminders, so the notification also shows while Wino is closed (Windows MailSnoozeToastScheduler). One
/// AlarmManager alarm stands for the next wake time; every wake shows the notifications for the snoozes that came due
/// since the last handled time, which is kept in a private SharedPreferences file so no notification shows twice.
/// The alarm stays set while the app runs, because the snooze service's own timer and the alarm share that record.
/// </summary>
public sealed class AndroidMailSnoozeScheduler(Context context, Type alarmReceiverType, IMailSnoozeService snoozeService,
    AndroidNotificationBuilder notificationBuilder, IMessenger messenger) : IRecipient<MailSnoozeChanged>
{
    public const string ActionSnoozeAlarm = "com.winomail.android.action.MAIL_SNOOZE_ALARM";

    private const int AlarmRequestCode = 1;
    private const string FileName = "wino_mail_snooze";
    private const string HandledUntilKey = "handled_until_utc_ticks";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _isStarted;

    private ISharedPreferences Preferences => context.GetSharedPreferences(FileName, FileCreationMode.Private)!;

    /// <summary>Loads the snoozes, shows the ones that came due while the app was closed and sets the alarm.</summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _isStarted, 1) == 0)
            messenger.Register<MailSnoozeChanged>(this);

        try
        {
            await snoozeService.InitializeAsync().ConfigureAwait(false);
            // Conversations moved or deleted on another device while Wino was closed leave no Back from snooze entry.
            await snoozeService.RemoveOrphansAsync().ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "Could not load the snoozed conversations.");
        }

        await WakeAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Receive(MailSnoozeChanged message)
        => _ = message.Reason == MailSnoozeChangeReason.Woke ? WakeCoreAsync(message.Rows, CancellationToken.None) : ScheduleNextAsync();

    /// <summary>Shows the snoozes that came due since the last handled time, then sets the alarm for the next one.</summary>
    public Task<int> WakeAsync(CancellationToken cancellationToken = default) => WakeCoreAsync(Array.Empty<MailSnooze>(), cancellationToken);

    /// <param name="woken">
    /// Rows a wake message reported. A follow-up is created already due, at or before the last handled time, so the
    /// handled window never contains it; it is shown from here instead.
    /// </param>
    private async Task<int> WakeCoreAsync(IReadOnlyList<MailSnooze> woken, CancellationToken cancellationToken)
    {
        var shown = 0;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var nowUtc = DateTime.UtcNow;
            // A first run has nothing to catch up: snoozes before it were never this record's to show.
            var fromUtc = HandledUntilUtc ?? nowUtc;
            var due = woken.Where(row => row.Kind == MailSnoozeKind.FollowUp && Utc(row.SnoozedUntilUtc) <= fromUtc).ToList();
            if (nowUtc > fromUtc)
            {
                var snoozes = await snoozeService.GetAllAsync().ConfigureAwait(false);
                due.AddRange(snoozes.Where(row => Utc(row.SnoozedUntilUtc) > fromUtc && Utc(row.SnoozedUntilUtc) <= nowUtc).OrderBy(row => row.SnoozedUntilUtc));
            }
            foreach (var snooze in due)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await snoozeService.GetRepresentativeMailIdAsync(snooze).ConfigureAwait(false) is not { } mailUniqueId) continue;
                if (await notificationBuilder.CreateMailSnoozeNotificationAsync(mailUniqueId, snooze.Kind == MailSnoozeKind.FollowUp).ConfigureAwait(false)) shown++;
            }
            RecordHandled(nowUtc);
            await ScheduleNextCoreAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "Could not show the snooze notifications.");
        }
        finally
        {
            _gate.Release();
        }
        return shown;
    }

    /// <summary>Sets the alarm for the next snooze time after now, or cancels it when nothing is snoozed.</summary>
    public async Task ScheduleNextAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (HandledUntilUtc is null) RecordHandled(DateTime.UtcNow);
            await ScheduleNextCoreAsync().ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Serilog.Log.Warning(error, "Could not set the snooze alarm.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ScheduleNextCoreAsync()
    {
        var nowUtc = DateTime.UtcNow;
        var snoozes = await snoozeService.GetAllAsync().ConfigureAwait(false);
        var upcoming = snoozes.Select(row => Utc(row.SnoozedUntilUtc)).Where(until => until > nowUtc).ToList();

        if (context.GetSystemService(Context.AlarmService) is not AlarmManager manager) return;
        var operation = CreateOperation();
        if (upcoming.Count == 0)
        {
            manager.Cancel(operation);
            return;
        }

        var wakeUtc = upcoming.Min();
        var atMillis = new DateTimeOffset(wakeUtc).ToUnixTimeMilliseconds();
        var exact = AlarmManagerCompat.CanScheduleExactAlarms(manager);
        if (exact) AlarmManagerCompat.SetExactAndAllowWhileIdle(manager, (int)AlarmType.RtcWakeup, atMillis, operation);
        else AlarmManagerCompat.SetAndAllowWhileIdle(manager, (int)AlarmType.RtcWakeup, atMillis, operation);
        Serilog.Log.Information("Snooze alarm set for {Wake} UTC ({Kind}).", wakeUtc, exact ? "exact" : "inexact");
    }

    private DateTime? HandledUntilUtc
    {
        get
        {
            var ticks = Preferences.GetLong(HandledUntilKey, 0);
            return ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc) : null;
        }
    }

    private void RecordHandled(DateTime untilUtc)
    {
        using var editor = Preferences.Edit()!;
        editor.PutLong(HandledUntilKey, untilUtc.Ticks);
        editor.Apply();
    }

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private PendingIntent CreateOperation()
    {
        var intent = new Intent(context, Java.Lang.Class.FromType(alarmReceiverType));
        intent.SetAction(ActionSnoozeAlarm);
        return PendingIntent.GetBroadcast(context, AlarmRequestCode, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }
}
