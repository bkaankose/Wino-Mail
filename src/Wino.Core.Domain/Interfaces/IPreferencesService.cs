using System;
using System.Collections.Generic;
using System.ComponentModel;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Reader;
using Wino.Core.Domain.Models.Tasks;

namespace Wino.Core.Domain.Interfaces;

public interface IPreferencesService : INotifyPropertyChanged
{
    /// <summary>
    /// When any of the preferences are changed.
    /// </summary>
    event EventHandler<string> PreferenceChanged;

    #region Common

    /// <summary>
    /// Setting: Whether logs are enabled or not.
    /// </summary>
    bool IsLoggingEnabled { get; set; }

    /// <summary>
    /// Setting: Display language for the application.
    /// </summary>
    AppLanguage CurrentLanguage { get; set; }

    /// <summary>
    /// Diagnostic ID for the application.
    /// Changes per-install.
    /// </summary>
    string DiagnosticId { get; set; }

    /// <summary>
    /// Setting: Whether Microsoft Store update notifications should be shown.
    /// </summary>
    bool IsStoreUpdateNotificationsEnabled { get; set; }

    /// <summary>
    /// Setting: App modes the user removed from the mode switcher. A mode no account provides
    /// is hidden regardless; this only covers modes the accounts would otherwise offer.
    /// </summary>
    IReadOnlyCollection<WinoApplicationMode> HiddenApplicationModes { get; set; }

    void SetApplicationModeHidden(WinoApplicationMode mode, bool isHidden);

    /// <summary>
    /// Setting: Whether the system tray icon should be created while the shell is available.
    /// </summary>
    bool IsSystemTrayIconEnabled { get; set; }

    /// <summary>
    /// Setting: Whether the tray companion flyout is enabled.
    /// </summary>
    bool IsCompanionEnabled { get; set; }

    /// <summary>
    /// Setting: Which unread messages are shown in the companion flyout.
    /// </summary>
    CompanionUnreadMessageBehavior CompanionUnreadMessageBehavior { get; set; }

    /// <summary>
    /// Setting: Which tasks are shown in the companion flyout: My Day, or open tasks due today or overdue.
    /// </summary>
    CompanionTaskBehavior CompanionTaskBehavior { get; set; }

    /// <summary>
    /// Setting: Show open tasks with a due date on the calendar.
    /// </summary>
    bool ShowTasksInCalendar { get; set; }

    /// <summary>
    /// Accounts whose last task list on this device the user deleted, so To Do does not create a replacement.
    /// Comma-separated account ids.
    /// </summary>
    string DeletedLocalTaskListAccountIds { get; set; }

    /// <summary>
    /// Setting: Whether calendar events are shown in the companion flyout.
    /// </summary>
    bool ShowCalendarInCompanion { get; set; }

    /// <summary>
    /// Setting: Whether unread messages are shown in the companion flyout.
    /// </summary>
    bool ShowUnreadMailInCompanion { get; set; }

    /// <summary>
    /// Setting: Whether tasks are shown in the companion flyout.
    /// </summary>
    bool ShowTasksInCompanion { get; set; }

    /// <summary>
    /// Setting: Whether favorite contacts are shown in the companion flyout.
    /// </summary>
    bool ShowFavoriteContactsInCompanion { get; set; }

    /// <summary>
    /// Setting: Whether the companion flyout can be toggled with a system-wide hot key.
    /// </summary>
    bool IsCompanionHotKeyEnabled { get; set; }

    /// <summary>
    /// Setting: The non-modifier key used by the companion system-wide hot key.
    /// </summary>
    string CompanionHotKeyKey { get; set; }

    /// <summary>
    /// Setting: The modifiers used by the companion system-wide hot key.
    /// </summary>
    ModifierKeys CompanionHotKeyModifiers { get; set; }

    /// <summary>
    /// Setting: Whether voice control is on. Off turns off its global shortcut and its in-app button.
    /// </summary>
    bool IsVoiceControlEnabled { get; set; }

    /// <summary>
    /// Setting: Whether Wino's local AI features (on-device models, attachment content checks) are on. Default on.
    /// </summary>
    bool IsLocalAiEnabled { get; set; }

    /// <summary>
    /// Setting: Whether Wino may use the operating system's own text model. Default on; it has an effect only where the
    /// model is available.
    /// </summary>
    bool IsDeviceAiEnabled { get; set; }

