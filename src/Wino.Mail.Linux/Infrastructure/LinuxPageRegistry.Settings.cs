using Wino.Core.Domain.Enums;
using Wino.Mail.Linux.Views.Settings;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class LinuxPageRegistry
{
    private static readonly WinoPage[] SettingsPages =
    [
        WinoPage.SettingOptionsPage,
        WinoPage.SettingsPage,
        WinoPage.ManageAccountsPage,
        WinoPage.AccountManagementPage,
        WinoPage.AccountDetailsPage,
        WinoPage.AccountMailSettingsPage,
        WinoPage.AccountCalendarSettingsPage,
        WinoPage.AccountPeopleSettingsPage,
        WinoPage.AccountToDoSettingsPage,
        WinoPage.AccountSignInPage,
        WinoPage.AccountTroubleshootingPage,
        WinoPage.MergedAccountDetailsPage,
        WinoPage.AliasManagementPage,
        WinoPage.SignatureManagementPage,
        WinoPage.FolderCustomizationPage,
        WinoPage.MailCategoryManagementPage,
        WinoPage.MailFiltersPage,
        WinoPage.MailFilterEditorPage,
        WinoPage.MailingListsPage,
        WinoPage.VirtualFoldersPage,
        WinoPage.VirtualFolderEditorPage,
        WinoPage.AccountUnreadBadgePage,
        WinoPage.WinoAccountManagementPage,
        WinoPage.WinoIntelligencePage,
        WinoPage.WinoIntelligenceManagementPage,
        WinoPage.MailClassificationPage,
        WinoPage.AppPreferencesPage,
        WinoPage.CommandPaletteSettingsPage,
        WinoPage.OnDeviceAiPage,
        WinoPage.NotificationSettingsPage,
        WinoPage.CustomNotificationSoundsPage,
        WinoPage.PersonalizationPage,
        WinoPage.ApplicationThemeGalleryPage,
        WinoPage.ApplicationThemeEditorPage,
        WinoPage.AppLockPage,
        WinoPage.AccessibilityPage,
        WinoPage.KeyboardShortcutsPage,
        WinoPage.McpServerPage,
        WinoPage.BackupRestorePage,
        WinoPage.AboutPage,
        WinoPage.MailPreferencesPage,
        WinoPage.MessageListPage,
        WinoPage.UnreadBadgeSettingsPage,
        WinoPage.ReadComposePanePage,
        WinoPage.ReaderActionsPage,
        WinoPage.PrivacySecurityPage,
        WinoPage.RemoteContentRulesPage,
        WinoPage.SignatureAndEncryptionPage,
        WinoPage.EmailTemplatesPage,
        WinoPage.CreateEmailTemplatePage,
        WinoPage.StoragePage,
        WinoPage.CalendarSettingsPage,
        WinoPage.CalendarPreferenceSettingsPage,
        WinoPage.CalendarRenderingSettingsPage,
        WinoPage.CalendarAccountSettingsPage,
        WinoPage.ContactsPreferenceSettingsPage,
        WinoPage.ToDoPreferenceSettingsPage,
    ];

    // Runs first among the settings hooks, so later settings hooks overwrite the placeholder; a page another area
    // registered earlier for another host is kept.
    partial void RegisterSettingsPages()
    {
        foreach (var page in SettingsPages)
        {
            if (!_pages.ContainsKey(page)) Register<SettingsPlaceholderView>(page, LinuxPageHost.Settings);
        }
    }
}
