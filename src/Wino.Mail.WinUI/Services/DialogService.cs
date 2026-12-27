using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.MailFileImport;
using Wino.Core.Domain.Models.Authentication;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Notifications;
using Wino.Core.Domain.Models.Personalization;
using Wino.Core.Domain.Models.Reader;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Domain.Models.Tasks;
using Wino.Editor;
using Wino.Mail.WinUI;
using Wino.Mail.WinUI.Extensions;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Intelligence;
using Wino.Mail.WinUI.Services;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.WinUI.Dialogs;

namespace Wino.Mail.WinUI.Services;

public class DialogService : DialogServiceBase, IMailDialogService, IWinoDialogService, IRecipient<SemanticIndexingCompleted>
{
    private readonly IWinoAccountProfileService _winoAccountProfileService;
    private readonly IWinoAccountExternalSignInService _winoAccountExternalSignInService;
    private readonly IAppLockService _appLockService;

    public DialogService(INewThemeService themeService,
                         IConfigurationService configurationService,
                         IApplicationResourceManager<ResourceDictionary> applicationResourceManager,
                         IWinoAccountProfileService winoAccountProfileService,
                         IWinoAccountExternalSignInService winoAccountExternalSignInService,
                         IAppLockService appLockService) : base(themeService, configurationService, applicationResourceManager)
    {
        _winoAccountProfileService = winoAccountProfileService;
        _winoAccountExternalSignInService = winoAccountExternalSignInService;
        _appLockService = appLockService;
        WeakReferenceMessenger.Default.Register(this);
    }

    public void Receive(SemanticIndexingCompleted message)
        => InfoBarMessage(
            Translator.SemanticIndex_CompletedNotificationTitle,
            string.Format(
                Translator.SemanticIndex_CompletedNotificationMessage,
                message.IndexedMessageCount,
                message.AccountAddress),
            InfoBarMessageType.Success);

    public void ShowReadOnlyCalendarMessage()
        => InfoBarMessage(
            Translator.CalendarReadOnly_Title,
            Translator.CalendarReadOnly_Message,
            InfoBarMessageType.Warning);

    public async Task<CalendarEventTargetType?> ShowRecurringEventDeleteDialogAsync()
    {
        var dialog = new RecurringEventDeleteDialog()
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<ICreateAccountAliasDialog> ShowCreateAccountAliasDialogAsync()
    {
        var createAccountAliasDialog = new CreateAccountAliasDialog()
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(createAccountAliasDialog);

        return createAccountAliasDialog;
    }

#pragma warning disable CS8625
    public async Task<MailCategoryDialogResult?> ShowEditMailCategoryDialogAsync(MailCategory? category = null)
#pragma warning restore CS8625
    {
        var dialog = new EditMailCategoryDialog(category)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);
        return dialog.Result;
    }

    public async Task HandleSystemFolderConfigurationDialogAsync(Guid accountId, IFolderService folderService)
    {
        try
        {
            // Special-folder roles belong to the account's own folders only.
            var configurableFolder = (await folderService.GetFoldersAsync(accountId))
                .Where(folder => folder.Scope == MailFolderScope.Personal && !folder.IsContainer)
                .ToList();

            var systemFolderConfigurationDialog = new SystemFolderConfigurationDialog(configurableFolder)
            {
                RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
            };

            await HandleDialogPresentationAsync(systemFolderConfigurationDialog);

            var configuration = systemFolderConfigurationDialog.Configuration;

            if (configuration != null)
            {
                await folderService.UpdateSystemFolderConfigurationAsync(accountId, configuration);

                InfoBarMessage(Translator.SystemFolderConfigSetupSuccess_Title, Translator.SystemFolderConfigSetupSuccess_Message, InfoBarMessageType.Success);

                WeakReferenceMessenger.Default.Send(new AccountFolderConfigurationUpdated(accountId));

                var options = new MailSynchronizationOptions()
                {
                    AccountId = accountId,
                    Type = MailSynchronizationType.FullFolders,
                };

                WeakReferenceMessenger.Default.Send(new NewMailSynchronizationRequested(options));
            }
        }
        catch (Exception ex)
        {
            InfoBarMessage(Translator.Error_FailedToSetupSystemFolders_Title, ex.Message, InfoBarMessageType.Error);
        }
    }