    /// <summary>
    /// Setting: Whether the reader shows a one-line summary made by the operating system's text model.
    /// </summary>
    bool IsDeviceSummaryEnabled { get; set; }

    /// <summary>
    /// Setting: The user asked not to see the tip about the missing model again.
    /// </summary>
    bool IsDeviceAiTipHidden { get; set; }

    /// <summary>
    /// Setting: Whether a voice plan runs as soon as it is planned, without Yes. Risky steps (large or permanent
    /// deletes, emptying a folder, large archives) still ask.
    /// </summary>
    bool IsVoiceAutoConfirmEnabled { get; set; }

    /// <summary>
    /// Setting: Whether the voice bubble opens with a system-wide hot key.
    /// </summary>
    bool IsVoiceHotKeyEnabled { get; set; }

    /// <summary>
    /// Setting: The non-modifier key of the voice bubble hot key.
    /// </summary>
    string VoiceHotKeyKey { get; set; }

    /// <summary>
    /// Setting: The modifiers of the voice bubble hot key.
    /// </summary>
    ModifierKeys VoiceHotKeyModifiers { get; set; }

    /// <summary>
    /// Setting: Whether the command palette opens with its shortcut. Default on.
    /// </summary>
    bool IsCommandPaletteEnabled { get; set; }

    /// <summary>
    /// Setting: The key of the command palette shortcut. Empty uses the default gesture.
    /// </summary>
    string CommandPaletteHotKeyKey { get; set; }

    /// <summary>
    /// Setting: The modifiers of the command palette shortcut. Read only when <see cref="CommandPaletteHotKeyKey"/> is set.
    /// </summary>
    ModifierKeys CommandPaletteHotKeyModifiers { get; set; }

    /// <summary>
    /// Setting: Whether the system-wide shortcut that opens Wino Assistant for typing is registered.
    /// </summary>
    bool IsVoiceTextHotKeyEnabled { get; set; }

    /// <summary>
    /// Setting: The key of the shortcut that opens Wino Assistant for typing.
    /// </summary>
    string VoiceTextHotKeyKey { get; set; }

    /// <summary>
    /// Setting: The modifiers of the shortcut that opens Wino Assistant for typing.
    /// </summary>
    ModifierKeys VoiceTextHotKeyModifiers { get; set; }

    /// <summary>
    /// Setting: Where the voice bubble opens on the screen.
    /// </summary>
    VoiceBubblePosition VoiceBubblePosition { get; set; }

    /// <summary>
    /// Setting: The platform id of the microphone voice control listens with. Empty follows the system default.
    /// </summary>
    string VoiceMicrophoneDeviceId { get; set; }

    /// <summary>
    /// Setting: The snooze currently in effect, or <see cref="NotificationSnoozePreset.None"/> when
    /// notifications are delivering. Persisted rather than held in memory so the choice survives a
    /// restart, and so the companion flyout and the shell agree on it without either owning the state.
    /// </summary>
    NotificationSnoozePreset NotificationSnoozePreset { get; set; }

    /// <summary>
    /// Setting: When the current snooze ends, in UTC ticks. Zero means the snooze runs until it is
    /// turned back on. Stored as ticks because the configuration layer round-trips values through
    /// <see cref="System.Convert.ChangeType(object, System.Type)"/>, which cannot handle
    /// <see cref="System.DateTimeOffset"/> and is culture-sensitive for <see cref="System.DateTime"/>.
    /// </summary>
    long NotificationSnoozeUntilUtcTicks { get; set; }

    /// <summary>
    /// Setting: The last snooze duration the user chose. Seeds the snooze when it is turned on
    /// without picking a duration first.
    /// </summary>
    NotificationSnoozePreset LastUsedSnoozePreset { get; set; }

    /// <summary>
    /// Setting: Whether notifications are held on a daily schedule.
    /// </summary>
    bool AreQuietHoursEnabled { get; set; }

    /// <summary>
    /// Setting: Time of day quiet hours begin.
    /// </summary>
    TimeSpan QuietHoursStart { get; set; }

    /// <summary>
    /// Setting: Time of day quiet hours end. Earlier than the start time means the window spans midnight.
    /// </summary>
    TimeSpan QuietHoursEnd { get; set; }

