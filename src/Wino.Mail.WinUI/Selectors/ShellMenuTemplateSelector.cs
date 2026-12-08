#nullable enable

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Mail.ViewModels.MenuItems;

namespace Wino.Mail.WinUI.Selectors;

/// <summary>
/// Maps a navigation menu item to one of the templates supplied by the shell's resource dictionary.
/// </summary>
public sealed partial class ShellMenuTemplateSelector : DataTemplateSelector
{
    public DataTemplate? SeperatorTemplate { get; set; }
    public DataTemplate? ShellSectionHeaderTemplate { get; set; }
    public DataTemplate? RatingItemTemplate { get; set; }
    public DataTemplate? SettingsShellSectionItemTemplate { get; set; }
    public DataTemplate? SettingsShellGroupItemTemplate { get; set; }
    public DataTemplate? SettingsShellPageItemTemplate { get; set; }
    public DataTemplate? SettingsShellWinoAccountItemTemplate { get; set; }
    public DataTemplate? SettingsShellWinoIntelligenceItemTemplate { get; set; }
    public DataTemplate? CalendarDatePickerTemplate { get; set; }
    public DataTemplate? AccountCalendarGroupTemplate { get; set; }
    public DataTemplate? UngroupedCalendarTemplate { get; set; }
    public DataTemplate? CalendarNewEventTemplate { get; set; }
    public DataTemplate? NewContactTemplate { get; set; }
    public DataTemplate? NewAddressListTemplate { get; set; }
    public DataTemplate? NewAddressBookTemplate { get; set; }
    public DataTemplate? NewTaskListTemplate { get; set; }
    public DataTemplate? MyDayTaskTemplate { get; set; }
    public DataTemplate? PlannedTaskTemplate { get; set; }
    public DataTemplate? ImportantTaskTemplate { get; set; }
    public DataTemplate? FlaggedMailTaskTemplate { get; set; }
    public DataTemplate? SharedAccountMenuTemplate { get; set; }
    public DataTemplate? SharedCompactAccountMenuTemplate { get; set; }
    public DataTemplate? TreeAccountMenuTemplate { get; set; }
    public DataTemplate? TreeCompactAccountMenuTemplate { get; set; }
    public DataTemplate? AccountTaskListGroupTemplate { get; set; }
    public DataTemplate? AccountGroupTemplate { get; set; }
    public DataTemplate? AccountTaskListTemplate { get; set; }
    public DataTemplate? ContactFilterTemplate { get; set; }
    public DataTemplate? ContactCategoryFilterTemplate { get; set; }
    public DataTemplate? ContactCategoriesExpanderTemplate { get; set; }
    public DataTemplate? CreateNewMailTemplate { get; set; }
    public DataTemplate? MergedAccountTemplate { get; set; }
    public DataTemplate? MergedAccountMoreFolderItemTemplate { get; set; }
    public DataTemplate? MergedAccountFolderMenuItemTemplate { get; set; }
    public DataTemplate? MailCategoryMenuTemplate { get; set; }
    public DataTemplate? MergedMailCategoryMenuTemplate { get; set; }
    public DataTemplate? SnoozedMenuTemplate { get; set; }
    public DataTemplate? VirtualFolderMenuTemplate { get; set; }
    public DataTemplate? FolderMenuTemplate { get; set; }
    public DataTemplate? FixMissingFolderConfigTemplate { get; set; }
    public DataTemplate? FixRemovedByAdministratorTemplate { get; set; }
    public DataTemplate? FixAuthenticationIssueTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => GetTemplate(item);

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);

    private DataTemplate? GetTemplate(object item) => item switch
    {
        // Shared
        SeperatorItem => SeperatorTemplate,
        AccountGroupMenuItem => AccountGroupTemplate,
        ShellSectionHeaderMenuItem => ShellSectionHeaderTemplate,
        RateMenuItem => RatingItemTemplate,

        // Settings
        SettingsShellSectionMenuItem => SettingsShellSectionItemTemplate,
        SettingsShellGroupMenuItem => SettingsShellGroupItemTemplate,
        SettingsShellPageMenuItem settingsShellPageMenuItem => GetSettingsPageTemplate(settingsShellPageMenuItem),

        // Calendar
        CalendarDatePickerMenuItem => CalendarDatePickerTemplate,
        AccountCalendarGroupMenuItem => AccountCalendarGroupTemplate,
        CalendarAccountMenuItem => SharedAccountMenuTemplate,
        UngroupedCalendarMenuItem => UngroupedCalendarTemplate,
        NewCalendarEventMenuItem => CalendarNewEventTemplate,

        // Contacts
        NewContactMenuItem => NewContactTemplate,
        NewAddressListMenuItem => NewAddressListTemplate,
        NewAddressBookMenuItem => NewAddressBookTemplate,
        NewTaskListMenuItem => NewTaskListTemplate,
        MyDayTaskMenuItem => MyDayTaskTemplate,
        PlannedTaskMenuItem => PlannedTaskTemplate,
        ImportantTaskMenuItem => ImportantTaskTemplate,
        FlaggedMailTaskMenuItem => FlaggedMailTaskTemplate,
        AccountTaskListAccountMenuItem => GetAccountTemplate(),
        AccountTaskListGroupMenuItem => AccountTaskListGroupTemplate,
        AccountTaskListMenuItem => AccountTaskListTemplate,
        ContactCategoriesExpanderMenuItem => ContactCategoriesExpanderTemplate,
        ContactFilterViewModel { HasAccountIcon: true } => GetAccountTemplate(),
        ContactFilterViewModel { IsCategory: true } => ContactCategoryFilterTemplate,
        ContactFilterViewModel => ContactFilterTemplate,

        // Mail. NewCalendarEventMenuItem derives from NewMailMenuItem, so it must be
        // matched before this arm is reached.
        NewMailMenuItem => CreateNewMailTemplate,
        AccountMenuItem { IsTreeNode: true } => IsCompactAccountMenuEnabled() ? TreeCompactAccountMenuTemplate : TreeAccountMenuTemplate,
        AccountMenuItem => GetAccountTemplate(),
        MergedAccountMenuItem => MergedAccountTemplate,
        MergedAccountMoreFolderMenuItem => MergedAccountMoreFolderItemTemplate,
        MergedAccountFolderMenuItem => MergedAccountFolderMenuItemTemplate,
        MailCategoryMenuItem => MailCategoryMenuTemplate,
        MergedMailCategoryMenuItem => MergedMailCategoryMenuTemplate,
        VirtualFolderMenuItem => VirtualFolderMenuTemplate,
        SnoozedMenuItemBase => SnoozedMenuTemplate,
        FolderMenuItem => FolderMenuTemplate,
        FixAccountIssuesMenuItem fixAccountIssuesMenuItem => fixAccountIssuesMenuItem.Account.AttentionReason switch
        {
            AccountAttentionReason.MissingSystemFolderConfiguration => FixMissingFolderConfigTemplate,
            AccountAttentionReason.RemovedByAdministrator => FixRemovedByAdministratorTemplate,
            _ => FixAuthenticationIssueTemplate
        },

        _ => null
    };

    private DataTemplate? GetSettingsPageTemplate(SettingsShellPageMenuItem item)
    {
        if (string.Equals(item.Title, Translator.WinoAccount_SettingsSection_Title, System.StringComparison.Ordinal))
            return SettingsShellWinoAccountItemTemplate;

        if (string.Equals(item.Title, Translator.WinoIntelligence_SettingsTitle, System.StringComparison.Ordinal))
            return SettingsShellWinoIntelligenceItemTemplate;

        return SettingsShellPageItemTemplate;
    }

    private static bool IsCompactAccountMenuEnabled()
        => WinoApplication.Current.Services.GetRequiredService<IPreferencesService>().IsCompactAccountMenuItemEnabled;

    private DataTemplate? GetAccountTemplate()
        => IsCompactAccountMenuEnabled() ? SharedCompactAccountMenuTemplate : SharedAccountMenuTemplate;
}
