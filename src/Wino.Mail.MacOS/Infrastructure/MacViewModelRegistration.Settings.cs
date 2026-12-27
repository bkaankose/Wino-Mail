using Microsoft.Extensions.DependencyInjection;
using Wino.Mail.MacOS.Views.Settings;
using Wino.Mail.MacOS.Views.Settings.AccountPages;
using Wino.Mail.ViewModels;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>Settings window views and ViewModels. Owned by the Settings feature.</summary>
public static partial class MacViewModelRegistration
{
    static partial void RegisterThemeSettingsViews(IServiceCollection services);

    static partial void RegisterSettingsViews(IServiceCollection services)
    {
        RegisterThemeSettingsViews(services);
        services.AddSingleton<SettingsWindowPresenter>();
        services.AddSingleton<ISettingsWindowPresenter>(provider => provider.GetRequiredService<SettingsWindowPresenter>());

        // ViewModels come from the shared RegisterWinoViewModels list.
        services.AddTransient<AboutPageViewController>();
        services.AddTransient<AppPreferencesPageViewController>();
        services.AddTransient<McpServerPageViewController>();
        services.AddTransient<MessageListPageViewController>();
        services.AddTransient<PersonalizationPageViewController>();
        services.AddTransient<ManageAccountsPageViewController>();
        services.AddTransient<AccountHubPageViewController>();
        services.AddTransient<AccountMailPageViewController>();
        services.AddTransient<AccountCalendarPageViewController>();
        services.AddTransient<AddCalendarPageViewController>();
        services.AddTransient<AccountPeoplePageViewController>();
        services.AddTransient<AccountToDoPageViewController>();
        services.AddTransient<AccountSignInPageViewController>();
        services.AddTransient<AccountTroubleshootingPageViewController>();
        services.AddTransient<MailPreferencesPageViewController>();
        services.AddTransient<ReadComposePanePageViewController>();
        services.AddTransient<PrivacySecurityPageViewController>();
        services.AddTransient<VoiceControlSettingsPageViewController>();
        services.AddTransient<VoiceBrainPageViewController>();
        services.AddTransient<RemoteContentRulesPageViewController>();
        services.AddTransient<ReaderActionsPageViewController>();
        services.AddTransient<NotificationSettingsPageViewController>();
        services.AddTransient<CustomNotificationSoundsPageViewController>();
        services.AddTransient<UnreadBadgeSettingsPageViewController>();
        services.AddTransient<ContactsPreferenceSettingsPageViewController>();
        services.AddTransient<ToDoPreferenceSettingsPageViewController>();
        services.AddTransient<StoragePageViewController>();
        services.AddTransient<AccessibilityPageViewController>();
        services.AddTransient<KeyboardShortcutsPageViewController>();
        services.AddTransient<CommandPaletteSettingsPageViewController>();
        services.AddTransient<OnDeviceAiPageViewController>();
        services.AddTransient<CalendarPreferenceSettingsPageViewController>();
        services.AddTransient<CalendarRenderingSettingsPageViewController>();
        services.AddTransient<AliasManagementPageViewController>();
        services.AddTransient<SharedMailboxesPageViewController>();
        services.AddTransient<WinoIntelligencePageViewController>();
        services.AddTransient<WinoIntelligenceManagementPageViewController>();
        services.AddTransient<MailClassificationPageViewController>();
#if DEBUG
        WinoIntelligenceDebug.Register();
        SharedMailboxesDebug.Register();
        Views.Account.WinoAccountSheetsDebug.Register();
#endif
    }
}
