using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Serilog;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Windows.UI.StartScreen;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Badges;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Notifications;
using Wino.Mail.Controls.ContactPicture;
using Wino.Mail.WinUI.Activation;
using Wino.NotificationHost.Contracts;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.WinUI.Helpers;
using Wino.Platform.Windows.Helpers;
using Wino.Platform.Windows.Services;
using Wino.Services.Interfaces;

namespace Wino.Mail.WinUI.Services;

public class NotificationBuilder : INotificationBuilder
{
    private const string NotificationIconRootUri = "ms-appx:///Assets/NotificationIcons/";
    private const string ProviderIconRootUri = "ms-appx:///Assets/Providers/";
    private const string InitialsAvatarFolderName = "notification-avatars";
    private const int InitialsAvatarPixelSize = 96;
    private static readonly Uri DefaultJumpListIconUri = new("ms-appx:///Assets/AppEntries/MailAssets/Square44x44Logo.altform-unplated_targetsize-32.png");
    private static int _calendarTaskbarBadgeCount;
    private static readonly SemaphoreSlim TaskbarBadgeUpdateLock = new(1, 1);

    // Every AccountUpdatedMessage asks for a rebuild, so startup fires several at once. Concurrent
    // JumpList.SaveAsync calls fail with a sharing violation; one rebuild runs at a time and requests
    // that arrive meanwhile collapse into a single follow-up rebuild.
    private static readonly SemaphoreSlim JumpListUpdateLock = new(1, 1);
    private static int _jumpListUpdatePending;
    private static readonly MailOperation[] SupportedMailNotificationActions =
    [
        MailOperation.MarkAsRead,
        MailOperation.SoftDelete,
        MailOperation.MoveToJunk,
        MailOperation.Archive,
        MailOperation.Reply,
        MailOperation.ReplyAll,
        MailOperation.Forward
    ];

    private readonly IAccountService _accountService;
    private readonly IFolderService _folderService;
    private readonly IUnreadBadgeService _unreadBadgeService;
    private readonly IMailService _mailService;
    private readonly IThumbnailService _thumbnailService;
    private readonly IPreferencesService _preferencesService;
    private readonly IPictureStorageService _pictureStorageService;
    private readonly INotificationHostClient _notificationHostClient;
    private readonly INotificationPolicyService _notificationPolicyService;
    private readonly IApplicationConfiguration _applicationConfiguration;
    private readonly IAppLockService _appLockService;
    private readonly ICustomNotificationSoundService _customNotificationSoundService;
    private readonly CalendarReminderToastPlan _calendarReminderToastPlan;

    public NotificationBuilder(IAccountService accountService,
                               IFolderService folderService,
                               IUnreadBadgeService unreadBadgeService,
                               IMailService mailService,
                               IThumbnailService thumbnailService,
                               IPreferencesService preferencesService,
                               IPictureStorageService pictureStorageService,
                               INotificationHostClient notificationHostClient,
                               INotificationPolicyService notificationPolicyService,
                               IApplicationConfiguration applicationConfiguration,
                               IAppLockService appLockService,
                               ICustomNotificationSoundService customNotificationSoundService,
                               CalendarReminderToastPlan calendarReminderToastPlan)
    {
        _calendarReminderToastPlan = calendarReminderToastPlan;
        _accountService = accountService;
        _folderService = folderService;
        _unreadBadgeService = unreadBadgeService;
        _mailService = mailService;
        _thumbnailService = thumbnailService;
        _preferencesService = preferencesService;
        _pictureStorageService = pictureStorageService;
        _notificationHostClient = notificationHostClient;
        _notificationPolicyService = notificationPolicyService;
        _applicationConfiguration = applicationConfiguration;
        _appLockService = appLockService;
        _customNotificationSoundService = customNotificationSoundService;

        WeakReferenceMessenger.Default.Register<MailReadStatusChanged>(this, (r, msg) =>
        {
            QueueRemoveNotifications(new[] { msg.UniqueId });
        });

        WeakReferenceMessenger.Default.Register<BulkMailReadStatusChanged>(this, (r, msg) =>
        {
            QueueRemoveNotifications(msg.UniqueIds);
        });

        WeakReferenceMessenger.Default.Register<BulkMailUpdatedMessage>(this, (r, msg) =>
        {
            if (msg.Source == EntityUpdateSource.Server &&
                (msg.ChangedProperties & (MailCopyChangeFlags.IsRead | MailCopyChangeFlags.FolderId)) != 0)
            {
                _ = UpdateTaskbarIconBadgeAsync();
            }
        });
    }

    public async Task CreateNotificationsAsync(IEnumerable<MailCopy> downloadedMailItems)
    {
        try
        {
            var inboxMailItems = new List<(MailCopy MailItem, MailAccountPreferences? Preferences)>();
            var accounts = await _accountService.GetAccountsAsync();

            foreach (var item in downloadedMailItems)
            {
                var mailItem = await _mailService.GetSingleMailItemAsync(item.UniqueId);
                if (ShouldCreateMailNotification(mailItem, accounts))
                {
                    var account = accounts.FirstOrDefault(account => account.Id == mailItem.AssignedFolder.MailAccountId);
                    inboxMailItems.Add((mailItem, account?.Preferences));
                }
            }

            if (inboxMailItems.Count == 0)
                return;

            // Hidden-content accounts never join the aggregate summary; they are announced by count only.
            var visibleMailItems = inboxMailItems
                .Where(item => !NotificationSettingsResolver.HidesNotificationContent(item.Preferences))
                .ToList();
            var hiddenMailGroups = inboxMailItems
                .Where(item => NotificationSettingsResolver.HidesNotificationContent(item.Preferences))
                .GroupBy(item => item.Preferences?.AccountId ?? Guid.Empty)
                .ToList();

            var mailCount = visibleMailItems.Count;

            if (mailCount > 3)
            {
                var builder = CreateBuilder();
                builder.AddText(Translator.Notifications_MultipleNotificationsTitle);
                builder.AddText(string.Format(Translator.Notifications_MultipleNotificationsMessage, mailCount));
                builder.AddArgument(Constants.ToastModeKey, Constants.ToastModeMail);
                builder.AddButton(CreateDismissButton());
                SetSound(builder, NotificationSettingsResolver.ResolveMail(_preferencesService, null).Sound);

                await ShowNotificationAsync(NotificationHostApplication.Mail, builder);
            }
            else
            {
                foreach (var (mailItem, accountPreferences) in visibleMailItems)
                {
                    await CreateSingleNotificationAsync(mailItem, accountPreferences);
                }
            }

            foreach (var hiddenMailGroup in hiddenMailGroups)
            {
                var hiddenItems = hiddenMailGroup.ToList();
                var (firstMailItem, accountPreferences) = hiddenItems[0];

                if (hiddenItems.Count == 1)
                {
                    await CreateSingleNotificationAsync(firstMailItem, accountPreferences);
                }
                else
                {
                    await CreateHiddenMailSummaryNotificationAsync(hiddenItems.Count, accountPreferences);
                }
            }

            await UpdateTaskbarIconBadgeAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to create notifications.");
        }
    }