    /// <summary>
    /// Setting: Days the quiet hours schedule runs on.
    /// </summary>
    QuietHoursDays QuietHoursDays { get; set; }

    /// <summary>
    /// Setting: Whether notifications are held while a full-screen app or a screen share is active.
    /// </summary>
    bool SnoozeWhilePresenting { get; set; }

    /// <summary>
    /// Setting: Whether new mail raises a notification at all.
    /// </summary>
    bool AreNewMailNotificationsEnabled { get; set; }

    /// <summary>
    /// Setting: Which folders raise a notification when new mail arrives.
    /// </summary>
    MailNotificationScope MailNotificationScope { get; set; }

    /// <summary>
    /// Setting: Whether new mail in shared mailboxes and in folders other users share raises a notification.
    /// </summary>
    bool MailNotificationIncludeSharedMailboxes { get; set; }

    /// <summary>
    /// Setting: How much of a message is shown on its notification.
    /// </summary>
    MailNotificationContent MailNotificationContent { get; set; }

    /// <summary>
    /// Setting: Whether calendar events raise reminder notifications.
    /// </summary>
    bool AreCalendarRemindersEnabled { get; set; }

    /// <summary>
    /// Setting: Whether tasks raise reminder notifications.
    /// </summary>
    bool AreTaskRemindersEnabled { get; set; }

    /// <summary>
    /// Setting: When a task reminder is raised relative to its due time.
    /// </summary>
    TaskReminderTiming TaskReminderTiming { get; set; }

    /// <summary>
    /// Setting: Default snooze duration in minutes for task reminder notifications.
    /// </summary>
    int TaskReminderSnoozeMinutes { get; set; }

    /// <summary>
    /// Setting: System sound played for task reminder notifications.
    /// </summary>
    NotificationSoundEvent TaskNotificationSoundEvent { get; set; }

    /// <summary>
    /// Setting: What Wino should do when the shell window is closed.
    /// </summary>
    AppCloseBehavior AppCloseBehavior { get; set; }

    /// <summary>
    /// Serializes the current syncable preferences snapshot.
    /// </summary>
    string ExportPreferences();

    /// <summary>
    /// Deserializes and applies a preferences snapshot.
    /// Returns the applied and failed property counts.
    /// </summary>
    (int appliedCount, int failedCount) ImportPreferences(string settingsJson);

    #endregion

    #region Mail

    /// <summary>
    /// Setting: Monochrome or colorful WinoIcons font. Defaults to monochrome.
    /// </summary>
    WinoIconStyle IconStyle { get; set; }

    /// <summary>
    /// Setting: Flat layout on Windows. Removes the rounded corners, gaps and shadows of the mail list,
    /// reading pane and composer cards and draws thin lines between the panes instead. Default off.
    /// </summary>
    bool IsFlatLayoutEnabled { get; set; }

    /// <summary>
    /// Setting: How the app mode switcher marks the selected mode. Defaults to the underline.
    /// </summary>
    ModeSwitcherStyle ModeSwitcherStyle { get; set; }

    /// <summary>
    /// Setting: How the Mail navigation pane shows accounts and their folders. Defaults to one account at a time.
    /// </summary>
    MailFolderNavigationStyle MailFolderNavigationStyle { get; set; }

    /// <summary>
    /// Setting: Preferred time format for mail list and reader display.
    /// </summary>
    TimeFormatPreference MailTimeFormatPreference { get; set; }

    /// <summary>
    /// Setting: Interval in minutes for background email synchronization.
    /// </summary>
    int EmailSyncIntervalMinutes { get; set; }

    /// <summary>
    /// Setting: How mailbox changes reach the app, chosen once for the whole app on desktop. Reads
    /// <see cref="SyncMethod.Relay"/> when nothing is stored. Platforms without the choice always read Relay.
    /// </summary>
    SyncMethod SyncMethod { get; set; }

    /// <summary>
    /// True once a sync method has been stored. An install that already has accounts but no stored value was
    /// upgraded from a version without the relay; that is what triggers the Windows introduction window.
    /// </summary>
    bool IsSyncMethodConfigured { get; }

    /// <summary>
    /// Setting: Whether sending drafts should be held briefly so it can be undone.
    /// </summary>
    bool IsUndoSendingDraftsEnabled { get; set; }

    /// <summary>
    /// Setting: How many seconds sending drafts is held before synchronizers execute it.
    /// </summary>
    int UndoSendingDraftsIntervalInSeconds { get; set; }

