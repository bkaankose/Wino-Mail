#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Notifications;
using Wino.Core.Domain.Models.Personalization;
using Wino.Core.Domain.Models.Reader;
using Wino.Core.Domain.Models.Tasks;

namespace Wino.Core.Domain.Interfaces;

public interface IMailDialogService : IDialogServiceBase
{
    /// <summary>Plays the Wino Assistant demo video. Only Windows ships the video; other heads keep this no-op.</summary>
    Task ShowWinoAssistantDemoAsync() => Task.CompletedTask;

    /// <summary>
    /// Offers to turn the screen reader options on because a screen reader runs. True for Turn on, false for Not now or a
    /// dismissal, null when the head has no such dialog (nothing was asked).
    /// </summary>
    Task<bool?> ShowAccessibilityModeOfferAsync() => Task.FromResult<bool?>(null);

    /// <summary>
    /// Announces the Product Hunt launch. True for Open Product Hunt, false for a dismissal, null when the dialog was not shown.
    /// </summary>
    Task<bool?> ShowProductHuntLaunchAsync() => Task.FromResult<bool?>(null);

    void ShowReadOnlyCalendarMessage();

    /// <summary>
    /// Asks whether deleting an occurrence of a recurring event removes only that occurrence or the whole series.
    /// </summary>
    /// <returns>The chosen scope, or null when the user cancels.</returns>
    Task<CalendarEventTargetType?> ShowRecurringEventDeleteDialogAsync();
    Task<bool> ShowHardDeleteConfirmationAsync();

    /// <summary>
    /// Asks until when conversations are snoozed: a preset or a picked date and time in the future. A head without
    /// the dialog returns null, and nothing is snoozed.
    /// </summary>
    /// <param name="startAtCustomTime">Focus starts on the date and time pickers instead of the presets.</param>
    /// <returns>The wake time in UTC, or null when the user cancels.</returns>
    Task<DateTime?> ShowSnoozeDialogAsync(bool startAtCustomTime) => Task.FromResult<DateTime?>(null);

    /// <summary>
    /// Asks when a draft is sent: a preset or a picked date and time in the future. A head without the dialog returns
    /// null, and nothing is scheduled.
    /// </summary>
    /// <returns>The send time in UTC, or null when the user cancels.</returns>
    Task<DateTime?> ShowSendLaterDialogAsync() => Task.FromResult<DateTime?>(null);

    /// <summary>
    /// Asks when to be reminded if nobody replies to a sent message: a preset or a picked date and time in the future.
    /// A head without the dialog returns null, and no reminder is set.
    /// </summary>
    /// <returns>The reminder time in UTC, or null when the user cancels.</returns>
    Task<DateTime?> ShowFollowUpDialogAsync(bool startAtCustomTime) => Task.FromResult<DateTime?>(null);

    /// <summary>
    /// Confirms blocking a sender and asks whether their mail already in the Inbox moves too. A head without the dialog
    /// declines, and nothing is blocked.
    /// </summary>
    /// <param name="deletedFolderName">The display name of the account's Deleted folder.</param>
    /// <param name="runsOnServer">The block becomes a server rule instead of a filter Wino runs.</param>
    Task<BlockSenderConfirmation> ShowBlockSenderDialogAsync(string address, string deletedFolderName, bool runsOnServer)
        => Task.FromResult(new BlockSenderConfirmation(false, false));

    /// <summary>
    /// Edits the reminders of an event: any number, each a value and unit before or after the start.
    /// Heads without the editor keep this default, and the caller keeps its reminders.
    /// </summary>
    /// <param name="supportsEmailReminder">The calendar's server sends email reminders.</param>
    /// <returns>The edited reminders, or null when the user cancels.</returns>
    Task<List<CalendarReminderDraft>?> ShowCalendarReminderEditorAsync(List<CalendarReminderDraft> reminders, bool supportsEmailReminder)
        => Task.FromResult<List<CalendarReminderDraft>?>(null);

    /// <summary>
    /// Asks for the layout, range and contents of a calendar printout and whether to print it or save it as PDF.
    /// A head without the dialog returns null and nothing is printed.
    /// </summary>
    /// <returns>The chosen options and action, or null when the user cancels.</returns>
    Task<CalendarPrintDialogResult?> ShowCalendarPrintDialogAsync(CalendarPrintOptions defaults, CalendarPrintRangeContext context)
        => Task.FromResult<CalendarPrintDialogResult?>(null);
    Task<ThreeButtonDialogResult> ShowThreeButtonDialogAsync(string title,
                                                             string description,
                                                             string primaryButtonText,
                                                             string secondaryButtonText,
                                                             string cancelButtonText,
                                                             WinoCustomMessageDialogIcon? icon = null);
    Task HandleSystemFolderConfigurationDialogAsync(Guid accountId, IFolderService folderService);