    private async Task CreateHiddenMailSummaryNotificationAsync(int mailCount, MailAccountPreferences? accountPreferences)
    {
        var settings = NotificationSettingsResolver.ResolveMail(_preferencesService, accountPreferences);
        var builder = CreateBuilder();

        builder.AddText(NotificationContentRules.HiddenMailTitle);
        builder.AddText(NotificationContentRules.ComposeHiddenMailText(mailCount));
        builder.AddArgument(Constants.ToastModeKey, Constants.ToastModeMail);
        builder.AddButton(CreateDismissButton());
        SetSound(builder, settings.Sound);

        // Unique per batch so a later batch never rewrites an earlier count.
        await ShowNotificationAsync(NotificationHostApplication.Mail, builder, $"hidden-{Guid.NewGuid():N}", accountPreferences);
    }

    public async Task CreateTestNotificationsAsync(IEnumerable<MailCopy> mailItems)
    {
        try
        {
            foreach (var mailItem in mailItems)
            {
                await CreateSingleNotificationAsync(mailItem);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to create test notifications.");
        }
    }

    /// <summary>
    /// Snapshot the currently displayed taskbar badge was built from. Launch routing reads this
    /// instead of counting again, so the number on the icon and the folder Wino opens always match.
    /// </summary>
    public static UnreadBadgeSnapshot LastSnapshot { get; private set; }

    public async Task UpdateTaskbarIconBadgeAsync()
    {
        await TaskbarBadgeUpdateLock.WaitAsync().ConfigureAwait(false);

        try
        {
            var snapshot = await _unreadBadgeService.GetSnapshotAsync().ConfigureAwait(false);
            var totalUnreadCount = snapshot.TaskbarUnreadCount;

            LastSnapshot = snapshot;

            // Once per cycle, from the same snapshot, so the tray dot and the taskbar badge agree.
            WeakReferenceMessenger.Default.Send(new TrayUnreadIndicatorChanged(snapshot.IsTrayIconIndicatorVisible));

            UpdateBadge(AppEntryConstants.MailApplicationId, totalUnreadCount > 0 ? totalUnreadCount : null);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error while updating taskbar badge.");
        }
        finally
        {
            TaskbarBadgeUpdateLock.Release();
        }
    }

    public async Task UpdateJumpListOptionsAsync()
    {
        Interlocked.Exchange(ref _jumpListUpdatePending, 1);

        if (!await JumpListUpdateLock.WaitAsync(0))
            return;

        try
        {
            while (Interlocked.Exchange(ref _jumpListUpdatePending, 0) == 1)
            {
                await RebuildJumpListAsync();
            }
        }
        finally
        {
            JumpListUpdateLock.Release();
        }

        // A request that arrived between the last check and the release would otherwise be lost.
        if (Volatile.Read(ref _jumpListUpdatePending) == 1)
            await UpdateJumpListOptionsAsync();
    }

    private async Task RebuildJumpListAsync()
    {
        try
        {
            if (!JumpList.IsSupported())
                return;

            var jumpList = await JumpList.LoadCurrentAsync();

            await ApplyRemovedJumpListItemsAsync(jumpList.Items.Where(item => item.RemovedByUser));

            jumpList.SystemGroupKind = JumpListSystemGroupKind.None;
            jumpList.Items.Clear();

            var accounts = await _accountService.GetAccountsAsync();
            foreach (var account in accounts.Where(account => account.IsMailAccessGranted && account.Preferences.IsJumpListEnabled))
            {
                var folders = await _folderService.GetVisibleFoldersAsync(account.Id);
                foreach (var folder in folders.Where(folder => folder.IsSelectable && folder.IsJumpListEnabled))
                {
                    jumpList.Items.Add(CreateMailFolderJumpListItem(account, folder));
                }
            }

            await jumpList.SaveAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error while updating taskbar jump list.");
        }
    }

    public Task AddCalendarTaskbarBadgeCountAsync(int newlyDownloadedCount)
    {
        if (newlyDownloadedCount <= 0)
            return Task.CompletedTask;

        var badgeCount = Interlocked.Add(ref _calendarTaskbarBadgeCount, newlyDownloadedCount);
        UpdateBadge(AppEntryConstants.CalendarApplicationId, badgeCount > 0 ? badgeCount : null);
        return Task.CompletedTask;
    }

    public Task ClearCalendarTaskbarBadgeAsync()
    {
        Interlocked.Exchange(ref _calendarTaskbarBadgeCount, 0);
        UpdateBadge(AppEntryConstants.CalendarApplicationId, null);
        return Task.CompletedTask;
    }

    public void RemoveNotification(Guid mailUniqueId)
    {
        QueueRemoveNotifications(new[] { mailUniqueId });
    }

    private void QueueRemoveNotifications(IEnumerable<Guid> mailUniqueIds)
    {
        var uniqueIds = mailUniqueIds?
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToList();

        if (uniqueIds == null || uniqueIds.Count == 0)
            return;

        _ = RemoveNotificationsAsync(uniqueIds);
    }

    private async Task RemoveNotificationsAsync(IReadOnlyList<Guid> mailUniqueIds)
    {
        foreach (var mailUniqueId in mailUniqueIds)
        {
            try
            {
                await _notificationHostClient
                    .RemoveByTagAsync(NotificationHostApplication.Mail, mailUniqueId.ToString())
                    .ConfigureAwait(false);
            }
            catch (ArgumentException)
            {
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to remove notification for mail {MailUniqueId}", mailUniqueId);
            }
        }
    }

    public void CreateAttentionRequiredNotification(MailAccount account)
    {
        if (account?.Preferences?.IsNotificationsEnabled != true)
            return;

        var builder = CreateBuilder();
        builder.AddText(Translator.Exception_AccountNeedsAttention_Title);
        builder.AddText(string.Format(Translator.Exception_AccountNeedsAttention_Message, account.Name));
        builder.AddArgument(Constants.ToastMailAccountIdKey, account.Id.ToString());
        builder.AddArgument(Constants.ToastModeKey, Constants.ToastModeMail);
        builder.AddButton(CreateButton(Translator.Buttons_FixAccount, "account-fix")
            .AddArgument(Constants.ToastMailAccountIdKey, account.Id.ToString())
            .AddArgument(Constants.ToastModeKey, Constants.ToastModeMail));
        builder.AddButton(CreateDismissButton());

        QueueShowNotification(NotificationHostApplication.Mail, builder, kindOverride: NotificationKind.Other);
    }

    // The Windows reader runs in-process and has no runtime that can be missing.
    public void CreateReaderRuntimeMissingNotification() { }

    public async Task CreateCalendarReminderNotificationAsync(CalendarItem calendarItem, long reminderDurationInSeconds)
    {
        if (calendarItem == null)
            return;

        var tag = CalendarReminderTags.Create(calendarItem.Id, reminderDurationInSeconds);

        // A reminder handed to Windows is shown by Windows. Only when Windows has not shown it yet (it may be up to
        // five minutes late) does Wino take the scheduled copy back and show the reminder on time itself.
        if (_calendarReminderToastPlan.IsPlannedAround(tag, DateTimeOffset.Now))
        {
            try
            {
                if (!_notificationHostClient.IsScheduled(NotificationHostApplication.Calendar, tag))
                    return;

                _notificationHostClient.RemoveScheduled(NotificationHostApplication.Calendar, tag);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not check the scheduled calendar reminder toast {Tag}; Windows shows it.", tag);
                return;
            }

            _calendarReminderToastPlan.Remove(tag);
        }

        var (builder, accountPreferences) = await BuildCalendarReminderAsync(calendarItem, reminderDurationInSeconds, DateTime.Now).ConfigureAwait(false);

        await ShowNotificationAsync(NotificationHostApplication.Calendar, builder, tag, accountPreferences).ConfigureAwait(false);
    }

    /// <summary>
    /// The reminder toast for Windows to show at <paramref name="triggerLocal"/>, or null when the notification
    /// settings or quiet hours keep it from showing then.
    /// </summary>
    internal async Task<AppNotification?> BuildScheduledCalendarReminderAsync(CalendarItem calendarItem, long reminderDurationInSeconds, DateTime triggerLocal)
    {
        // The text is written now and shown later, possibly after the start, so it names the start time only.
        var (builder, accountPreferences) = await BuildCalendarReminderAsync(calendarItem, reminderDurationInSeconds, shownAtLocal: null).ConfigureAwait(false);
        var deliveryTime = new DateTimeOffset(DateTime.SpecifyKind(triggerLocal, DateTimeKind.Local));

        if (!_notificationPolicyService.Evaluate(NotificationKind.CalendarReminder, accountPreferences, deliveryTime).ShouldDeliver)
            return null;

        var notification = builder.BuildNotification();
        notification.Tag = CalendarReminderTags.Create(calendarItem.Id, reminderDurationInSeconds);
        return notification;
    }

    private async Task<(AppNotificationBuilder Builder, MailAccountPreferences? AccountPreferences)> BuildCalendarReminderAsync(
        CalendarItem calendarItem,
        long reminderDurationInSeconds,
        DateTime? shownAtLocal)
    {
        // Resolved so the account's own calendar-reminder switch and quiet hours stance apply,
        // not just the app-wide default.
        var accountPreferences = await GetCalendarAccountPreferencesAsync(calendarItem).ConfigureAwait(false);
        var hidesContent = NotificationSettingsResolver.HidesNotificationContent(accountPreferences);
        var builder = CreateBuilder(AppNotificationScenario.Reminder);

        if (hidesContent)
        {
            builder.AddText(NotificationContentRules.HiddenCalendarReminderTitle);
            builder.AddText(NotificationContentRules.ComposeHiddenCalendarReminderText());
        }
        else
        {
            var localStart = calendarItem.GetLocalStartDate();
            builder.AddText(calendarItem.Title);
            builder.AddText(shownAtLocal is { } shownAt
                ? $"{GetCalendarReminderContext(localStart, shownAt)} - {localStart:g}"
                : $"{localStart:g}");

            if (!string.IsNullOrWhiteSpace(calendarItem.Location))
                builder.AddText(calendarItem.Location);
        }

        builder.AddArgument(Constants.ToastCalendarActionKey, Constants.ToastCalendarNavigateAction);
        builder.AddArgument(Constants.ToastCalendarItemIdKey, calendarItem.Id.ToString());
        builder.AddArgument(Constants.ToastModeKey, Constants.ToastModeCalendar);
        SetSound(builder, _preferencesService.CalendarNotificationSoundEvent);

        var allowedSnoozeMinutes = CalendarReminderSnoozeOptions.GetAllowedSnoozeMinutes(
            reminderDurationInSeconds,
            _preferencesService.DefaultReminderDurationInSeconds);

        var isReadOnly = _appLockService.AreNotificationsReadOnly;

        if (allowedSnoozeMinutes.Count > 0 && !isReadOnly)
        {
            var preferredSnoozeMinutes = _preferencesService.DefaultSnoozeDurationInMinutes;
            var defaultSnoozeMinutes = allowedSnoozeMinutes.Contains(preferredSnoozeMinutes)
                ? preferredSnoozeMinutes
                : allowedSnoozeMinutes[0];

            var selectionBox = new AppNotificationComboBox(Constants.ToastCalendarSnoozeDurationInputId)
                .SetSelectedItem(defaultSnoozeMinutes.ToString());

            foreach (var snoozeMinutes in allowedSnoozeMinutes)
            {
                selectionBox.AddItem(
                    snoozeMinutes.ToString(),
                    string.Format(Translator.CalendarReminder_SnoozeMinutesOption, snoozeMinutes));
            }

            builder.AddComboBox(selectionBox);
            builder.AddButton(CreateButton(Translator.CalendarReminder_SnoozeAction, "calendar-snooze")
                .AddArgument(Constants.ToastCalendarActionKey, Constants.ToastCalendarSnoozeAction)
                .AddArgument(Constants.ToastCalendarItemIdKey, calendarItem.Id.ToString())
                .AddArgument(Constants.ToastModeKey, Constants.ToastModeCalendar));
        }

        builder.AddButton(CreateOpenButton()
            .AddArgument(Constants.ToastCalendarActionKey, Constants.ToastCalendarNavigateAction)
            .AddArgument(Constants.ToastCalendarItemIdKey, calendarItem.Id.ToString())
            .AddArgument(Constants.ToastModeKey, Constants.ToastModeCalendar));

        // A join link would reveal the meeting, so a hidden reminder offers Open instead.
        if (!hidesContent && !isReadOnly && CalendarJoinLinkResolver.TryGetEffectiveJoinUri(calendarItem, out _))
        {
            builder.AddButton(CreateButton(Translator.CalendarEventDetails_JoinOnline, "calendar-join")
                .AddArgument(Constants.ToastCalendarActionKey, Constants.ToastCalendarJoinOnlineAction)
                .AddArgument(Constants.ToastCalendarItemIdKey, calendarItem.Id.ToString())
                .AddArgument(Constants.ToastModeKey, Constants.ToastModeCalendar));
        }

        builder.AddButton(CreateDismissButton());

        return (builder, accountPreferences);
    }

    private async Task<MailAccountPreferences?> GetCalendarAccountPreferencesAsync(CalendarItem calendarItem)
    {
        if (calendarItem.AssignedCalendar?.AccountId is not { } accountId)
            return null;

        var account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false);

        return account?.Preferences;
    }