    public Task<IMailItemFolder?> ShowMoveMailFolderDialogAsync(List<IMailItemFolder> availableFolders)
        => ShowFolderPickerDialogAsync(availableFolders, Translator.MoveMailDialog_Title);

    private async Task<IMailItemFolder?> ShowFolderPickerDialogAsync(List<IMailItemFolder> availableFolders, string title)
    {
        var moveDialog = new MoveMailDialog(availableFolders, title)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(moveDialog);

        return moveDialog.SelectedFolder;
    }

    public async Task<IMailItemFolder?> PickFolderAsync(Guid accountId, PickFolderReason reason, IFolderService folderService)
    {
        var visibleFolders = await folderService.GetFolderStructureForAccountAsync(accountId, false);

        return await ShowMoveMailFolderDialogAsync(visibleFolders.Folders);
    }

    public async Task<IMailItemFolder?> PickFolderAsync(Guid accountId, PickFolderReason reason, IFolderService folderService, string title)
    {
        var visibleFolders = await folderService.GetFolderStructureForAccountAsync(accountId, false);

        return await ShowFolderPickerDialogAsync(visibleFolders.Folders, title);
    }



    public async Task<DateTime?> ShowSnoozeDialogAsync(bool startAtCustomTime)
    {
        var dialog = new SnoozeMailDialog(startAtCustomTime)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.SelectedUntilUtc;
    }