    /// <summary>
    /// Setting: Whether deleting mails should be held briefly so it can be undone.
    /// </summary>
    bool IsUndoDeletingMailsEnabled { get; set; }

    /// <summary>
    /// Setting: How many seconds deleting mails is held before synchronizers execute it.
    /// </summary>
    int UndoDeletingMailsIntervalInSeconds { get; set; }

    /// <summary>
    /// Setting: For changing the mail display container mode.
    /// </summary>
    MailListDisplayMode MailItemDisplayMode { get; set; }

    /// <summary>Setting: the mail list sorting the user chose last. It stays for every folder and after a restart (issue 1312).</summary>
    SortingOptionType MailListSortingOption { get; set; }

    /// <summary>Setting: interface scale in percent (100 = the monitor's own scale).</summary>
    int UiScalePercent { get; set; }

    /// <summary>True once the mail list density has been written; a platform default applies until then.</summary>
    bool IsMailItemDisplayModeChosen { get; }

    /// <summary>
    /// Setting: Show account menu items in a compact, single-line layout.
    /// </summary>
    bool IsCompactAccountMenuItemEnabled { get; set; }

    /// <summary>
    /// Setting: Show locally ignored Daily Briefing items for review.
    /// </summary>
    bool IsDailyBriefingShowingIgnored { get; set; }

    /// <summary>
    /// Setting: Offer the Agenda side pane in Mail. On by default; the pane also needs the Calendar mode to be available.
    /// </summary>
    bool IsAgendaPaneEnabled { get; set; }

    /// <summary>
    /// Setting: Marking the item as read preference mode.
    /// </summary>
    MailMarkAsOption MarkAsPreference { get; set; }

    /// <summary>
    /// Setting: How many seconds should be waited on rendering page to mark item as read.
    /// </summary>
    int MarkAsDelay { get; set; }

    /// <summary>
    /// Setting: Ask confirmation from the user during permanent delete.
    /// </summary>
    bool IsHardDeleteProtectionEnabled { get; set; }

    /// <summary>
    /// Setting: Show the empty-folder command for junk/spam folders.
    /// </summary>
    bool IsShowEmptyJunkFolderEnabled { get; set; }

    /// <summary>
    /// Setting: Thread mails into conversations.
    /// </summary>
    bool IsThreadingEnabled { get; set; }

    /// <summary>
    /// Setting: Whether the newest message in a conversation should appear first.
    /// </summary>
    bool IsNewestThreadMailFirst { get; set; }

    /// <summary>
    /// Setting: Show sender pictures in mail list.
    /// </summary>
    bool IsShowSenderPicturesEnabled { get; set; }

    /// <summary>
    /// Setting: Show preview text in mail list.
    /// </summary>
    bool IsShowPreviewEnabled { get; set; }

    /// <summary>
    /// Setting: Show group headers in mail list.
    /// </summary>
    bool IsMailListGroupHeadersEnabled { get; set; }

    /// <summary>
    /// Setting: Group the date-sorted mail list by each day or by fixed day ranges.
    /// </summary>
    MailListDateGroupingType MailListDateGroupingType { get; set; }

    /// <summary>
    /// Setting: Show an unread message notice for the Other tab while viewing Focused Inbox.
    /// </summary>
    bool IsOtherInboxUnreadNoticeEnabled { get; set; }

    /// <summary>
    /// Setting: Mark unread mails as read before Wino moves them to the Trash folder.
    /// </summary>
    bool IsMarkAsReadOnMoveToTrashEnabled { get; set; }

    /// <summary>
    /// Setting: What remote content messages may load when no sender rule applies.
    /// </summary>
    RemoteContentMode RemoteContentMode { get; set; }

    /// <summary>
    /// Setting: Load everything from senders stored in the account's contacts.
    /// </summary>
    bool LoadRemoteContentFromContacts { get; set; }

    /// <summary>
    /// Setting: Load everything from addresses the account has sent mail to.
    /// </summary>
    bool LoadRemoteContentFromRecipients { get; set; }

    /// <summary>
    /// Setting: Remove known tracking parameters from links before they open.
    /// </summary>
    bool StripLinkTrackingParameters { get; set; }