    public Task CreateTestCalendarReminderNotificationAsync(CalendarItem calendarItem)
    {
        var reminderDurationInSeconds = Math.Max(
            _preferencesService.DefaultReminderDurationInSeconds,
            (long)TimeSpan.FromMinutes(30).TotalSeconds);

        return CreateCalendarReminderNotificationAsync(calendarItem, reminderDurationInSeconds);
    }

    public Task CreateTestPeopleNotificationAsync(AccountContact contact)
    {
        if (contact == null)
            return Task.CompletedTask;

        var builder = CreateBuilder();
        var displayName = string.IsNullOrWhiteSpace(contact.DisplayValue)
            ? Translator.Buttons_TestNotification
            : contact.DisplayValue;
        var secondaryText = contact.PrimaryEmailAddress ?? contact.PrimaryPhoneNumber;

        if (contact.ContactPictureFileId is { } pictureFileId)
        {
            builder.SetAppLogoOverride(
                _pictureStorageService.GetPictureUri(PictureKind.Contact, pictureFileId),
                AppNotificationImageCrop.Circle);
        }

        builder.AddText(displayName);
        builder.AddText(string.IsNullOrWhiteSpace(secondaryText)
            ? Translator.Buttons_TestNotification
            : secondaryText);
        builder.AddArgument(Constants.ToastModeKey, Constants.ToastModePeople);
        builder.AddButton(CreateOpenButton()
            .AddArgument(Constants.ToastModeKey, Constants.ToastModePeople));
        builder.AddButton(CreateDismissButton());
        SetSound(builder, _preferencesService.MailNotificationSoundEvent);

        return ShowNotificationAsync(NotificationHostApplication.People, builder, $"people-test-{contact.Id:N}");
    }