    // Custom dialogs
    Task<IMailItemFolder?> ShowMoveMailFolderDialogAsync(List<IMailItemFolder> availableFolders);
    Task<MailAccount?> ShowAccountPickerDialogAsync(List<MailAccount> availableAccounts);
    Task<AccountCalendarPickingResult> ShowSingleCalendarPickerDialogAsync(List<CalendarPickerAccountGroup> availableCalendarGroups);
    Task<ContactCreateDestination?> ShowContactDestinationPickerDialogAsync(IReadOnlyList<ContactCreateDestination> destinations);
    Task<ContactListCreationResult?> ShowNewContactListDialogAsync(IReadOnlyList<MailAccount> accounts, MailAccount? selectedAccount);
    Task<AccountTaskList?> ShowTaskListPickerDialogAsync(
        IReadOnlyList<AccountTaskList> taskLists,
        IReadOnlyList<MailAccount> accounts);

    /// <summary>The task list picker with its own title. Heads that cannot retitle it show the default one.</summary>
    Task<AccountTaskList?> ShowTaskListPickerDialogAsync(
        IReadOnlyList<AccountTaskList> taskLists,
        IReadOnlyList<MailAccount> accounts,
        string title)
        => ShowTaskListPickerDialogAsync(taskLists, accounts);

    /// <summary>
    /// Shows a task prefilled from a mail or an event so the user can edit it and pick its list.
    /// A head without its own dialog asks only for the list and keeps the prefilled text.
    /// </summary>
    /// <returns>The task to create, or null when the user cancels.</returns>
    async Task<TaskFromItemResult?> ShowCreateTaskFromItemDialogAsync(TaskFromItemDraft draft)
    {
        var list = await ShowTaskListPickerDialogAsync(draft.Lists, draft.Accounts);
        return list is null ? null : new TaskFromItemResult(draft.Title, draft.Notes, list, draft.DueDate);
    }

    /// <summary>
    /// Scans the other mail clients on this device and lets the user pick which of their accounts to import. A head
    /// without the dialog returns null.
    /// </summary>
    /// <returns>The accounts the user picked, or null when the user cancels.</returns>
    Task<List<MailClientImportCandidate>?> ShowMailClientImportDialogAsync()
        => Task.FromResult<List<MailClientImportCandidate>?>(null);

    /// <summary>
    /// Displays a dialog to the user for reordering accounts.
    /// </summary>
    /// <param name="availableAccounts">Available accounts in order.</param>
    /// <returns>Result model that has dict of AccountId-AccountOrder.</returns>
    Task ShowAccountReorderDialogAsync(ObservableCollection<IAccountProviderDetailViewModel> availableAccounts);

    /// <summary>
    /// Presents a dialog to the user for selecting folder.
    /// </summary>
    /// <param name="accountId">Account to get folders for.</param>
    /// <param name="reason">The reason behind the picking operation
    /// <returns>Selected folder structure. Null if none.</returns>
    Task<IMailItemFolder?> PickFolderAsync(Guid accountId, PickFolderReason reason, IFolderService folderService);

    /// <summary>
    /// Like <see cref="PickFolderAsync(Guid, PickFolderReason, IFolderService)"/>, with a dialog title that names what is
    /// being picked, such as the account when several accounts are asked in turn. Heads without one use the plain picker.
    /// </summary>
    Task<IMailItemFolder?> PickFolderAsync(Guid accountId, PickFolderReason reason, IFolderService folderService, string title)
        => PickFolderAsync(accountId, reason, folderService);

    /// <summary>
    /// Presents a dialog to the user for signature creation/modification.
    /// </summary>
    /// <returns>Signature information. Null if canceled.</returns>
    Task<AccountSignature?> ShowSignatureEditorDialog(AccountSignature? signatureModel = null);

    /// <summary>
    /// Presents a dialog to the user for account alias creation/modification.
    /// </summary>
    /// <returns>Created alias model if not canceled.</returns>
    Task<ICreateAccountAliasDialog> ShowCreateAccountAliasDialogAsync();

    /// <summary>
    /// Presents a dialog to the user for mail category creation/modification.
    /// </summary>
    /// <returns>The edited category, or null when the user cancels.</returns>
    Task<MailCategoryDialogResult?> ShowEditMailCategoryDialogAsync(MailCategory? category = null);