    /// <summary>
    /// Setting: Show the destination of a link and ask before opening it.
    /// </summary>
    bool ConfirmBeforeOpeningLinks { get; set; }

    /// <summary>
    /// Setting: Show the sender's address next to their name.
    /// </summary>
    bool AlwaysShowSenderAddress { get; set; }

    /// <summary>
    /// Setting: Ask before opening attachments that can run programs.
    /// </summary>
    bool WarnBeforeOpeningExecutableAttachments { get; set; }

    /// <summary>
    /// Setting: Check received attachments with the platform's security services before opening or saving them. Windows only.
    /// </summary>
    bool CheckAttachmentsWithPlatformSecurity { get; set; }

    MailContentTheme ReaderContentTheme { get; set; }

    MailDarkModeMethod ReaderDarkModeMethod { get; set; }

    /// <summary>
    /// Setting: Set whether plaintext links should be automatically converted to clickable links.
    /// </summary>
    bool RenderPlaintextLinks { get; set; }

    /// <summary>
    /// Setting: Show quoted earlier messages and signatures in the reader folded behind a button.
    /// </summary>
    bool IsReaderFoldingEnabled { get; set; }

    /// <summary>
    /// Setting: With folding on, each earlier message of a conversation folds behind its own row instead of the whole history behind one button.
    /// </summary>
    bool IsConversationFoldingEnabled { get; set; }

    /// <summary>
    /// Setting: How each separately folded earlier message looks in the reader.
    /// </summary>
    ConversationReplyStyle ConversationReplyStyle { get; set; }

    /// <summary>
    /// Setting: Show the bookings, orders and deliveries a sender describes with structured data as cards above the message.
    /// </summary>
    bool IsActionCardsEnabled { get; set; }

    /// <summary>
    /// Setting: Ask before an action card opens the sender's web site. Wino cannot verify who sent the card.
    /// </summary>
    bool IsActionCardConfirmationEnabled { get; set; }

    /// <summary>
    /// The state the user last left an action card in; the next card opens the same way.
    /// </summary>
    bool IsActionCardExpanded { get; set; }

    /// <summary>
    /// Setting: Underline dates in messages so they can be added to the calendar or To Do.
    /// </summary>
    bool IsDateDetectionEnabled { get; set; }

    /// <summary>
    /// Gets the preferred rendering options for HTML rendering.
    /// </summary>
    MailRenderingOptions GetRenderingOptions();

    /// <summary>
    /// Setting: Whether swipe actions are enabled for mail list items.
    /// </summary>
    bool IsSwipeActionsEnabled { get; set; }

    /// <summary>
    /// Setting: Swipe mail operation when mails are swiped to right.
    /// </summary>
    MailOperation RightSwipeOperation { get; set; }

    /// <summary>
    /// Setting: Swipe mail operation when mails are swiped to left.
    /// </summary>
    MailOperation LeftSwipeOperation { get; set; }

    /// <summary>
    /// Setting: Whether hover actions on mail pointer hover is enabled or not.
    /// </summary>
    bool IsHoverActionsEnabled { get; set; }

    /// <summary>
    /// Setting: Hover action on the left when the mail is hovered over.
    /// </summary>
    MailOperation LeftHoverAction { get; set; }

    /// <summary>
    /// Setting: Hover action on the center when the mail is hovered over.
    /// </summary>
    MailOperation CenterHoverAction { get; set; }

    /// <summary>
    /// Setting: Hover action on the right when the mail is hovered over.
    /// </summary>
    MailOperation RightHoverAction { get; set; }

    /// <summary>
    /// Setting: Entrance animation played when hover actions become visible.
    /// </summary>
    MailHoverActionAnimation HoverActionAnimation { get; set; }

    /// <summary>
    /// Setting: Where hover actions are placed inside the mail row.
    /// </summary>
    MailHoverActionPosition HoverActionPosition { get; set; }

    /// <summary>
    /// Setting: Size of hover action buttons inside the mail row.
    /// </summary>
    MailHoverActionButtonSize HoverActionButtonSize { get; set; }

    /// <summary>
    /// Setting: Which entity id (merged account or folder) should be expanded automatically on startup.
    /// </summary>
    Guid? StartupEntityId { get; set; }