    public async Task<ColorPickerResult> ShowColorPickerDialogAsync(string title, IReadOnlyList<ColorPickerOption> colors, string? selectedColorHex)
    {
        var dialog = new ColorPickerDialog(title, colors, selectedColorHex)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<VirtualFolderAppearance?> ShowVirtualFolderAppearanceDialogAsync(VirtualFolderAppearance current, string? previewName)
    {
        var dialog = new VirtualFolderAppearanceDialog(current, previewName)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<CustomNotificationSoundDraft?> ShowCustomNotificationSoundDialogAsync(CustomNotificationSoundDraft? current)
    {
        var dialog = new CustomNotificationSoundDialog(current, async () => (await PickFileAsync(".wav", ".mp3"))?.Path)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<IntelligenceSetupDialogResult?> ShowIntelligenceSetupDialogAsync(IntelligenceSetupDialogRequest request)
    {
        var wizard = new IntelligenceSetupWizard(WinoApplication.Current.Services.GetRequiredService<IIntelligenceSetupService>(), request);
        var dialog = new IntelligenceSetupDialog(wizard)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<IntelligenceDisconnectChoice> ShowIntelligenceDisconnectDialogAsync(string accountAddress)
    {
        var dialog = new IntelligenceDisconnectDialog(accountAddress)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        var isConfirmed = await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary;

        return new IntelligenceDisconnectChoice(isConfirmed, isConfirmed && dialog.DeleteData);
    }

    public async Task<CalendarFileImportChoice?> ShowImportCalendarDialogAsync(string suggestedName)
    {
        var dialog = new ImportCalendarDialog(suggestedName)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<DateTime?> ShowSendLaterDialogAsync()
    {
        var dialog = new SnoozeMailDialog(false, Translator.SendLater_DialogTitle, Translator.SendLater_DialogConfirm)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.SelectedUntilUtc;
    }

    public async Task<DateTime?> ShowFollowUpDialogAsync(bool startAtCustomTime)
    {
        var dialog = new SnoozeMailDialog(startAtCustomTime, Translator.MailFollowUp_DialogTitle, Translator.MailFollowUp_DialogPrimaryButton, isFollowUp: true)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.SelectedUntilUtc;
    }

    public async Task<BlockSenderConfirmation> ShowBlockSenderDialogAsync(string address, string deletedFolderName, bool runsOnServer)
    {
        var dialog = new BlockSenderDialog(address, deletedFolderName, runsOnServer)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        var isConfirmed = await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary;

        return new BlockSenderConfirmation(isConfirmed, isConfirmed && dialog.MoveExisting);
    }

    public Task<bool> ShowHardDeleteConfirmationAsync()
        => ShowWinoCustomMessageDialogAsync(Translator.DialogMessage_HardDeleteConfirmationMessage,
                                           Translator.DialogMessage_HardDeleteConfirmationTitle,
                                           Translator.Buttons_Yes,
                                           WinoCustomMessageDialogIcon.Warning,
                                           Translator.Buttons_No);

    public async Task<ThreeButtonDialogResult> ShowThreeButtonDialogAsync(string title,
                                                                          string description,
                                                                          string primaryButtonText,
                                                                          string secondaryButtonText,
                                                                          string cancelButtonText,
                                                                          WinoCustomMessageDialogIcon? icon = null)
    {
        var informationContainer = new CustomMessageDialogInformationContainer(
            title,
            description,
            icon ?? WinoCustomMessageDialogIcon.Information,
            false);

        var dialog = new WinoMessageDialog(informationContainer, primaryButtonText, secondaryButtonText, cancelButtonText)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        var dialogResult = await HandleDialogPresentationAsync(dialog);

        return dialogResult switch
        {
            ContentDialogResult.Primary => ThreeButtonDialogResult.Primary,
            ContentDialogResult.Secondary => ThreeButtonDialogResult.Secondary,
            _ => ThreeButtonDialogResult.Cancel
        };
    }

    public async Task<bool> ShowServerCertificateTrustDialogAsync(ServerCertificateTrustPrompt prompt)
    {
        var dialog = new ServerCertificateTrustDialog(prompt)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        return await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary;
    }

    public async Task<MailAccount?> ShowAccountPickerDialogAsync(List<MailAccount> availableAccounts)
    {
        var accountPicker = new AccountPickerDialog(availableAccounts)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(accountPicker);

        return accountPicker.PickedAccount ?? null!;
    }

    public async Task<ContactCreateDestination?> ShowContactDestinationPickerDialogAsync(IReadOnlyList<ContactCreateDestination> destinations)
    {
        var dialog = new ContactDestinationPickerDialog(destinations)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };
        await HandleDialogPresentationAsync(dialog);
        return dialog.PickedDestination;
    }

    public async Task<ContactListCreationResult?> ShowNewContactListDialogAsync(IReadOnlyList<MailAccount> accounts, MailAccount? selectedAccount)
    {
        var dialog = new NewContactListDialog(accounts, selectedAccount)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };
        await HandleDialogPresentationAsync(dialog);
        return dialog.Result;
    }

    public async Task<List<CalendarReminderDraft>?> ShowCalendarReminderEditorAsync(List<CalendarReminderDraft> reminders, bool supportsEmailReminder)
    {
        var dialog = new CalendarReminderEditorDialog(reminders, supportsEmailReminder)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };
        await HandleDialogPresentationAsync(dialog);
        return dialog.Result;
    }

    public async Task<CalendarPrintDialogResult?> ShowCalendarPrintDialogAsync(CalendarPrintOptions defaults, CalendarPrintRangeContext context)
    {
        var dialog = new CalendarPrintDialog(defaults, context)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };
        await HandleDialogPresentationAsync(dialog);
        return dialog.Result;
    }

    public async Task<FolderRenameDialogResult?> ShowRenameFolderDialogAsync(string folderName, string? displayName, bool canRenameOnServer)
    {
        var dialog = new RenameFolderDialog(folderName, displayName, canRenameOnServer)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };
        await HandleDialogPresentationAsync(dialog);
        return dialog.Result;
    }

    public Task<AccountTaskList?> ShowTaskListPickerDialogAsync(
        IReadOnlyList<AccountTaskList> taskLists,
        IReadOnlyList<MailAccount> accounts)
        => ShowTaskListPickerDialogAsync(taskLists, accounts, null);