    /// <summary>
    /// Asks for a folder's server name and its local-only display name.
    /// </summary>
    /// <param name="canRenameOnServer">False keeps the server name read-only, as for system folders.</param>
    /// <returns>The entered names, or null when the user cancels.</returns>
    Task<FolderRenameDialogResult?> ShowRenameFolderDialogAsync(string folderName, string? displayName, bool canRenameOnServer);

    /// <summary>
    /// Presents a dialog to the user to show email source.
    /// </summary>
    Task ShowMessageSourceDialogAsync(string messageSource);

    /// <summary>
    /// Presents the detailed error and temporary protocol transcript from a failed IMAP/SMTP validation.
    /// </summary>
    Task ShowImapValidationFailedDialogAsync(string errorMessage, string protocolLog);

    /// <summary>
    /// Shows a fail-closed server-certificate consent dialog and lets the user inspect
    /// the complete certificate before making an endpoint-scoped trust decision.
    /// A dangerous prompt keeps its accept button disabled until the user acknowledges the risk.
    /// </summary>
    Task<bool> ShowServerCertificateTrustDialogAsync(ServerCertificateTrustPrompt prompt);

    /// <summary>
    /// Presents a dialog to the user for keyboard shortcut creation/modification.
    /// </summary>
    /// <param name="existingShortcut">Existing shortcut to edit, or null for new shortcut.</param>
    /// <returns>Dialog result with shortcut information.</returns>
    Task<KeyboardShortcutDialogResult> ShowKeyboardShortcutDialogAsync(KeyboardShortcut? existingShortcut = null);

    Task<WinoAccount?> ShowWinoAccountRegistrationDialogAsync();

    Task<WinoAccount?> ShowWinoAccountLoginDialogAsync();

    /// <summary>
    /// Confirms a backup to the Wino Account. Returns false when the user closes the dialog.
    /// </summary>
    Task<bool> ShowWinoAccountExportDialogAsync();

    /// <summary>
    /// Asks for the Wino Account password or the sync passphrase that unlocks a sync snapshot.
    /// Returns null when the user cancels.
    /// </summary>
    Task<string?> ShowWinoAccountSyncSecretDialogAsync(SyncSnapshotSecretRequest request);

    Task<UnlimitedAccountsPurchaseChannel?> ShowUnlimitedAccountsPurchaseChannelDialogAsync();

    /// <summary>Asks where to buy <paramref name="productType"/>: the Microsoft Store or Stripe with the Wino Account.</summary>
    Task<UnlimitedAccountsPurchaseChannel?> ShowPurchaseChannelDialogAsync(WinoAddOnProductType productType)
        => ShowUnlimitedAccountsPurchaseChannelDialogAsync();

    /// <summary>
    /// The free account limit is reached: offers Plus and Pro. Returns the product the user chose, or null when they
    /// closed the dialog. Heads without their own dialog offer Plus only.
    /// </summary>
    async Task<WinoAddOnProductType?> ShowAccountLimitDialogAsync()
        => await ShowConfirmationDialogAsync(Translator.DialogMessage_AccountLimitMessage, Translator.DialogMessage_AccountLimitTitle, Translator.WinoPlan_GetPlus).ConfigureAwait(false)
            ? WinoAddOnProductType.PLUS
            : null;

    /// <summary>
    /// The Upgrade dialog: Free, Wino Plus and Wino Pro with one selection, and Wino Intelligence below them.
    /// <paramref name="learnMore"/> opens the Wino Pro page and leaves the dialog open. Heads without this dialog offer
    /// Pro only, and nothing to a Pro owner.
    /// </summary>
    async Task<WinoUpgradeChoice> ShowUpgradePlansDialogAsync(WinoUpgradePlans plans, Func<Task> learnMore)
    {
        if (plans.IsProOwned)
            return WinoUpgradeChoice.None;

        var isPlusOwned = plans.CurrentPlan == WinoPlan.Plus;
        var confirmed = await ShowConfirmationDialogAsync(
            isPlusOwned ? Translator.WinoPlan_ProUpgradeSubtitle : Translator.WinoPlan_ProUnownedSubtitle,
            Translator.WinoUpgradeDialog_Title,
            isPlusOwned ? Translator.WinoPlan_UpgradeToPro : Translator.WinoPlan_GetPro).ConfigureAwait(false);

        return confirmed ? WinoUpgradeChoice.Buy(plans.GetProduct(WinoPlan.Pro)) : WinoUpgradeChoice.None;
    }

