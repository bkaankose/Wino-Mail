using Microsoft.Extensions.DependencyInjection;
using Wino.Mail.UIKit.Views.Settings;
using Wino.Mail.ViewModels.Lifecycle;
using Wino.Mail.UIKit.Views.Settings.WinoAccountSettings;

namespace Wino.Mail.UIKit;

/// <summary>
/// Settings sheet pages, Wino Account sheets and dialogs (the Mac MacViewModelRegistration.Settings*.cs). ViewModels
/// come from the shared RegisterWinoViewModels list; the idiom registries add the routes through
/// <see cref="SettingsPageRoutes.RegisterSettingsPages"/>.
/// <see cref="RegisterUIKitViews"/> calls <c>RegisterSettingsViews(services)</c>.
/// </summary>
public static partial class UIKitViewRegistration
{
    static partial void RegisterSettingsViews(IServiceCollection services);

    static partial void RegisterSettingsViews(IServiceCollection services)
    {
        services.AddSingleton<IApplicationLifecycleHook, SettingsLifecycleHook>();
        services.AddTransient<SettingsRootViewController>();
        services.AddTransient<AboutPageViewController>();
        services.AddTransient<AccountDetailsPageViewController>();
        services.AddTransient<AccountUnreadBadgePageViewController>();
        services.AddTransient<AliasManagementPageViewController>();
        services.AddTransient<SharedMailboxesPageViewController>();
        services.AddTransient<AppPreferencesPageViewController>();
        services.AddTransient<AutomaticRepliesPageViewController>();
        services.AddTransient<ApplicationThemeEditorPageViewController>();
        services.AddTransient<ApplicationThemeGalleryPageViewController>();
        services.AddTransient<CalendarAccountSettingsPageViewController>();
        services.AddTransient<CalendarPreferenceSettingsPageViewController>();
        services.AddTransient<CalendarRenderingSettingsPageViewController>();
        services.AddTransient<ContactsPreferenceSettingsPageViewController>();
        services.AddTransient<CreateEmailTemplatePageViewController>();
        services.AddTransient<EmailTemplatesPageViewController>();
        services.AddTransient<FolderCustomizationPageViewController>();
        services.AddTransient<IntelligenceCoveragePageViewController>();
        services.AddTransient<KeyboardShortcutsPageViewController>();
        services.AddTransient<MailCategoryManagementPageViewController>();
        services.AddTransient<MailClassificationPageViewController>();
        services.AddTransient<MailFilterEditorPageViewController>();
        services.AddTransient<MailFiltersPageViewController>();
        services.AddTransient<MailPreferencesPageViewController>();
        services.AddTransient<ManageAccountsPageViewController>();
        services.AddTransient<AccountGroupDetailsPageViewController>();
        services.AddTransient<MessageListPageViewController>();
        services.AddTransient<NotificationSettingsPageViewController>();
        services.AddTransient<PersonalizationPageViewController>();
        services.AddTransient<PrivacySecurityPageViewController>();
        services.AddTransient<ReadComposePanePageViewController>();
        services.AddTransient<ReaderActionsPageViewController>();
        services.AddTransient<RemoteContentRulesPageViewController>();
        services.AddTransient<SignatureManagementPageViewController>();
        services.AddTransient<StoragePageViewController>();
        services.AddTransient<ToDoPreferenceSettingsPageViewController>();
        services.AddTransient<UnreadBadgeSettingsPageViewController>();
        services.AddTransient<WinoAccountManagementPageViewController>();
        services.AddTransient<WinoIntelligenceManagementPageViewController>();
        services.AddTransient<WinoIntelligencePageViewController>();
        services.AddTransient<BusinessPageViewController>();
        services.AddTransient<VirtualFoldersPageViewController>();
        services.AddTransient<VirtualFolderEditorPageViewController>();
    }
}