    public Task CreateTestTaskReminderNotificationAsync(AccountTask task)
    {
        if (task == null)
            return Task.CompletedTask;

        var builder = CreateBuilder(AppNotificationScenario.Reminder);
        var title = string.IsNullOrWhiteSpace(task.Title)
            ? Translator.Buttons_TestNotification
            : task.Title;
        var reminderText = task.DueDate is { } dueDate
            ? dueDate.ToString("D")
            : Translator.Buttons_TestNotification;

        builder.AddText(title);
        builder.AddText(reminderText);
        builder.AddArgument(Constants.ToastModeKey, Constants.ToastModeTasks);
        builder.AddButton(CreateOpenButton()
            .AddArgument(Constants.ToastModeKey, Constants.ToastModeTasks));
        builder.AddButton(CreateDismissButton());
        SetSound(builder, _preferencesService.TaskNotificationSoundEvent);

        return ShowNotificationAsync(NotificationHostApplication.Tasks, builder, $"task-test-{task.Id:N}");
    }

    public async Task CreateTaskReminderNotificationAsync(AccountTask task)
    {
        if (task == null)
            return;

        var account = await _accountService.GetAccountAsync(task.MailAccountId).ConfigureAwait(false);
        var accountPreferences = account?.Preferences;
        var builder = CreateBuilder(AppNotificationScenario.Reminder);

        if (NotificationSettingsResolver.HidesNotificationContent(accountPreferences))
        {
            builder.AddText(Translator.TaskReminder_HiddenTitle);
        }
        else
        {
            builder.AddText(string.IsNullOrWhiteSpace(task.Title) ? Translator.ToDoPage_NewTask : task.Title);
            if (task.DueDate is { } dueDate)
                builder.AddText(string.Format(Translator.ToDoPage_DueOn, dueDate.ToString("D")));
        }

        var taskId = task.Id.ToString();
        builder.AddArgument(Constants.ToastModeKey, Constants.ToastModeTasks);
        builder.AddArgument(Constants.ToastTaskIdKey, taskId);
        builder.AddArgument(Constants.ToastTaskActionKey, Constants.ToastTaskOpenAction);
        SetSound(builder, _preferencesService.TaskNotificationSoundEvent);

        if (!_appLockService.AreNotificationsReadOnly)
        {
            builder.AddButton(CreateButton(Translator.ToDoPage_MarkCompleted, "task-complete")
                .AddArgument(Constants.ToastTaskActionKey, Constants.ToastTaskCompleteAction)
                .AddArgument(Constants.ToastTaskIdKey, taskId)
                .AddArgument(Constants.ToastModeKey, Constants.ToastModeTasks));
            builder.AddButton(CreateButton(Translator.CalendarReminder_SnoozeAction, "calendar-snooze")
                .AddArgument(Constants.ToastTaskActionKey, Constants.ToastTaskSnoozeAction)
                .AddArgument(Constants.ToastTaskIdKey, taskId)
                .AddArgument(Constants.ToastModeKey, Constants.ToastModeTasks));
        }

        builder.AddButton(CreateOpenButton()
            .AddArgument(Constants.ToastTaskActionKey, Constants.ToastTaskOpenAction)
            .AddArgument(Constants.ToastTaskIdKey, taskId)
            .AddArgument(Constants.ToastModeKey, Constants.ToastModeTasks));
        builder.AddButton(CreateDismissButton());

        await ShowNotificationAsync(NotificationHostApplication.Tasks, builder, $"task-reminder-{task.Id:N}", accountPreferences).ConfigureAwait(false);
    }