    /// <summary>
    /// Shows where a link from a message goes before it opens.
    /// </summary>
    /// <param name="linkText">The anchor's visible text, or null when the renderer had no anchor.</param>
    /// <param name="originalUri">The link as written in the message.</param>
    /// <param name="cleanedUri">The link that will open, after tracking parameters were removed.</param>
    /// <param name="removedParameterCount">How many tracking parameters were removed.</param>
    /// <param name="browserName">The browser chosen for the account, or null for the system default.</param>
    /// <returns>True when the user chose to open the link.</returns>
    Task<bool> ShowOpenLinkConfirmationAsync(string? linkText, Uri originalUri, Uri cleanedUri, int removedParameterCount, string? browserName);

    /// <summary>
    /// Asks before an action card opens a web address the sender put in it. Wino cannot verify that the card comes
    /// from <paramref name="senderName"/>. A head that shows no cards declines.
    /// </summary>
    Task<ActionCardOpenConfirmation> ShowActionCardOpenConfirmationAsync(string actionName, string senderName, Uri address)
        => Task.FromResult(new ActionCardOpenConfirmation(false, false));

    /// <summary>Lists what the checks before sending found and returns what the user chose. A head without the checks sends.</summary>
    Task<DraftCheckDialogResult> ShowDraftCheckDialogAsync(IReadOnlyList<DraftCheckIssueItem> issues)
        => Task.FromResult(new DraftCheckDialogResult(DraftCheckDialogChoice.SendAnyway));

    /// <summary>
    /// Asks for the description of a picture in the composer. Null when the user cancelled; empty when the user saved
    /// no description.
    /// </summary>
    Task<string?> ShowPictureDescriptionDialogAsync(string? currentDescription) => Task.FromResult<string?>(null);

    /// <summary>Asks for a new size of the selected picture in CSS pixels. Null when the user cancelled.</summary>
    Task<PictureSize?> ShowPictureResizeDialogAsync(PictureSize currentSize) => Task.FromResult<PictureSize?>(null);

    /// <summary>
    /// Lets the user pick one of <paramref name="colors"/> or clear the color. A head without the dialog cancels,
    /// and the color stays as it is.
    /// </summary>
    /// <param name="selectedColorHex">The current color, shown as selected when it is in the list.</param>
    /// <returns>The picked option's <see cref="ColorPickerOption.ColorHex"/>, a reset, or a cancellation.</returns>
    Task<ColorPickerResult> ShowColorPickerDialogAsync(string title, IReadOnlyList<ColorPickerOption> colors, string? selectedColorHex)
        => Task.FromResult(ColorPickerResult.Cancelled);

    /// <summary>Edits the icon and colors of a virtual folder, previewed with <paramref name="previewName"/>. Null when the user cancels or the head has no dialog.</summary>
    Task<VirtualFolderAppearance?> ShowVirtualFolderAppearanceDialogAsync(VirtualFolderAppearance current, string? previewName)
        => Task.FromResult<VirtualFolderAppearance?>(null);

    /// <summary>
    /// Adds or edits a custom notification sound rule; null <paramref name="current"/> adds one. Null when the user
    /// cancels or the head has no dialog.
    /// </summary>
    Task<CustomNotificationSoundDraft?> ShowCustomNotificationSoundDialogAsync(CustomNotificationSoundDraft? current)
        => Task.FromResult<CustomNotificationSoundDraft?>(null);

    /// <summary>
    /// Asks for the name of an imported calendar and whether its events can be changed. Null when the user cancels or
    /// the head has no dialog.
    /// </summary>
    Task<CalendarFileImportChoice?> ShowImportCalendarDialogAsync(string suggestedName)
        => Task.FromResult<CalendarFileImportChoice?>(null);

    /// <summary>
    /// Sets up Wino Intelligence for a mail account: the folders it reads, then where it starts. With
    /// <see cref="IntelligenceSetupDialogRequest.IsFoldersOnly"/> only the folders are chosen. Null when the user
    /// cancels or the head has no dialog.
    /// </summary>
    Task<IntelligenceSetupDialogResult?> ShowIntelligenceSetupDialogAsync(IntelligenceSetupDialogRequest request)
        => Task.FromResult<IntelligenceSetupDialogResult?>(null);

    /// <summary>Confirms disconnecting a mail account from Wino Intelligence, and whether its data is deleted too.</summary>
    Task<IntelligenceDisconnectChoice> ShowIntelligenceDisconnectDialogAsync(string accountAddress)
        => Task.FromResult(new IntelligenceDisconnectChoice(false, false));
}