    /// <summary>
    /// Setting: When the whole taskbar badge belongs to a single account, open the folder holding that
    /// unread mail instead of <see cref="StartupEntityId"/>. Only affects a normal mail launch; toast,
    /// protocol, jump list and compose activations keep their explicit destination.
    /// </summary>
    bool IsTaskbarBadgeLaunchNavigationEnabled { get; set; }

    /// <summary>
    /// Setting: First action button displayed on mail toast notifications.
    /// </summary>
    MailOperation FirstMailNotificationAction { get; set; }

    /// <summary>
    /// Setting: Second action button displayed on mail toast notifications.
    /// </summary>
    MailOperation SecondMailNotificationAction { get; set; }

    /// <summary>
    /// Setting: System sound played for mail notifications.
    /// </summary>
    NotificationSoundEvent MailNotificationSoundEvent { get; set; }

    /// <summary>
    /// Setting: The ordered custom sound rules for received mail, as JSON. Read and write them through
    /// <see cref="ICustomNotificationSoundService"/>.
    /// </summary>
    string CustomNotificationSoundRules { get; set; }

    /// <summary>
    /// Setting: Display font for the mail reader.
    /// </summary>
    string ReaderFont { get; set; }

    /// <summary>
    /// Setting: Font size for the mail reader.
    /// </summary>
    int ReaderFontSize { get; set; }

    /// <summary>
    /// Setting: Display font for the mail composer.
    /// </summary>
    string ComposerFont { get; set; }

    /// <summary>
    /// Setting: Font size for the mail composer.
    /// </summary>
    int ComposerFontSize { get; set; }

    /// <summary>
    /// Setting: Whether spellchecking is enabled in the mail composer.
    /// </summary>
    bool IsComposerSpellCheckEnabled { get; set; }

    /// <summary>Automatically correct unambiguous spelling errors while composing.</summary>
    bool IsComposerAutoCorrectEnabled { get; set; }

    /// <summary>Suggest people when "@" and a name are typed in the message body.</summary>
    bool IsComposerMentionSuggestionEnabled { get; set; }

    /// <summary>The recipient field a mentioned person with an address is added to.</summary>
    ComposerMentionRecipient ComposerMentionRecipient { get; set; }

    /// <summary>What a mention reads in the message body.</summary>
    ComposerMentionFormat ComposerMentionFormat { get; set; }

    /// <summary>
    /// Setting: The folder Save puts received attachments in. Empty asks for a folder every time. A path of this device,
    /// so it is not synced or backed up.
    /// </summary>
    string AttachmentSaveFolderPath { get; set; }

    /// <summary>
    /// Setting: BCP-47 language codes used by the composer spellchecker, separated by commas (see SpellCheckLanguageCodes).
    /// </summary>
    string ComposerSpellCheckLanguageCode { get; set; }

    /// <summary>
    /// Setting: Keep the formatting of pasted content in the composer. Off pastes plain text.
    /// </summary>
    bool IsComposerPasteFormattingEnabled { get; set; }

    /// <summary>
    /// Setting: How replies and replies to all show the original message. Forwards always use the header block.
    /// </summary>
    ReplyQuoteStyle ReplyQuoteStyle { get; set; }

    /// <summary>
    /// Setting: What happens when a received message asks for a read receipt.
    /// </summary>
    ReadReceiptResponseMode ReadReceiptResponseMode { get; set; }

    /// <summary>
    /// Setting: Look over a message for the selected problems when it is sent.
    /// </summary>
    bool IsDraftCheckEnabled { get; set; }

    /// <summary>
    /// Setting: Before sending, point out pictures that have no description.
    /// </summary>
    bool IsDraftImageDescriptionCheckEnabled { get; set; }

    /// <summary>
    /// Setting: Before sending, point out text colors that are hard to read.
    /// </summary>
    bool IsDraftReadableTextCheckEnabled { get; set; }

    /// <summary>
    /// Setting: Before sending, point out a message that is larger than the account accepts.
    /// </summary>
    bool IsDraftMessageSizeCheckEnabled { get; set; }

    /// <summary>
    /// Setting: Before sending, point out a reply to all that goes to many recipients.
    /// </summary>
    bool IsDraftReplyAllCheckEnabled { get; set; }



    /// <summary>
    /// Setting: Whether the next item should be automatically selected once the current item is moved or removed.
    /// </summary>
    bool AutoSelectNextItem { get; set; }

    /// <summary>
    /// Setting: Whether the mail list action bar is enabled or not.
    /// </summary>
    bool IsMailListActionBarEnabled { get; set; }