    private async Task CreateSingleNotificationAsync(MailCopy mailItem, MailAccountPreferences? accountPreferences = null)
    {
        var (builder, soundFilePath) = await BuildSingleMailNotificationAsync(mailItem, accountPreferences, playsSoundFile: true);

        var isShown = await ShowNotificationAsync(NotificationHostApplication.Mail, builder, mailItem.UniqueId.ToString(), accountPreferences);

        if (isShown && soundFilePath != null)
            NotificationSoundPlayer.PlayFileWithToast(soundFilePath);
    }

    /// <summary>
    /// The toast for Windows to show when a snoozed conversation comes back, built like a new-mail toast with a
    /// Back from snooze line. Null when the mail is gone or the notification settings keep it from showing then.
    /// </summary>
    internal async Task<AppNotification?> BuildScheduledMailSnoozeAsync(Guid mailUniqueId, DateTimeOffset deliveryTime, string tag)
    {
        var mailItem = await _mailService.GetSingleMailItemAsync(mailUniqueId).ConfigureAwait(false);
        if (mailItem?.AssignedFolder == null)
            return null;

        var account = await _accountService.GetAccountAsync(mailItem.AssignedFolder.MailAccountId).ConfigureAwait(false);
        var accountPreferences = account?.Preferences;

        if (!_notificationPolicyService.Evaluate(NotificationKind.Mail, accountPreferences, deliveryTime).ShouldDeliver)
            return null;

        var (builder, _) = await BuildSingleMailNotificationAsync(mailItem, accountPreferences, playsSoundFile: false).ConfigureAwait(false);
        builder.SetAttributionText(Translator.MailListGroup_BackFromSnooze);

        var notification = builder.BuildNotification();
        notification.Tag = tag;
        return notification;
    }

    /// <summary>Tells that nobody replied to a sent message by its reminder time. Open goes to the sent message.</summary>
    public async Task CreateMailFollowUpNotificationAsync(Guid mailUniqueId, string tag)
    {
        var mailItem = await _mailService.GetSingleMailItemAsync(mailUniqueId).ConfigureAwait(false);
        if (mailItem?.AssignedFolder == null)
            return;

        var account = await _accountService.GetAccountAsync(mailItem.AssignedFolder.MailAccountId).ConfigureAwait(false);
        var accountPreferences = account?.Preferences;
        var settings = NotificationSettingsResolver.ResolveMail(_preferencesService, accountPreferences);
        if (!settings.IsEnabled)
            return;

        var builder = CreateBuilder();
        builder.AddText(Translator.MailFollowUp_NoReplyYet);

        if (NotificationSettingsResolver.HidesNotificationContent(accountPreferences) || settings.Content == MailNotificationContent.Nothing)
            builder.AddText(NotificationContentRules.ComposeHiddenMailText(1));
        else
            builder.AddText(string.IsNullOrWhiteSpace(mailItem.Subject) ? Translator.MailItemNoSubject : mailItem.Subject);

        builder.AddArgument(Constants.ToastMailUniqueIdKey, mailItem.UniqueId.ToString());
        builder.AddArgument(Constants.ToastActionKey, MailOperation.Navigate.ToString());
        builder.AddArgument(Constants.ToastModeKey, Constants.ToastModeMail);
        builder.AddButton(CreateDismissButton());
        SetSound(builder, settings.Sound);

        await ShowNotificationAsync(NotificationHostApplication.Mail, builder, tag, accountPreferences).ConfigureAwait(false);
    }

