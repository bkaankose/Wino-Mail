using Wino.Core.Domain.Enums;
using Wino.Mail.MacOS.Views.Settings;
using Wino.Mail.MacOS.Views.Settings.AccountPages;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>Settings window routes. Owned by the Settings feature.</summary>
public sealed partial class MacPageRegistry
{
    private static readonly WinoPage[] DeferredSettingsPages = [];

    // Pages being ported in their own partial files (MacPageRegistry.Settings.<Feature>.cs).
    partial void RegisterCalendarSettingsPages();
    partial void RegisterCategorySettingsPages();
    partial void RegisterSmimeSettingsPages();
    partial void RegisterBackupSettingsPages();
    partial void RegisterWinoAccountPages();
    partial void RegisterCompanionSettingsPages();
    partial void RegisterVoiceSettingsPages();
    partial void RegisterAccountExtrasSettingsPages();
    partial void RegisterSignatureSettingsPages();
    partial void RegisterFilterSettingsPages();
    partial void RegisterTemplateSettingsPages();
    partial void RegisterThemeSettingsPages();

    partial void RegisterSettingsPages()
    {
        // The Windows home grid and shell mode open the Settings window at its default page.
        Register<SettingsPlaceholderViewController>(WinoPage.SettingOptionsPage, MacPageHost.SettingsWindow);
        Register<SettingsPlaceholderViewController>(WinoPage.SettingsPage, MacPageHost.SettingsWindow);

        Register<AppPreferencesPageViewController>(WinoPage.AppPreferencesPage, MacPageHost.SettingsWindow);
        Register<OnDeviceAiPageViewController>(WinoPage.OnDeviceAiPage, MacPageHost.SettingsWindow);
        Register<McpServerPageViewController>(WinoPage.McpServerPage, MacPageHost.SettingsWindow);
        Register<MessageListPageViewController>(WinoPage.MessageListPage, MacPageHost.SettingsWindow);
        Register<AboutPageViewController>(WinoPage.AboutPage, MacPageHost.SettingsWindow);
        Register<PersonalizationPageViewController>(WinoPage.PersonalizationPage, MacPageHost.SettingsWindow);
        Register<PrivacySecurityPageViewController>(WinoPage.PrivacySecurityPage, MacPageHost.SettingsWindow);
        Register<RemoteContentRulesPageViewController>(WinoPage.RemoteContentRulesPage, MacPageHost.SettingsWindow);
        Register<ManageAccountsPageViewController>(WinoPage.ManageAccountsPage, MacPageHost.SettingsWindow);
        Register<ManageAccountsPageViewController>(WinoPage.AccountManagementPage, MacPageHost.SettingsWindow);
        Register<AccountHubPageViewController>(WinoPage.AccountDetailsPage, MacPageHost.SettingsWindow);
        Register<AccountMailPageViewController>(WinoPage.AccountMailSettingsPage, MacPageHost.SettingsWindow);
        Register<AccountCalendarPageViewController>(WinoPage.AccountCalendarSettingsPage, MacPageHost.SettingsWindow);
        Register<AddCalendarPageViewController>(WinoPage.AddCalendarPage, MacPageHost.SettingsWindow);
        Register<AccountPeoplePageViewController>(WinoPage.AccountPeopleSettingsPage, MacPageHost.SettingsWindow);
        Register<AccountToDoPageViewController>(WinoPage.AccountToDoSettingsPage, MacPageHost.SettingsWindow);
        Register<AccountSignInPageViewController>(WinoPage.AccountSignInPage, MacPageHost.SettingsWindow);
        Register<AccountTroubleshootingPageViewController>(WinoPage.AccountTroubleshootingPage, MacPageHost.SettingsWindow);
        Register<MailPreferencesPageViewController>(WinoPage.MailPreferencesPage, MacPageHost.SettingsWindow);
        Register<ReadComposePanePageViewController>(WinoPage.ReadComposePanePage, MacPageHost.SettingsWindow);
        Register<ReaderActionsPageViewController>(WinoPage.ReaderActionsPage, MacPageHost.SettingsWindow);
        Register<NotificationSettingsPageViewController>(WinoPage.NotificationSettingsPage, MacPageHost.SettingsWindow);
        Register<CustomNotificationSoundsPageViewController>(WinoPage.CustomNotificationSoundsPage, MacPageHost.SettingsWindow);
        Register<UnreadBadgeSettingsPageViewController>(WinoPage.UnreadBadgeSettingsPage, MacPageHost.SettingsWindow);
        Register<ContactsPreferenceSettingsPageViewController>(WinoPage.ContactsPreferenceSettingsPage, MacPageHost.SettingsWindow);
        Register<ToDoPreferenceSettingsPageViewController>(WinoPage.ToDoPreferenceSettingsPage, MacPageHost.SettingsWindow);
        Register<StoragePageViewController>(WinoPage.StoragePage, MacPageHost.SettingsWindow);
        Register<AccessibilityPageViewController>(WinoPage.AccessibilityPage, MacPageHost.SettingsWindow);
        Register<KeyboardShortcutsPageViewController>(WinoPage.KeyboardShortcutsPage, MacPageHost.SettingsWindow);
        Register<CommandPaletteSettingsPageViewController>(WinoPage.CommandPaletteSettingsPage, MacPageHost.SettingsWindow);
        Register<CalendarPreferenceSettingsPageViewController>(WinoPage.CalendarPreferenceSettingsPage, MacPageHost.SettingsWindow);
        Register<CalendarPreferenceSettingsPageViewController>(WinoPage.CalendarSettingsPage, MacPageHost.SettingsWindow);
        Register<CalendarRenderingSettingsPageViewController>(WinoPage.CalendarRenderingSettingsPage, MacPageHost.SettingsWindow);
        Register<AliasManagementPageViewController>(WinoPage.AliasManagementPage, MacPageHost.SettingsWindow);
        Register<SharedMailboxesPageViewController>(WinoPage.SharedMailboxesPage, MacPageHost.SettingsWindow);
        Register<WinoIntelligencePageViewController>(WinoPage.WinoIntelligencePage, MacPageHost.SettingsWindow);
        Register<WinoIntelligenceManagementPageViewController>(WinoPage.WinoIntelligenceManagementPage, MacPageHost.SettingsWindow);

        RegisterCalendarSettingsPages();
        RegisterCategorySettingsPages();
        RegisterSmimeSettingsPages();
        RegisterBackupSettingsPages();
        RegisterWinoAccountPages();
        RegisterCompanionSettingsPages();
        RegisterVoiceSettingsPages();
        RegisterAccountExtrasSettingsPages();
        RegisterSignatureSettingsPages();
        RegisterFilterSettingsPages();
        RegisterTemplateSettingsPages();
        RegisterThemeSettingsPages();

        // Pages without a native implementation yet show a clear placeholder inside the window.
        foreach (var page in DeferredSettingsPages)
            Register<SettingsPlaceholderViewController>(page, MacPageHost.SettingsWindow);
    }
}