    /// <summary>
    /// Setting: Whether the mail rendering page will show the action labels
    /// </summary>
    bool IsShowActionLabelsEnabled { get; set; }

    /// <summary>
    /// Setting: Order and visibility of the reader command bar actions. Empty means the default layout.
    /// Read it through <see cref="Models.Reader.ReaderCommandLayout.Parse"/>.
    /// </summary>
    string ReaderCommandLayout { get; set; }

    /// <summary>
    /// Setting: Enable/disable Gravatar for sender avatars.
    /// </summary>
    bool IsGravatarEnabled { get; set; }

    /// <summary>
    /// Setting: Enable/disable Favicon for sender avatars.
    /// </summary>
    bool IsFaviconEnabled { get; set; }

    /// <summary>
    /// Setting: The position of the account nickname indicator.
    /// </summary>
    AccountNicknamePosition AccountNicknamePosition { get; set; }

    #endregion

    #region Accessibility

    // The options below (Settings, General, Accessibility) are read through Models.Accessibility.AccessibilityBehavior,
    // which adds the platform support. Each one is off by default and works on its own.

    /// <summary>Setting: focus the main list on launch, on showing the window and on every mode switch.</summary>
    bool IsAccessibilityStartInListEnabled { get; set; }

    /// <summary>Setting: focus the list after a folder, list or group is chosen with the keyboard or a screen reader.</summary>
    bool IsAccessibilityFocusListAfterFolderEnabled { get; set; }

    /// <summary>Setting: keep focus next to an item that a delete, archive, move or completion removed.</summary>
    bool IsAccessibilityKeepFocusAfterRemovalEnabled { get; set; }

    /// <summary>Setting: register the pane, mode and message keys of the Accessibility page.</summary>
    bool IsAccessibilityPaneKeysEnabled { get; set; }

    /// <summary>Setting: hand action results and empty lists to the screen reader as notifications.</summary>
    bool IsAccessibilityAnnounceResultsEnabled { get; set; }

    /// <summary>Setting: whether the arrow keys in the message list only move focus or open each message.</summary>
    MailListArrowKeyBehavior AccessibilityMailListArrowKeyBehavior { get; set; }

    /// <summary>Setting: Enter on a message opens it and moves focus into its text.</summary>
    bool IsAccessibilityEnterOpensMessageTextEnabled { get; set; }

    /// <summary>Setting: the reading pane's header sections are one Tab stop each, with arrow keys inside.</summary>
    bool IsAccessibilityFewerReaderTabStopsEnabled { get; set; }

    /// <summary>Whether the user answered the one-time offer to turn the screen reader options on, shown when a screen reader runs.</summary>
    bool IsAccessibilityModeOfferAnswered { get; set; }

    #endregion

    #region Intelligence

    /// <summary>
    /// Setting: Default target language code used for AI translation actions.
    /// </summary>
    string AiDefaultTranslationLanguageCode { get; set; }

    /// <summary>
    /// Setting: Preferred target language code for AI summarize actions.
    /// </summary>
    string AiSummarizeLanguageCode { get; set; }

    #endregion

    #region Shell

    /// <summary>
    /// Setting: Whether the navigation pane is opened on the last session or not.
    /// </summary>
    bool IsNavigationPaneOpened { get; set; }

    /// <summary>
    /// Setting: Whether the Wino account profile button in the shell title bar should be hidden.
    /// </summary>
    bool IsWinoAccountButtonHidden { get; set; }

    #endregion

    #region Calendar

    DayOfWeek FirstDayOfWeek { get; set; }
    bool IsWorkingHoursEnabled { get; set; }
    TimeSpan WorkingHourStart { get; set; }
    TimeSpan WorkingHourEnd { get; set; }
    DayOfWeek WorkingDayStart { get; set; }
    DayOfWeek WorkingDayEnd { get; set; }

    /// <summary>
    /// Setting: Which week view the calendar's Week button opens: <see cref="CalendarDisplayType.Week"/> or <see cref="CalendarDisplayType.WorkWeek"/>.
    /// </summary>
    CalendarDisplayType CalendarWeekViewType { get; set; }
    double HourHeight { get; set; }
    bool IsCalendarCurrentTimeLineEnabled { get; set; }

