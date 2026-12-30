using System;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Intelligence;
using Wino.Mail.ViewModels.Settings;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Interfaces;
using Wino.Mail.ViewModels.Calendar.Services;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Shell;
using Wino.Mail.ViewModels.Shell.Contracts;

namespace Wino.Mail.ViewModels;

/// <summary>
/// The one ViewModel registration list every application head calls. Lifetimes are the WinUI ones:
/// mode providers and page-level state that must survive window recreation are singletons, pages
/// are transient, and the app shell host is transient so a new window always gets a fresh shell.
/// Heads register only their views, dialogs, navigation and platform services on top of this.
/// </summary>
public static class WinoViewModelRegistration
{
    public static IServiceCollection RegisterWinoViewModels(this IServiceCollection services)
    {
        // Calendar state and formatting services the calendar ViewModels depend on.
        services.AddSingleton<IAccountCalendarStateService, AccountCalendarStateService>();
        services.AddSingleton<IDateContextProvider, SystemDateContextProvider>();
        services.AddSingleton<ICalendarRangeTextFormatter, CalendarRangeTextFormatter>();

        // The questions and notices of the request pipeline and the sync snapshot's theme and layout. The backend
        // asks and shows nothing; these hold the dialog and theme services for the ViewModels that start the work.
        services.AddTransient<Requests.WinoRequestCoordinator>();
        services.AddTransient<Links.ConnectedItemsCoordinator>();
        services.AddSingleton<Suggestions.SuggestionDismissals>();
        services.AddSingleton<Suggestions.AfterSendSuggestionActions>();
        services.AddTransient<Requests.MailTriageCoordinator>();
        services.AddTransient<Settings.AppearanceSnapshotService>();

        // Notification actions run the same coordinator a page uses, so they ask and report the same way.
        services.AddTransient<INotificationResponseService, Activation.NotificationResponseService>();

        // Read by the companion and, on Windows, by the widgets and the Live Tile.
        services.AddSingleton<Companion.CompanionContentService>();
        services.AddSingleton<Calendar.Printing.CalendarPrintService>();

        // Every mode pane shows the same expansion for an account group.
        services.AddSingleton<AccountGroupExpansionStore>();
        services.AddSingleton<AccountTreeExpansionStore>();

        // Mode providers remain application services so background synchronization can keep
        // running; the app shell owns window-specific binding state and dies with its window.
        services.AddSingleton<MailAppShellViewModel>();
        services.AddSingleton<CalendarAppShellViewModel>();
        services.AddSingleton<SettingsMenuProvider>();
        services.AddSingleton<ContactsPageViewModel>();
        services.AddSingleton<FlaggedMail.FlaggedMailListViewModel>();
        services.AddSingleton<ToDoPageViewModel>();
        services.AddSingleton<CalendarPageViewModel>();
        services.AddSingleton<Calendar.CalendarDueTasksViewModel>();
        services.AddSingleton<IShellMenuProviderResolver>(provider => new ShellMenuProviderResolver(
            () => provider.GetRequiredService<IMailShellClient>(),
            () => provider.GetRequiredService<ICalendarShellClient>(),
            () => provider.GetRequiredService<ContactsPageViewModel>(),
            () => provider.GetRequiredService<ToDoPageViewModel>(),
            () => provider.GetRequiredService<SettingsMenuProvider>()));
        services.AddTransient<WinoAppShellViewModel>();
        services.AddSingleton<IMailShellClient>(provider => provider.GetRequiredService<MailAppShellViewModel>());
        services.AddSingleton<ICalendarShellClient>(provider => provider.GetRequiredService<CalendarAppShellViewModel>());

        // Breaks the calendar shell / calendar page constructor cycle and keeps the whole
        // calendar object graph out of a session that never opens the calendar.
        services.AddSingleton(provider => new Lazy<CalendarPageViewModel>(provider.GetRequiredService<CalendarPageViewModel>));

        // Onboarding.
        services.AddSingleton<WelcomeWizardContext>();
        services.AddTransient<WelcomeHostPageViewModel>();
        services.AddTransient<WelcomePageV2ViewModel>();
        services.AddTransient<ProviderSelectionPageViewModel>();
        services.AddTransient<AccountSetupPageViewModel>();
        services.AddTransient<AccountSetupProgressPageViewModel>();
        services.AddTransient<SpecialImapCredentialsPageViewModel>();
        services.AddTransient<ImapCalDavSettingsPageViewModel>();
        services.AddTransient<ExchangeSettingsPageViewModel>();

        // Mail.
        services.AddTransient<MailListPageViewModel>();
        services.AddTransient<MailRenderingPageViewModel>();
        services.AddTransient<ComposePageViewModel>();
        services.AddTransient<IdlePageViewModel>();
        services.AddTransient<WinoIntelligenceHeaderPresenter>();
        services.AddTransient<TestPageViewModel>();

        // Calendar and contacts.
        services.AddTransient<EventDetailsPageViewModel>();
        services.AddTransient<CalendarEventComposePageViewModel>();
        services.AddTransient<ContactEditPageViewModel>();

        // The command palette. Each head creates its CommandPaletteController once its palette window exists.
        services.AddSingleton<CommandPalette.CommandPaletteService>();
        services.AddSingleton<CommandPalette.ICommandPaletteService>(provider => provider.GetRequiredService<CommandPalette.CommandPaletteService>());
        services.AddSingleton<CommandPalette.CommandPaletteViewModel>();

        // Extras.
        services.AddTransient<DailyBriefingPanelViewModel>();
        services.AddTransient<BriefingOpenItemsPanelViewModel>();
        services.AddTransient<Common.Attachments.MailAttachmentActions>();
        services.AddTransient<PersonHubViewModel>();
        services.AddTransient<AgendaPaneViewModel>();
        services.AddTransient<WhatsNewPageViewModel>();

        // Settings shell and pages (Windows group order).
        services.AddTransient<SettingsDialogViewModel>();
        services.AddTransient<SettingsPageViewModel>();
        services.AddTransient<SettingOptionsPageViewModel>();
        services.AddTransient<AboutPageViewModel>();
        services.AddTransient<AppPreferencesPageViewModel>();
        services.AddTransient<PersonalizationPageViewModel>();
        services.AddTransient<ApplicationThemeGalleryPageViewModel>();
        services.AddTransient<ApplicationThemeEditorPageViewModel>();
        services.AddTransient<PrivacySecurityPageViewModel>();
        services.AddTransient<AppLockPageViewModel>();
        services.AddTransient<Mcp.McpServerSettingsViewModel>();
        services.AddTransient<Mcp.McpApprovalViewModel>();
        services.AddTransient<VoiceControlSettingsPageViewModel>();
        services.AddTransient<VoiceBrainPageViewModel>();
        services.AddTransient<RemoteContentRulesPageViewModel>();
        services.AddTransient<MailPreferencesPageViewModel>();
        services.AddTransient<MessageListPageViewModel>();
        services.AddTransient<ReadComposePanePageViewModel>();
        services.AddTransient<ReaderActionsPageViewModel>();
        services.AddTransient<NotificationSettingsPageViewModel>();
        services.AddTransient<CustomNotificationSoundsPageViewModel>();
        services.AddTransient<UnreadBadgeSettingsPageViewModel>();
        services.AddTransient<AccountUnreadBadgePageViewModel>();
        services.AddTransient<KeyboardShortcutsPageViewModel>();
        services.AddTransient<CommandPalette.CommandPaletteSettingsPageViewModel>();
        services.AddTransient<DeviceAi.OnDeviceAiSettingsViewModel>();
        services.AddTransient<AiFeaturesPageViewModel>();
        services.AddTransient<AccessibilityPageViewModel>();
        services.AddSingleton<AccessibilityAnnouncements>();
        services.AddSingleton<AccessibilityModeOffer>();
        services.AddSingleton<ProductHuntLaunchAnnouncement>();
        services.AddTransient<BackupRestorePageViewModel>();
        services.AddTransient<CompanionSettingsPageViewModel>();
        services.AddTransient<StoragePageViewModel>();
        services.AddTransient<AccountManagementViewModel>();
        services.AddTransient<AccountDetailsPageViewModel>();
        services.AddTransient<AccountAppChangeCoordinator>();
        services.AddTransient<AccountHubPageViewModel>();
        services.AddTransient<AccountMailSettingsPageViewModel>();
        services.AddTransient<AccountCalendarSettingsPageViewModel>();
        services.AddTransient<AddCalendarPageViewModel>();
        services.AddTransient<AccountPeopleSettingsPageViewModel>();
        services.AddTransient<AccountToDoSettingsPageViewModel>();
        services.AddTransient<AccountSignInPageViewModel>();
        services.AddTransient<AccountTroubleshootingPageViewModel>();
        services.AddTransient<AccountGroupDetailsPageViewModel>();
        services.AddTransient<FolderCustomizationPageViewModel>();
        services.AddTransient<AliasManagementPageViewModel>();
        services.AddTransient<SharedMailboxesPageViewModel>();
        services.AddTransient<MailCategoryManagementPageViewModel>();
        services.AddTransient<SignatureManagementPageViewModel>();
        services.AddTransient<SignatureAndEncryptionPageViewModel>();
        services.AddTransient<MailFiltersPageViewModel>();
        services.AddTransient<AutomaticRepliesPageViewModel>();
        services.AddSingleton<AutomaticReplyNoticeDismissals>();
        services.AddTransient<MailFilterEditorPageViewModel>();
        services.AddTransient<VirtualFoldersPageViewModel>();
        services.AddTransient<MailingListsPageViewModel>();
        services.AddTransient<VirtualFolderEditorPageViewModel>();
        services.AddTransient<EmailTemplatesPageViewModel>();
        services.AddTransient<CreateEmailTemplatePageViewModel>();
        services.AddTransient<WinoAccountManagementPageViewModel>();
        services.AddTransient<WinoIntelligenceManagementPageViewModel>();
        services.AddTransient<IntelligenceAccountPageViewModel>();
        services.AddTransient<IntelligenceCoveragePageViewModel>();
        services.AddTransient<CalendarPreferenceSettingsPageViewModel>();
        services.AddTransient<CalendarRenderingSettingsPageViewModel>();
        services.AddTransient<CalendarAccountSettingsPageViewModel>();
        services.AddTransient<ContactsPreferenceSettingsPageViewModel>();
        services.AddTransient<ToDoPreferenceSettingsPageViewModel>();
        return services;
    }
}