    /// <summary>
    /// Windows plays no sound file from the app's data folder on a toast (the default sound plays instead), so a rule
    /// with the user's own file mutes the toast and returns the file for the caller to play when the toast is shown.
    /// A toast that Windows shows later (<paramref name="playsSoundFile"/> false) keeps the configured sound.
    /// </summary>
    private async Task<(AppNotificationBuilder Builder, string? SoundFilePath)> BuildSingleMailNotificationAsync(MailCopy mailItem, MailAccountPreferences? accountPreferences, bool playsSoundFile)
    {
        var settings = NotificationSettingsResolver.ResolveMail(_preferencesService, accountPreferences);
        var hidesContent = NotificationSettingsResolver.HidesNotificationContent(accountPreferences);
        var builder = CreateBuilder();

        // The sender's picture identifies the sender, so it is left out when nothing may be shown.
        if (settings.Content != MailNotificationContent.Nothing)
        {
            var senderPictureUri = GetSenderPictureUri(mailItem);
            if (senderPictureUri == null)
            {
                var avatarThumbnail = await _thumbnailService.GetSenderPictureAsync(
                    mailItem.FromAddress,
                    Wino.Core.Domain.Extensions.MailConversationIdentity.AccountId(mailItem),
                    mailItem.FileId,
                    awaitLoad: true);
                senderPictureUri = avatarThumbnail == null ? null : new Uri(avatarThumbnail.AppDataUri);
            }

            senderPictureUri ??= GetInitialsAvatarUri(mailItem);

            if (senderPictureUri != null)
                builder.SetAppLogoOverride(senderPictureUri, AppNotificationImageCrop.Circle);
        }

        builder.SetTimeStamp(mailItem.CreationDate.ToLocalTime());

        if (hidesContent)
        {
            builder.AddText(NotificationContentRules.HiddenMailTitle);
            builder.AddText(NotificationContentRules.ComposeHiddenMailText(1));
        }
        else
        {
            AddMailNotificationText(builder, mailItem, settings.Content);
        }

        // The mail's id stays on a hidden toast too, so reading the mail removes it and Open navigates to it.
        builder.AddArgument(Constants.ToastMailUniqueIdKey, mailItem.UniqueId.ToString());
        builder.AddArgument(Constants.ToastActionKey, MailOperation.Navigate.ToString());
        builder.AddArgument(Constants.ToastModeKey, Constants.ToastModeMail);

        // Reply, Reply all and Forward open the message, so a hidden toast drops them.
        // A toast outlives the window, so an app with the lock on offers no action that works without unlocking.
        var (firstAction, secondAction) = GetConfiguredMailNotificationActions();
        MailOperation[] actions = _appLockService.AreNotificationsReadOnly ? [] : [firstAction, secondAction];
        foreach (var action in actions)
        {
            if (hidesContent && IsReplyAction(action))
                continue;

            builder.AddButton(CreateMailNotificationActionButton(action, mailItem.UniqueId));
        }

        builder.AddButton(CreateDismissButton());

        // A rule's sound would tell who wrote or what about on a toast that shows neither.
        if (hidesContent || settings.Content == MailNotificationContent.Nothing)
        {
            SetSound(builder, settings.Sound);
            return (builder, null);
        }

        return (builder, SetReceivedMailSound(builder, mailItem, settings.Sound, playsSoundFile));
    }

    /// <summary>
    /// Writes as much of the message onto the toast as the account's content setting allows, so a
    /// shared machine can show that mail arrived without showing who it is from or what it says.
    /// </summary>
    private static void AddMailNotificationText(AppNotificationBuilder builder, MailCopy mailItem, MailNotificationContent content)
    {
        if (content == MailNotificationContent.Nothing)
        {
            builder.AddText(Translator.Notifications_MultipleNotificationsTitle);
            return;
        }

        builder.AddText(mailItem.FromName);

        if (content == MailNotificationContent.SenderOnly)
            return;

        builder.AddText(mailItem.Subject);

        if (content == MailNotificationContent.SenderSubjectPreview)
        {
            builder.AddText(mailItem.PreviewText);
        }
    }

    private bool ShouldCreateMailNotification(MailCopy mailItem, IReadOnlyCollection<MailAccount> accounts)
    {
        var account = accounts.FirstOrDefault(account => account.Id == mailItem.AssignedFolder.MailAccountId);
        var settings = NotificationSettingsResolver.ResolveMail(_preferencesService, account?.Preferences);

        return settings.IsEnabled && NotificationContentRules.IsWithinNotificationScope(mailItem, settings);
    }

    private void UpdateBadge(string applicationId, int? badgeCount)
    {
        var badgeUpdater = BadgeUpdateManager.CreateBadgeUpdaterForApplication(applicationId);

        if (!badgeCount.HasValue || badgeCount.Value <= 0)
        {
            badgeUpdater.Clear();
            return;
        }

        // Built from markup on purpose. Under Native AOT the node returned by SelectSingleNode is not
        // projected as XmlElement, so casting it failed and silently cleared the badge in Release builds.
        var badgeXml = new XmlDocument();
        badgeXml.LoadXml($"<badge value=\"{badgeCount.Value}\"/>");

        badgeUpdater.Update(new BadgeNotification(badgeXml));
    }