    /// <summary>
    /// Setting: Whether the calendar title shows the week number next to the date range. Off by default.
    /// </summary>
    bool IsCalendarWeekNumberEnabled { get; set; }
    string CalendarTimedDayHeaderDateFormat { get; set; }

    /// <summary>
    /// Setting: Interval in minutes for background calendar synchronization.
    /// </summary>
    int CalendarSyncIntervalMinutes { get; set; }

    /// <summary>
    /// Setting: When tasks were last synchronized in the background, in UTC ticks. Zero means never.
    /// Ticks for the same reason as <see cref="NotificationSnoozeUntilUtcTicks"/>.
    /// </summary>
    long TaskLastAutoSynchronizationUtcTicks { get; set; }

    /// <summary>
    /// Setting: When contacts were last synchronized in the background, in UTC ticks. Zero means never.
    /// </summary>
    long ContactLastAutoSynchronizationUtcTicks { get; set; }

    /// <summary>
    /// Setting: Preferred time format for calendar header display.
    /// </summary>
    TimeFormatPreference CalendarTimeFormatPreference { get; set; }

    /// <summary>
    /// Setting: Default reminder duration in seconds for new calendar events.
    /// Set to 0 to disable default reminders.
    /// </summary>
    long DefaultReminderDurationInSeconds { get; set; }

    /// <summary>
    /// Setting: Default snooze duration in minutes for calendar reminder notifications.
    /// </summary>
    int DefaultSnoozeDurationInMinutes { get; set; }

    /// <summary>
    /// Setting: How the New Event button chooses a calendar.
    /// </summary>
    NewEventButtonBehavior NewEventButtonBehavior { get; set; }

    /// <summary>
    /// Setting: Default calendar used when New Event is configured to always use a specific calendar.
    /// </summary>
    Guid? DefaultNewEventCalendarId { get; set; }

    /// <summary>
    /// Setting: Whether calendar accounts are shown as expandable groups in the shell pane.
    /// </summary>
    bool IsCalendarAccountsGrouped { get; set; }

    /// <summary>
    /// Setting: Account selected when the ungrouped calendar shell pane is initialized.
    /// </summary>
    Guid? CalendarStartupAccountId { get; set; }

    /// <summary>
    /// Setting: Whether the compact calendar date picker is expanded in the shell pane.
    /// </summary>
    bool IsCalendarDatePickerExpanded { get; set; }

    /// <summary>
    /// Setting: System sound played for calendar reminder notifications.
    /// </summary>
    NotificationSoundEvent CalendarNotificationSoundEvent { get; set; }

    CalendarEventDisplayMode CalendarEventDisplayMode { get; set; }

    CalendarSettings GetCurrentCalendarSettings();

    #endregion

    #region People

    NewItemDestinationBehavior ContactCreationBehavior { get; set; }
    Guid? SpecificContactAddressBookId { get; set; }
    Guid? LastUsedContactAddressBookId { get; set; }
    ContactNameDisplayFormat ContactNameDisplayFormat { get; set; }
    ContactSortOrder ContactSortOrder { get; set; }

    #endregion

    #region To Do

    NewItemDestinationBehavior TaskCreationBehavior { get; set; }
    Guid? SpecificTaskListId { get; set; }
    Guid? LastUsedTaskListId { get; set; }
    ToDoStartView ToDoStartView { get; set; }
    Guid? ToDoStartTaskListId { get; set; }
    CompletedTaskTreatment CompletedTaskTreatment { get; set; }
    CompletedTaskHideDelay CompletedTaskHideDelay { get; set; }
    bool IsTaskCompletionSoundEnabled { get; set; }
    bool IsTaskDeleteConfirmationEnabled { get; set; }

    /// <summary>
    /// The sort and completion filter the user picked for a list, or for a smart view when <paramref name="listId"/> is null.
    /// Kept on this device only; null when the user never picked one there.
    /// </summary>
    TaskSurfaceViewState? GetTaskSurfaceViewState(TaskViewKind view, Guid? listId);
    void SetTaskSurfaceViewState(TaskViewKind view, Guid? listId, TaskSurfaceViewState state);

    /// <summary>Forgets the saved view state of every list that is not in <paramref name="existingListIds"/>.</summary>
    void RemoveTaskSurfaceViewStatesExcept(IReadOnlySet<Guid> existingListIds);

    #endregion
}