    public async Task<AccountTaskList?> ShowTaskListPickerDialogAsync(
        IReadOnlyList<AccountTaskList> taskLists,
        IReadOnlyList<MailAccount> accounts,
        string? title)
    {
        var dialog = new TaskListPickerDialog(taskLists, accounts, title)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);
        return dialog.PickedList;
    }

    public async Task<TaskFromItemResult?> ShowCreateTaskFromItemDialogAsync(TaskFromItemDraft draft)
    {
        var dialog = new CreateTaskFromItemDialog(draft)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };
        await HandleDialogPresentationAsync(dialog);
        return dialog.Result;
    }

    public async Task<AccountCalendarPickingResult> ShowSingleCalendarPickerDialogAsync(List<CalendarPickerAccountGroup> availableCalendarGroups)
    {
        var calendarPicker = new SingleCalendarPickerDialog(availableCalendarGroups)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(calendarPicker);

        return new AccountCalendarPickingResult(calendarPicker.PickedCalendar, calendarPicker.ShouldNavigateToCalendarSettings);
    }

    public async Task<AccountSignature?> ShowSignatureEditorDialog(AccountSignature? signatureModel = null)
    {
        SignatureEditorDialog signatureEditorDialog;
        if (signatureModel != null)
        {
            signatureEditorDialog = new SignatureEditorDialog(signatureModel)
            {
                RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
            };
        }
        else
        {
            signatureEditorDialog = new SignatureEditorDialog()
            {
                RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
            };
        }

        var result = await HandleDialogPresentationAsync(signatureEditorDialog);

        return result == ContentDialogResult.Primary ? signatureEditorDialog.Result : null!;
    }

    public async Task ShowMessageSourceDialogAsync(string messageSource)
    {
        var dialog = new MessageSourceDialog()
        {
            MessageSource = messageSource,
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);
    }

    public async Task ShowImapValidationFailedDialogAsync(string errorMessage, string protocolLog)
    {
        var dialog = new ImapValidationFailedDialog
        {
            ErrorMessage = errorMessage,
            ProtocolLog = protocolLog,
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);
    }

    public async Task<List<MailClientImportCandidate>?> ShowMailClientImportDialogAsync()
    {
        var model = new MailClientImportDialogModel(WinoApplication.Current.Services.GetRequiredService<IMailClientAccountImportService>());
        var dialog = new MailClientImportDialog(model)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        var result = await HandleDialogPresentationAsync(dialog);

        return result == ContentDialogResult.Primary ? model.GetSelectedCandidates() : null;
    }

    public async Task<MailFileImportRequest?> ShowMailFileImportDialogAsync(string filePath)
    {
        var model = new MailFileImportDialogModel(WinoApplication.Current.Services.GetRequiredService<IMailFileImportService>(), filePath);
        var dialog = new MailFileImportDialog(model)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        var result = await HandleDialogPresentationAsync(dialog);

        return result == ContentDialogResult.Primary ? model.CreateRequest() : null;
    }

    /// <remarks>
    /// The dialog reads the current layout itself, because the flat account list the settings pages pass
    /// does not carry the groups.
    /// </remarks>
    public async Task ShowAccountReorderDialogAsync(ObservableCollection<IAccountProviderDetailViewModel> availableAccounts)
    {
        var accountService = WinoApplication.Current.Services.GetRequiredService<IAccountService>();
        var accounts = await accountService.GetAccountsAsync();
        var groups = await accountService.GetAccountGroupsAsync();
        var items = AccountReorderItem.FromLayout(AccountLayoutBuilder.Build(accounts, groups));

        var accountReorderDialog = new AccountReorderDialog(items)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        var result = await HandleDialogPresentationAsync(accountReorderDialog);

        if (result != ContentDialogResult.Primary)
            return;

        try
        {
            await accountService.SaveAccountLayoutOrderAsync(AccountReorderItem.ToOrder(items));
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Could not save the account order.");
            InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
    }

#pragma warning disable CS8625 // Cannot convert null literal to non-nullable reference type.
    public async Task<KeyboardShortcutDialogResult> ShowKeyboardShortcutDialogAsync(KeyboardShortcut? existingShortcut = null)
#pragma warning restore CS8625
    {
        var dialog = new KeyboardShortcutDialog(existingShortcut)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<WinoAccount?> ShowWinoAccountRegistrationDialogAsync()
    {
        var dialog = new WinoAccountRegistrationDialog(_winoAccountProfileService, _winoAccountExternalSignInService)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        // Sign in with Microsoft, Google or Apple ends signed in; the e-mail form ends with a confirmation mail.
        if (dialog.Result != null)
            return dialog.Result;

        if (!string.IsNullOrWhiteSpace(dialog.ConfirmationEmailAddress))
        {
            await ShowMessageAsync(
                string.Format(Translator.WinoAccount_EmailConfirmationSentDialog_Message, dialog.ConfirmationEmailAddress),
                Translator.WinoAccount_EmailConfirmationSentDialog_Title);
        }

        return null;
    }

    public async Task<WinoAccount?> ShowWinoAccountLoginDialogAsync()
    {
        var dialog = new WinoAccountLoginDialog(_winoAccountProfileService, _winoAccountExternalSignInService)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        var result = await HandleDialogPresentationAsync(dialog);

        if (dialog.EmailConfirmationRequiredDetails != null && !string.IsNullOrWhiteSpace(dialog.PendingConfirmationEmailAddress))
        {
            var confirmationDialog = new WinoAccountEmailConfirmationRequiredDialog(
                _winoAccountProfileService,
                dialog.PendingConfirmationEmailAddress,
                dialog.EmailConfirmationRequiredDetails)
            {
                RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
            };

            await HandleDialogPresentationAsync(confirmationDialog);

            if (confirmationDialog.ResendSucceeded)
            {
                await ShowMessageAsync(
                    string.Format(Translator.WinoAccount_EmailConfirmationResentDialog_Message, dialog.PendingConfirmationEmailAddress),
                    Translator.WinoAccount_EmailConfirmationResentDialog_Title);
            }

            return null;
        }

        if (!string.IsNullOrWhiteSpace(dialog.PasswordResetEmailAddress))
        {
            await ShowMessageAsync(
                string.Format(Translator.WinoAccount_ForgotPasswordDialog_SuccessMessage, dialog.PasswordResetEmailAddress),
                Translator.WinoAccount_ForgotPasswordDialog_SuccessTitle);

            return null;
        }

        return dialog.Result;
    }

    public async Task<bool> ShowWinoAccountExportDialogAsync()
    {
        var dialog = new WinoAccountSyncExportDialog
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        return await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary;
    }

    public async Task<string?> ShowCreateOpenPgpKeyDialogAsync(IReadOnlyList<string> addresses)
    {
        var dialog = new CreateOpenPgpKeyDialog(addresses)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        return await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary ? dialog.SelectedAddress : null;
    }

    public async Task<string?> ShowWinoAccountSyncSecretDialogAsync(SyncSnapshotSecretRequest request)
    {
        var dialog = new WinoAccountSyncSecretDialog(request)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<WinoPurchaseChoice?> ShowPurchaseWindowAsync(WinoPurchaseOffer offer)
    {
        using var viewModel = new WinoPurchaseViewModel(offer);
        var dialog = new PurchaseDialog(viewModel)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        return await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary ? viewModel.Choice : null;
    }

    public async Task<bool> ShowPurchaseCompletedAsync(WinoPurchaseCompletion completion)
    {
        var viewModel = new WinoPurchaseCompletedViewModel(completion);
        var dialog = new PurchaseCompletedDialog(viewModel)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        return await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary && viewModel.CanAddAccount;
    }

    public async Task<bool?> ShowAccessibilityModeOfferAsync()
    {
        var dialog = new AccessibilityModeOfferDialog
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        // Not now, Escape and closing the dialog are all an answer; the offer is never shown again.
        return await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary;
    }

    public async Task<bool?> ShowProductHuntLaunchAsync()
    {
        var dialog = new ProductHuntLaunchDialog
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        return await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary;
    }

    public async Task<bool> ShowOpenLinkConfirmationAsync(string? linkText, Uri originalUri, Uri cleanedUri, int removedParameterCount, string? browserName)
    {
        var dialog = new OpenLinkConfirmationDialog(linkText, originalUri, cleanedUri, removedParameterCount, browserName)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        return await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary;
    }

    public async Task<ActionCardOpenConfirmation> ShowActionCardOpenConfirmationAsync(string actionName, string senderName, Uri address)
    {
        var dialog = new ActionCardOpenDialog(actionName, senderName, address)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        var isConfirmed = await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary;

        return new ActionCardOpenConfirmation(isConfirmed, isConfirmed && dialog.DontAskAgain);
    }

    public async Task<DraftCheckDialogResult> ShowDraftCheckDialogAsync(IReadOnlyList<DraftCheckIssueItem> issues)
    {
        var dialog = new DraftCheckDialog(issues)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<string?> ShowPictureDescriptionDialogAsync(string? currentDescription)
    {
        var dialog = new PictureDescriptionDialog(currentDescription)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<PictureSize?> ShowPictureResizeDialogAsync(PictureSize currentSize)
    {
        var dialog = new PictureResizeDialog(currentSize)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<bool> ShowCautiousConfirmationDialogAsync(string title, string message, string confirmButtonText)
    {
        var informationContainer = new CustomMessageDialogInformationContainer(title, message, WinoCustomMessageDialogIcon.Warning, false);
        var dialog = new WinoMessageDialog(informationContainer,
                                           confirmButtonText,
                                           closeButtonText: Translator.Buttons_Cancel,
                                           defaultButton: ContentDialogButton.Close)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        return await HandleDialogPresentationAsync(dialog) == ContentDialogResult.Primary;
    }

    public async Task<EditorLinkCommandArgs?> ShowEditorLinkDialogAsync(string url, string text, bool isImageSelected)
    {
        var dialog = new EditorLinkDialog(url, text, isImageSelected)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<EditorImagePropertiesCommandArgs?> ShowEditorImagePropertiesDialogAsync(string altText, string linkUrl)
    {
        var dialog = new EditorImagePropertiesDialog(altText, linkUrl)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<EditorTableCommandArgs?> ShowEditorTableDialogAsync()
    {
        var dialog = new EditorTableDialog
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task ShowWinoAssistantDemoAsync()
    {
        var dialog = new WinoAssistantDemoDialog()
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);
    }

    public async Task<bool> ShowIntelligenceConsentPolicyDialogAsync(Uri? policyUri, Func<Task<bool>> acceptAsync)
    {
        var dialog = new IntelligenceConsentPolicyDialog(policyUri, acceptAsync)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.IsAccepted;
    }

    public async Task<bool> ShowRelayPolicyDialogAsync(Uri policyUri, Func<Task<bool>> acceptAsync)
    {
        var dialog = new RelayPolicyDialog(policyUri, acceptAsync)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.IsAccepted;
    }

    public ExternalBrowserAuthenticationDialog? OpenExternalBrowserAuthenticationDialog(ExternalBrowserAuthenticationRequest request, Action cancelRequested)
    {
        var dialog = new ExternalBrowserAuthenticationDialog
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme(),
            AuthorizationUri = request.AuthorizationUri,
            Message = string.Format(Translator.ExternalBrowserAuthenticationDialog_Message, request.ProviderDisplayName)
        };

        dialog.CancelRequested += (_, _) => cancelRequested();

        // The sign-in waits for the browser redirect, which the user completes away from Wino,
        // so the surface opens on the main window rather than whichever window was last active.
        return StartSessionDialog(dialog, WinoApplication.MainWindow?.Content?.XamlRoot) == null ? null : dialog;
    }

    public async Task<EmbeddedBrowserAuthResult> ShowEmbeddedBrowserSignInDialogAsync(Uri startUri, Uri redirectUri, CancellationToken cancellationToken)
    {
        var dialog = new EmbeddedBrowserSignInDialog(startUri, redirectUri)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        var dispatcherQueue = dialog.DispatcherQueue;
        using var cancellation = cancellationToken.Register(() =>
        {
            if (dispatcherQueue.HasThreadAccess)
                dialog.Cancel();
            else
                dispatcherQueue.TryEnqueue(dialog.Cancel);
        });

        await HandleDialogPresentationAsync(dialog);

        return dialog.Result;
    }

    public async Task<bool> ShowAppLockVerificationDialogAsync()
    {
        var dialog = new AppLockVerificationDialog(_appLockService)
        {
            RequestedTheme = ThemeService.RootTheme.ToWindowsElementTheme()
        };

        await HandleDialogPresentationAsync(dialog);

        return dialog.IsVerified;
    }
}