    private static string GetCalendarReminderContext(DateTime localStart, DateTime nowLocal)
    {
        var delta = localStart - nowLocal;
        var absDelta = delta.Duration();

        if (absDelta < TimeSpan.FromMinutes(1))
            return delta.TotalSeconds >= 0 ? Translator.CalendarReminder_StartingNow : Translator.CalendarReminder_StartedNow;

        if (delta.TotalSeconds > 0)
        {
            if (delta.TotalHours >= 1)
            {
                var hours = Math.Max(1, (int)Math.Floor(delta.TotalHours));
                return string.Format(Translator.CalendarReminder_StartsInHours, hours);
            }

            var minutes = Math.Max(1, (int)Math.Floor(delta.TotalMinutes));
            return string.Format(Translator.CalendarReminder_StartsInMinutes, minutes);
        }

        if (absDelta.TotalHours >= 1)
        {
            var hoursAgo = Math.Max(1, (int)Math.Floor(absDelta.TotalHours));
            return string.Format(Translator.CalendarReminder_StartedHoursAgo, hoursAgo);
        }

        var minutesAgo = Math.Max(1, (int)Math.Floor(absDelta.TotalMinutes));
        return string.Format(Translator.CalendarReminder_StartedMinutesAgo, minutesAgo);
    }

    private (MailOperation FirstAction, MailOperation SecondAction) GetConfiguredMailNotificationActions()
    {
        var firstAction = ResolveMailNotificationAction(_preferencesService.FirstMailNotificationAction, MailOperation.MarkAsRead);
        var secondAction = ResolveMailNotificationAction(_preferencesService.SecondMailNotificationAction, MailOperation.SoftDelete);

        if (secondAction == firstAction)
        {
            secondAction = SupportedMailNotificationActions.First(action => action != firstAction);
        }

        return (firstAction, secondAction);
    }

    private static bool IsReplyAction(MailOperation action)
        => action is MailOperation.Reply or MailOperation.ReplyAll or MailOperation.Forward;

    private static MailOperation ResolveMailNotificationAction(MailOperation configuredAction, MailOperation fallbackAction)
        => SupportedMailNotificationActions.Contains(configuredAction) ? configuredAction : fallbackAction;

    private static AppNotificationButton CreateMailNotificationActionButton(MailOperation action, Guid mailUniqueId)
        => CreateButton(XamlHelpers.GetOperationString(action), GetMailActionIconName(action))
            .AddArgument(Constants.ToastMailUniqueIdKey, mailUniqueId.ToString())
            .AddArgument(Constants.ToastActionKey, action.ToString())
            .AddArgument(Constants.ToastModeKey, Constants.ToastModeMail);

    private static string GetMailActionIconName(MailOperation action)
        => action switch
        {
            MailOperation.Archive => "mail-archive",
            MailOperation.SoftDelete => "mail-delete",
            MailOperation.MarkAsRead => "mail-markread",
            MailOperation.MoveToJunk => "mail-junk",
            MailOperation.Reply => "mail-reply",
            MailOperation.ReplyAll => "mail-replyall",
            MailOperation.Forward => "mail-forward",
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Mail notification action has no icon.")
        };

    private static AppNotificationButton CreateOpenButton()
        => CreateButton(Translator.Buttons_Open, "open");

    /// <summary>
    /// A custom rule replaces the configured sound; a rule whose file is not on this device leaves it as it is.
    /// Returns the rule's sound file when the caller must play it, on a toast that is then muted.
    /// </summary>
    private string? SetReceivedMailSound(AppNotificationBuilder builder, MailCopy mailItem, NotificationSoundEvent configuredSound, bool playsSoundFile)
    {
        var rule = CustomNotificationSoundMatcher.Match(_customNotificationSoundService.GetRules(), mailItem.FromAddress, mailItem.Subject);

        if (playsSoundFile && rule is { Sound: null } && _customNotificationSoundService.GetSoundFilePath(rule.SoundFileName) is { } soundFilePath)
        {
            builder.MuteAudio();
            return soundFilePath;
        }

        SetSound(builder, rule?.Sound ?? configuredSound);
        return null;
    }

    private static void SetSound(AppNotificationBuilder builder, NotificationSoundEvent sound)
    {
        if (sound == NotificationSoundEvent.None)
            builder.MuteAudio();
        else
            builder.SetAudioEvent((AppNotificationSoundEvent)sound);
    }

    private static AppNotificationButton CreateDismissButton()
        => CreateButton(Translator.Buttons_Dismiss, "dismiss")
            .AddArgument(Constants.ToastDismissActionKey, bool.TrueString);

    /// <summary>
    /// Every toast button is created here. Windows switches all buttons of a toast to the icon-button
    /// style once one of them has an icon, so a button without one would render inconsistently.
    /// </summary>
    private static AppNotificationButton CreateButton(string content, string iconName)
        => new AppNotificationButton(content).SetIcon(GetNotificationIconUri(iconName));

    private static AppNotificationBuilder CreateBuilder(AppNotificationScenario scenario = AppNotificationScenario.Default)
        => new AppNotificationBuilder().SetScenario(scenario);

    /// <summary>
    /// The single gate every notification passes through. Snooze, quiet hours, the per-type switches
    /// and the per-account overrides are all resolved here so no caller can bypass one of them.
    /// Suppressed notifications are dropped rather than queued.
    /// </summary>
    private async Task<bool> ShowNotificationAsync(
        NotificationHostApplication application,
        AppNotificationBuilder builder,
        string? tag = null,
        MailAccountPreferences? accountPreferences = null,
        NotificationKind? kindOverride = null)
    {
        var decision = _notificationPolicyService.Evaluate(kindOverride ?? ToNotificationKind(application), accountPreferences, DateTimeOffset.Now);

        if (!decision.ShouldDeliver)
            return false;

        var notification = builder.BuildNotification();

        if (!string.IsNullOrWhiteSpace(tag))
        {
            notification.Tag = tag;
        }

        await _notificationHostClient.ShowAsync(application, notification).ConfigureAwait(false);
        return true;
    }

    private void QueueShowNotification(
        NotificationHostApplication application,
        AppNotificationBuilder builder,
        string? tag = null,
        MailAccountPreferences? accountPreferences = null,
        NotificationKind? kindOverride = null)
    {
        _ = ShowNotificationAsync(application, builder, tag, accountPreferences, kindOverride).ContinueWith(
            task => Log.Error(task.Exception, "Failed to dispatch {Application} notification.", application),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static NotificationKind ToNotificationKind(NotificationHostApplication application)
        => application switch
        {
            NotificationHostApplication.Mail => NotificationKind.Mail,
            NotificationHostApplication.Calendar => NotificationKind.CalendarReminder,
            NotificationHostApplication.Tasks => NotificationKind.TaskReminder,
            _ => NotificationKind.Other
        };

    private Uri? GetSenderPictureUri(MailCopy mailItem)
        => mailItem.SenderContact?.ContactPictureFileId is { } fileId
            ? _pictureStorageService.GetPictureUri(PictureKind.Contact, fileId)
            : null;

    /// <summary>
    /// Writes the sender's initials avatar to a file, because a toast logo can only be an image file.
    /// </summary>
    private Uri? GetInitialsAvatarUri(MailCopy mailItem)
    {
        var name = !string.IsNullOrWhiteSpace(mailItem.SenderContact?.Name)
            ? mailItem.SenderContact.Name
            : mailItem.FromName;
        var address = !string.IsNullOrWhiteSpace(mailItem.SenderContact?.Address)
            ? mailItem.SenderContact.Address
            : mailItem.FromAddress;

        try
        {
            var fileName = $"{ContactInitialsImageRenderer.GetCacheKey(name, address)}.png";
            var folderPath = Path.Combine(_applicationConfiguration.ApplicationDataFolderPath, InitialsAvatarFolderName);
            var filePath = Path.Combine(folderPath, fileName);

            if (!File.Exists(filePath))
            {
                Directory.CreateDirectory(folderPath);

                // Written under a unique name and moved into place, so a toast never reads a half-written file.
                var temporaryPath = Path.Combine(folderPath, $"{Guid.NewGuid():N}.tmp");
                File.WriteAllBytes(temporaryPath, ContactInitialsImageRenderer.Render(name, address, InitialsAvatarPixelSize));
                File.Move(temporaryPath, filePath, overwrite: true);
            }

            return new Uri($"ms-appdata:///local/{InitialsAvatarFolderName}/{fileName}");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to render the initials avatar for a mail notification.");
            return null;
        }
    }

    private static Uri GetNotificationIconUri(string iconName)
        => new($"{NotificationIconRootUri}{iconName}.png");

    private async Task ApplyRemovedJumpListItemsAsync(IEnumerable<JumpListItem> removedItems)
    {
        foreach (var removedItem in removedItems)
        {
            try
            {
                if (TryGetJumpListFolderId(removedItem.Arguments, out var folderId))
                {
                    await _folderService.ChangeFolderJumpListStateAsync(folderId, false);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to sync removed jump list item {Arguments}.", removedItem.Arguments);
            }
        }
    }

    private JumpListItem CreateMailFolderJumpListItem(MailAccount account, MailItemFolder folder)
    {
        var accountDisplayName = GetJumpListAccountDisplayName(account);
        var item = JumpListItem.CreateWithArguments(
            CreateMailFolderJumpListArguments(account.Id, folder.Id),
            $"{folder.ResolvedDisplayName} - {accountDisplayName}");

        item.GroupName = Translator.JumpList_QuickFoldersGroup;

        TrySetJumpListItemLogo(item, GetProviderIconUri(account));

        return item;
    }

    private static string GetJumpListAccountDisplayName(MailAccount account)
        => string.IsNullOrWhiteSpace(account.Name)
            ? account.Address
            : account.Name;

    private static string CreateMailFolderJumpListArguments(Guid accountId, Guid folderId)
    {
        var arguments = new Dictionary<string, string>
        {
            [Constants.JumpListActionKey] = Constants.JumpListOpenMailFolderAction,
            [Constants.JumpListAccountIdKey] = accountId.ToString(),
            [Constants.JumpListFolderIdKey] = folderId.ToString()
        };

        return $"{AppEntryConstants.MailLaunchArgument};{string.Join(';', arguments.Select(pair => $"{WebUtility.UrlEncode(pair.Key)}={WebUtility.UrlEncode(pair.Value)}"))}";
    }

    private static bool TryGetJumpListFolderId(string arguments, out Guid folderId)
    {
        folderId = Guid.Empty;

        var parsedArguments = NotificationArguments.Parse(arguments);

        return parsedArguments.TryGetValue(Constants.JumpListActionKey, out var action) &&
               string.Equals(action, Constants.JumpListOpenMailFolderAction, StringComparison.Ordinal) &&
               parsedArguments.TryGetValue(Constants.JumpListFolderIdKey, out var folderIdString) &&
               Guid.TryParse(folderIdString, out folderId);
    }

    private static void TrySetJumpListItemLogo(JumpListItem item, Uri providerIconUri)
    {
        if (TrySetJumpListItemLogo(item, providerIconUri, "provider"))
            return;

        TrySetJumpListItemLogo(item, DefaultJumpListIconUri, "default");
    }

    private static bool TrySetJumpListItemLogo(JumpListItem item, Uri iconUri, string iconKind)
    {
        try
        {
            item.Logo = iconUri;
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to set {IconKind} jump list icon {IconUri}.", iconKind, iconUri);
            return false;
        }
    }

    private Uri GetProviderIconUri(MailAccount account)
    {
        if (account.ProfilePictureFileId is { } fileId &&
            _pictureStorageService.GetPictureUri(PictureKind.AccountProfile, fileId) is { } profilePictureUri)
        {
            return profilePictureUri;
        }

        var iconName = account.SpecialImapProvider != SpecialImapProvider.None
            ? account.SpecialImapProvider.ToString()
            : account.ProviderType.ToString();

        return new Uri($"{ProviderIconRootUri}{iconName}.png");
    }
}
