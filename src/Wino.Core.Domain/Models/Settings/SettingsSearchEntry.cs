using System;
using System.Collections.Generic;
using System.Linq;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Navigation;

namespace Wino.Core.Domain.Models.Settings;

/// <summary>An option of a <see cref="SettingsSearchEntryKind.Choice"/> entry: the stored value and its title.</summary>
public sealed record SettingsSearchOption(string Value, string Title);

/// <summary>
/// One searchable settings entry: a page of the settings pane, a separator, or a single setting on a page. A setting's
/// <see cref="PageType"/> is the page that shows it, so anything that navigates by page opens the right one.
/// </summary>
public sealed class SettingsSearchEntry(
    WinoPage? pageType,
    string title,
    string description,
    WinoIconGlyph icon = WinoIconGlyph.None,
    bool isSeparator = false,
    string searchKeywords = "",
    SettingsNavigationRoute navigationRoute = null,
    string id = null,
    SettingsSearchEntryKind kind = SettingsSearchEntryKind.Page,
    string breadcrumb = "",
    string preferenceKey = "",
    SettingsSearchOption[] options = null,
    PlatformSetting? availability = null)
{
    public WinoPage? PageType { get; } = pageType;
    public string Title { get; } = title;
    public string Description { get; } = description;
    public WinoIconGlyph Icon { get; } = icon;
    public bool IsSeparator { get; } = isSeparator;
    public string SearchKeywords { get; } = searchKeywords;
    public SettingsNavigationRoute NavigationRoute { get; } = navigationRoute;

    /// <summary><c>page:{WinoPage}</c> for a page, <c>setting:{key}</c> for a setting; empty for a separator.</summary>
    public string Id { get; } = id ?? (pageType is { } page && !isSeparator ? SettingsSearchIds.Page(page) : string.Empty);

    public SettingsSearchEntryKind Kind { get; } = kind;

    /// <summary>Where the entry lives, for example "Settings › General › Personalization".</summary>
    public string Breadcrumb { get; } = breadcrumb ?? string.Empty;

    /// <summary>The <see cref="Interfaces.IPreferencesService"/> property a setting reads and writes; empty for a page.</summary>
    public string PreferenceKey { get; } = preferenceKey ?? string.Empty;

    /// <summary>The options of a choice; empty when the reader fills them at run time (the display languages).</summary>
    public SettingsSearchOption[] Options { get; } = options ?? [];

    /// <summary>The platform support the setting needs, or null when every platform has it.</summary>
    public PlatformSetting? Availability { get; } = availability;

    public SettingsSearchEntry WithBreadcrumb(string value)
        => new(PageType, Title, Description, Icon, IsSeparator, SearchKeywords, NavigationRoute, Id, Kind, value, PreferenceKey, Options, Availability);
}

/// <summary>The ids of settings search entries, shared with the command palette's usage history.</summary>
public static class SettingsSearchIds
{
    public static string Page(WinoPage page) => "page:" + page;

    public static string Setting(string preferenceKey) => "setting:" + preferenceKey;
}

/// <summary>
/// One row of the settings pane: either a page at the root, or a collapsible mode group.
/// </summary>
public sealed class SettingsNavigationPaneNode
{
    public SettingsNavigationPaneNode(SettingsSearchEntry item)
    {
        Item = item;
        Title = item.Title;
        Icon = item.Icon;
    }

    public SettingsNavigationPaneNode(string title, WinoIconGlyph icon, IReadOnlyList<SettingsSearchEntry> children)
    {
        Title = title;
        Icon = icon;
        Children = children;
    }

    /// <summary>The page this row navigates to. Null for a group.</summary>
    public SettingsSearchEntry Item { get; }

    public string Title { get; }

    public WinoIconGlyph Icon { get; }

    /// <summary>The pages inside this group. Null for a root-level page.</summary>
    public IReadOnlyList<SettingsSearchEntry> Children { get; }

    public bool IsGroup => Children is not null;
}

public static class SettingsNavigationInfoProvider
{
    public static IReadOnlyList<SettingsSearchEntry> GetNavigationItems(string manageAccountsDescription = "")
    {
        return
        [
            new(WinoPage.SettingOptionsPage,
                Translator.SettingsHome_Title,
                Translator.SettingsOptions_HeroDescription,
                WinoIconGlyph.Home),
            new(WinoPage.ManageAccountsPage,
                Translator.SettingsManageAccountSettings_Title,
                manageAccountsDescription,
                WinoIconGlyph.ManageAccounts,
                searchKeywords: Translator.SettingsSearch_ManageAccounts_Keywords),
            new(WinoPage.WinoAccountManagementPage,
                Translator.WinoAccount_SettingsSection_Title,
                Translator.WinoAccount_SettingsSection_Description,
                WinoIconGlyph.Person,
                searchKeywords: string.Empty),
            new(WinoPage.WinoIntelligencePage,
                Translator.WinoIntelligence_SettingsTitle,
                Translator.WinoIntelligence_SettingsDescription,
                WinoIconGlyph.WinoIntelligence,
                searchKeywords: Translator.SettingsSearch_WinoIntelligence_Keywords + ", " + Translator.VoiceControlSettings_SearchKeywords),
            new(null, Translator.SettingsOptions_GeneralSection, string.Empty, WinoIconGlyph.Settings, isSeparator: true),
            new(WinoPage.AppPreferencesPage,
                Translator.SettingsGeneral_Title,
                Translator.SettingsGeneral_Description,
                WinoIconGlyph.Desktop,
                searchKeywords: Translator.SettingsSearch_General_Keywords),
            new(WinoPage.AiFeaturesPage,
                Translator.AiFeatures_Title,
                Translator.AiFeatures_Description,
                WinoIconGlyph.Chip,
                searchKeywords: string.Join(";", Translator.OnDeviceAi_Title, Translator.OnDeviceAi_SearchKeywords, Translator.McpServer_SearchKeywords)),
            new(WinoPage.CommandPaletteSettingsPage,
                Translator.CommandPaletteSettings_Title,
                Translator.CommandPaletteSettings_Description,
                WinoIconGlyph.Find,
                searchKeywords: Translator.CommandPaletteSettings_SearchKeywords),
            new(WinoPage.NotificationSettingsPage,
                Translator.NotificationSettings_Title,
                Translator.NotificationSettings_Description,
                WinoIconGlyph.Alert,
                searchKeywords: Translator.NotificationSettings_SearchKeywords),
            new(WinoPage.CompanionSettingsPage,
                Translator.CompanionSettings_Title,
                Translator.CompanionSettings_Description,
                WinoIconGlyph.Companion,
                searchKeywords: Translator.CompanionSettings_SearchKeywords),
            new(WinoPage.WidgetsLiveTilesSettingsPage,
                Translator.WidgetsLiveTilesSettings_Title,
                Translator.WidgetsLiveTilesSettings_Description,
                WinoIconGlyph.Board,
                searchKeywords: Translator.WidgetsLiveTilesSettings_SearchKeywords),
            new(WinoPage.PersonalizationPage,
                Translator.SettingsPersonalization_Title,
                Translator.SettingsPersonalization_Description,
                WinoIconGlyph.PaintBrush,
                searchKeywords: Translator.SettingsSearch_Personalization_Keywords),
            new(WinoPage.AppLockPage,
                Translator.AppLock_Title,
                Translator.AppLock_Description,
                WinoIconGlyph.LockClosed,
                searchKeywords: Translator.SettingsSearch_AppLock_Keywords),
            new(WinoPage.AccessibilityPage,
                Translator.AccessibilityMode_PageTitle,
                Translator.AccessibilityMode_PageDescription,
                WinoIconGlyph.Speaker,
                searchKeywords: Translator.AccessibilityMode_SearchKeywords),
            new(WinoPage.KeyboardShortcutsPage,
                Translator.Settings_KeyboardShortcuts_Title,
                Translator.Settings_KeyboardShortcuts_Description,
                WinoIconGlyph.Keyboard,
                searchKeywords: Translator.SettingsSearch_KeyboardShortcuts_Keywords),
            new(WinoPage.BackupRestorePage,
                Translator.SettingsBackupRestore_Title,
                Translator.SettingsBackupRestore_Description_Device,
                WinoIconGlyph.ArrowSyncCircle,
                // The mail file import is on the desktop pages only.
                searchKeywords: OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()
                    ? Translator.SettingsSearch_BackupRestore_Keywords + ";" + Translator.SettingsSearch_MailFileImport_Keywords
                    : Translator.SettingsSearch_BackupRestore_Keywords),
            new(WinoPage.AboutPage,
                Translator.SettingsAbout_Title,
                Translator.SettingsAbout_Description,
                WinoIconGlyph.Info,
                searchKeywords: Translator.SettingsSearch_About_Keywords),
            new(null, Translator.SettingsOptions_MailSection, string.Empty, WinoIconGlyph.Mail, isSeparator: true),
            new(WinoPage.MailPreferencesPage,
                Translator.SettingsMailPreferences_Title,
                Translator.SettingsMailPreferences_Description,
                WinoIconGlyph.Settings,
                searchKeywords: Translator.SettingsSearch_MailPreferences_Keywords),
            new(WinoPage.MessageListPage,
                Translator.SettingsMessageList_Title,
                Translator.SettingsMessageList_Description,
                WinoIconGlyph.List,
                searchKeywords: Translator.SettingsSearch_MessageList_Keywords),
            new(WinoPage.VirtualFoldersPage,
                Translator.VirtualFolders_Title,
                Translator.VirtualFolders_Description,
                WinoIconGlyph.Folder,
                searchKeywords: Translator.SettingsSearch_VirtualFolders_Keywords),
            new(WinoPage.MailingListsPage,
                Translator.MailingLists_Title,
                Translator.MailingLists_Description,
                WinoIconGlyph.News,
                searchKeywords: Translator.SettingsSearch_MailingLists_Keywords),
            new(WinoPage.UnreadBadgeSettingsPage,
                Translator.UnreadBadges_Title,
                Translator.UnreadBadges_Description,
                WinoIconGlyph.AlertBadge,
                searchKeywords: Translator.SettingsSearch_UnreadBadges_Keywords),
            new(WinoPage.ReadComposePanePage,
                Translator.SettingsReadComposePane_Title,
                Translator.SettingsReadComposePane_Description,
                WinoIconGlyph.Message,
                searchKeywords: Translator.SettingsSearch_ReadComposePane_Keywords),
            new(WinoPage.PrivacySecurityPage,
                Translator.PrivacySecurity_Title,
                Translator.PrivacySecurity_Description,
                WinoIconGlyph.Shield,
                searchKeywords: Translator.SettingsSearch_PrivacySecurity_Keywords),
            new(WinoPage.SignatureAndEncryptionPage,
                Translator.SettingsSignatureAndEncryption_Title,
                Translator.SecurityItems_Intro,
                WinoIconGlyph.Signature,
                searchKeywords: Translator.SettingsSearch_SignatureAndEncryption_Keywords),
            new(WinoPage.EmailTemplatesPage,
                Translator.SettingsEmailTemplates_Title,
                Translator.SettingsEmailTemplates_Description,
                WinoIconGlyph.Edit),
            new(WinoPage.StoragePage,
                Translator.SettingsStorage_Title,
                Translator.SettingsStorage_Description,
                WinoIconGlyph.Storage,
                searchKeywords: Translator.SettingsSearch_Storage_Keywords),
            new(null, Translator.SettingsOptions_CalendarSection, string.Empty, WinoIconGlyph.Calendar, isSeparator: true),
            new(WinoPage.CalendarPreferenceSettingsPage,
                Translator.CalendarSettings_Preferences_Title,
                Translator.CalendarSettings_Preferences_Description,
                WinoIconGlyph.Settings,
                searchKeywords: Translator.SettingsSearch_CalendarSettings_Keywords),
            new(WinoPage.CalendarRenderingSettingsPage,
                Translator.CalendarSettings_Rendering_Title,
                Translator.CalendarSettings_Rendering_Description,
                WinoIconGlyph.CalendarMonth,
                searchKeywords: Translator.SettingsSearch_CalendarSettings_Keywords),
            new(null, Translator.SettingsOptions_PeopleSection, string.Empty, WinoIconGlyph.People, isSeparator: true),
            new(WinoPage.ContactsPreferenceSettingsPage,
                Translator.PeopleSettings_Title,
                Translator.PeopleSettings_Description,
                WinoIconGlyph.Settings,
                searchKeywords: Translator.PeopleSettings_SearchKeywords),
            new(null, Translator.SettingsOptions_ToDoSection, string.Empty, WinoIconGlyph.CheckmarkCircle, isSeparator: true),
            new(WinoPage.ToDoPreferenceSettingsPage,
                Translator.ToDoSettings_Title,
                Translator.ToDoSettings_Description,
                WinoIconGlyph.Settings,
                searchKeywords: Translator.ToDoSettings_SearchKeywords)
        ];
    }

    /// <summary>
    /// The pane projection of <see cref="GetNavigationItems"/>. Entries before the first separator
    /// stay flat at the root; every separator afterwards becomes a collapsible group holding the
    /// entries that follow it.
    /// <para>
    /// This is a presentation shape only. Groups are never navigation targets, so
    /// <see cref="GetRootPage"/>, <see cref="GetPageTitle"/> and settings search continue to work
    /// against the flat list.
    /// </para>
    /// </summary>
    public static IReadOnlyList<SettingsNavigationPaneNode> GetPaneNodes(string manageAccountsDescription = "")
    {
        var nodes = new List<SettingsNavigationPaneNode>();
        List<SettingsSearchEntry> currentGroupItems = null;

        foreach (var item in GetNavigationItems(manageAccountsDescription))
        {
            if (item.IsSeparator)
            {
                currentGroupItems = [];
                nodes.Add(new SettingsNavigationPaneNode(item.Title, item.Icon, currentGroupItems));
                continue;
            }

            if (!item.PageType.HasValue)
                continue;

            if (currentGroupItems is null)
            {
                nodes.Add(new SettingsNavigationPaneNode(item));
                continue;
            }

            currentGroupItems.Add(item);
        }

        // A separator with nothing under it would render as an empty, unopenable group.
        return [.. nodes.Where(node => !node.IsGroup || node.Children.Count > 0)];
    }

    /// <summary>
    /// Finds the group that owns a page, so the pane can expand it when navigation or settings
    /// search lands inside a collapsed group. Returns null for a root-level page.
    /// </summary>
    public static string GetOwningGroupTitle(WinoPage pageType, string manageAccountsDescription = "")
    {
        var rootPage = GetRootPage(pageType);

        foreach (var node in GetPaneNodes(manageAccountsDescription))
        {
            if (node.IsGroup && node.Children.Any(child => child.PageType == rootPage))
                return node.Title;
        }

        return null;
    }

    public static IReadOnlyList<SettingsSearchEntry> Search(string query, string manageAccountsDescription = "")
        => Search(query, manageAccountsDescription, []);

    public static IReadOnlyList<SettingsSearchEntry> Search(
        string query,
        string manageAccountsDescription,
        IEnumerable<SettingsSearchEntry> additionalItems)
    {
        if (string.IsNullOrWhiteSpace(query))
            return [];

        var normalizedQuery = NormalizeSearchText(query);

        if (string.IsNullOrWhiteSpace(normalizedQuery))
            return [];

        var queryTerms = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return GetNavigationItems(manageAccountsDescription)
            .Concat(additionalItems ?? [])
            .Where(item => item.PageType.HasValue && !item.IsSeparator && item.PageType.Value != WinoPage.SettingOptionsPage)
            .Select(item => new
            {
                Item = item,
                Score = CalculateSearchScore(item, normalizedQuery, queryTerms)
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.Title)
            .Select(x => x.Item)
            .ToList();
    }

    /// <summary>
    /// The individual settings that search and the command palette can change in place. Values are read and written
    /// by the caller through <see cref="SettingsSearchEntry.PreferenceKey"/>.
    /// </summary>
    public static IReadOnlyList<SettingsSearchEntry> GetSettingEntries()
    {
        return
        [
            new(WinoPage.PersonalizationPage,
                Translator.SettingsElementTheme_Title,
                Translator.SettingsElementTheme_SelectThemeDescription,
                WinoIconGlyph.DarkTheme,
                searchKeywords: Translator.CommandPalette_Keywords_ElementTheme,
                id: SettingsSearchIds.Setting(ElementThemeKey),
                kind: SettingsSearchEntryKind.Choice,
                preferenceKey: ElementThemeKey,
                options:
                [
                    new(nameof(ApplicationElementTheme.Light), Translator.ElementTheme_Light),
                    new(nameof(ApplicationElementTheme.Dark), Translator.ElementTheme_Dark),
                    new(nameof(ApplicationElementTheme.Default), Translator.ElementTheme_Default)
                ]),
            new(WinoPage.MessageListPage,
                Translator.SettingsThreads_Enabled_Title,
                Translator.SettingsThreads_Enabled_Description,
                WinoIconGlyph.List,
                searchKeywords: Translator.CommandPalette_Keywords_Threading,
                id: SettingsSearchIds.Setting(nameof(Interfaces.IPreferencesService.IsThreadingEnabled)),
                kind: SettingsSearchEntryKind.Toggle,
                preferenceKey: nameof(Interfaces.IPreferencesService.IsThreadingEnabled)),
            new(WinoPage.MessageListPage,
                Translator.SettingsShowPreviewText_Title,
                Translator.SettingsShowPreviewText_Description,
                WinoIconGlyph.List,
                searchKeywords: Translator.CommandPalette_Keywords_Preview,
                id: SettingsSearchIds.Setting(nameof(Interfaces.IPreferencesService.IsShowPreviewEnabled)),
                kind: SettingsSearchEntryKind.Toggle,
                preferenceKey: nameof(Interfaces.IPreferencesService.IsShowPreviewEnabled)),
            new(WinoPage.MessageListPage,
                Translator.SettingsMailSpacing_Title,
                Translator.SettingsMailSpacing_Description,
                WinoIconGlyph.List,
                searchKeywords: Translator.CommandPalette_Keywords_Density,
                id: SettingsSearchIds.Setting(nameof(Interfaces.IPreferencesService.MailItemDisplayMode)),
                kind: SettingsSearchEntryKind.Choice,
                preferenceKey: nameof(Interfaces.IPreferencesService.MailItemDisplayMode),
                options:
                [
                    new(nameof(MailListDisplayMode.SingleLine), Translator.SettingsPersonalizationMailDisplaySingleLineMode),
                    new(nameof(MailListDisplayMode.Compact), Translator.SettingsPersonalizationMailDisplayCompactMode),
                    new(nameof(MailListDisplayMode.Medium), Translator.SettingsPersonalizationMailDisplayMediumMode),
                    new(nameof(MailListDisplayMode.Spacious), Translator.SettingsPersonalizationMailDisplaySpaciousMode)
                ],
                availability: PlatformSetting.MailListDensity),
            new(WinoPage.MessageListPage,
                Translator.SettingsMarkAsRead_Title,
                Translator.SettingsMarkAsRead_Description,
                WinoIconGlyph.MarkRead,
                searchKeywords: Translator.CommandPalette_Keywords_MarkAsRead,
                id: SettingsSearchIds.Setting(nameof(Interfaces.IPreferencesService.MarkAsPreference)),
                kind: SettingsSearchEntryKind.Choice,
                preferenceKey: nameof(Interfaces.IPreferencesService.MarkAsPreference),
                options:
                [
                    new(nameof(MailMarkAsOption.WhenSelected), Translator.SettingsMarkAsRead_WhenSelected),
                    new(nameof(MailMarkAsOption.AfterDelay), Translator.SettingsMarkAsRead_Timer),
                    new(nameof(MailMarkAsOption.DontMark), Translator.SettingsMarkAsRead_DontChange)
                ]),
            new(WinoPage.AppPreferencesPage,
                Translator.SettingsLanguage_Title,
                Translator.SettingsLanguage_Description,
                WinoIconGlyph.Globe,
                searchKeywords: Translator.CommandPalette_Keywords_Language,
                id: SettingsSearchIds.Setting(nameof(Interfaces.IPreferencesService.CurrentLanguage)),
                kind: SettingsSearchEntryKind.Choice,
                preferenceKey: nameof(Interfaces.IPreferencesService.CurrentLanguage)),
            new(WinoPage.AiFeaturesPage,
                Translator.OnDeviceAi_WinoFeatures_Title,
                Translator.OnDeviceAi_WinoFeatures_Description,
                WinoIconGlyph.Chip,
                searchKeywords: Translator.OnDeviceAi_SearchKeywords,
                id: SettingsSearchIds.Setting(nameof(Interfaces.IPreferencesService.IsLocalAiEnabled)),
                kind: SettingsSearchEntryKind.Page,
                availability: PlatformSetting.LocalAi),
            new(WinoPage.AiFeaturesPage,
                Translator.OnDeviceAi_ShortSummary_Title,
                Translator.OnDeviceAi_ShortSummary_Description,
                WinoIconGlyph.Chip,
                searchKeywords: Translator.OnDeviceAi_SearchKeywords,
                id: SettingsSearchIds.Setting(nameof(Interfaces.IPreferencesService.IsDeviceSummaryEnabled)),
                kind: SettingsSearchEntryKind.Page,
                availability: PlatformSetting.DeviceTextModel),
            new(WinoPage.AiFeaturesPage,
                Translator.McpServer_Title,
                Translator.McpServer_Description,
                WinoIconGlyph.Link,
                searchKeywords: Translator.McpServer_SearchKeywords,
                id: SettingsSearchIds.Setting(nameof(Interfaces.IMcpServerSettings)),
                kind: SettingsSearchEntryKind.Page,
                availability: PlatformSetting.McpServer)
        ];
    }

    /// <summary>The key of the element theme setting, which the theme service stores rather than the preferences.</summary>
    public const string ElementThemeKey = "ElementTheme";

    /// <summary>
    /// Every page of <see cref="GetNavigationItems"/> (no separators and no Settings home) followed by
    /// <see cref="GetSettingEntries"/>, each with its breadcrumb. Callers filter by platform availability.
    /// </summary>
    public static IReadOnlyList<SettingsSearchEntry> GetSearchEntries(string manageAccountsDescription = "")
    {
        var entries = new List<SettingsSearchEntry>();
        var pageGroups = new Dictionary<WinoPage, string>();
        string group = null;

        foreach (var item in GetNavigationItems(manageAccountsDescription))
        {
            if (item.IsSeparator)
            {
                group = item.Title;
                continue;
            }

            if (item.PageType is not { } page || page == WinoPage.SettingOptionsPage)
                continue;

            pageGroups[page] = group;
            entries.Add(item.WithBreadcrumb(Breadcrumb(group, item.Title)));
        }

        foreach (var setting in GetSettingEntries())
        {
            var page = setting.PageType ?? WinoPage.AppPreferencesPage;
            pageGroups.TryGetValue(page, out var settingGroup);
            entries.Add(setting.WithBreadcrumb(Breadcrumb(settingGroup, GetPageTitle(page))));
        }

        return entries;
    }

    private static string Breadcrumb(string group, string title)
        => string.IsNullOrEmpty(group)
            ? string.Join(BreadcrumbSeparator, Translator.MenuSettings, title)
            : string.Join(BreadcrumbSeparator, Translator.MenuSettings, group, title);

    private const string BreadcrumbSeparator = " › ";

    public static SettingsSearchEntry GetInfo(WinoPage pageType, string manageAccountsDescription = "")
    {
        var rootPage = GetRootPage(pageType);
        return GetNavigationItems(manageAccountsDescription)
            .FirstOrDefault(item => item.PageType == rootPage)
            ?? GetNavigationItems(manageAccountsDescription).First(item => item.PageType == WinoPage.SettingOptionsPage);
    }

    public static string GetPageTitle(WinoPage pageType)
        => pageType switch
        {
            WinoPage.SettingOptionsPage => Translator.MenuSettings,
            WinoPage.ManageAccountsPage => Translator.SettingsManageAccountSettings_Title,
            WinoPage.AccountManagementPage => Translator.SettingsManageAccountSettings_Title,
            WinoPage.WinoAccountManagementPage => Translator.WinoAccount_SettingsSection_Title,
            WinoPage.WinoIntelligencePage => Translator.WinoIntelligence_SettingsTitle,
            WinoPage.IntelligenceCoveragePage => Translator.SemanticIndex_CoverageEditorTitle,
            WinoPage.PersonalizationPage => Translator.SettingsPersonalization_Title,
            WinoPage.ApplicationThemeGalleryPage => Translator.ApplicationThemeGallery_Title,
            WinoPage.ApplicationThemeEditorPage => Translator.ApplicationThemeEditor_CreateTitle,
            WinoPage.PrivacySecurityPage => Translator.PrivacySecurity_Title,
            WinoPage.AppLockPage => Translator.AppLock_Title,
            WinoPage.RemoteContentRulesPage => Translator.RemoteContentRules_Title,
            WinoPage.AboutPage => Translator.SettingsAbout_Title,
            WinoPage.MessageListPage => Translator.SettingsMessageList_Title,
            WinoPage.VirtualFoldersPage => Translator.VirtualFolders_Title,
            WinoPage.MailingListsPage => Translator.MailingLists_Title,
            WinoPage.VirtualFolderEditorPage => Translator.VirtualFolders_Title,
            WinoPage.NotificationSettingsPage => Translator.NotificationSettings_Title,
            WinoPage.CustomNotificationSoundsPage => Translator.NotificationSettings_Mail_Custom_Title,
            WinoPage.UnreadBadgeSettingsPage => Translator.UnreadBadges_Title,
            WinoPage.AccountUnreadBadgePage => Translator.UnreadBadges_Title,
            WinoPage.AccountMailSettingsPage => Translator.AccountCapability_Mail,
            WinoPage.AccountCalendarSettingsPage => Translator.AccountCapability_Calendar,
            WinoPage.AddCalendarPage => Translator.AdditionalCalendars_Title,
            WinoPage.AccountPeopleSettingsPage => Translator.AccountCapability_People,
            WinoPage.AccountToDoSettingsPage => Translator.AccountCapability_ToDo,
            WinoPage.AccountSignInPage => Translator.AccountHub_SignInAndServersTitle,
            WinoPage.AccountTroubleshootingPage => Translator.AccountHub_TroubleshootingTitle,
            WinoPage.ReadComposePanePage => Translator.SettingsReadComposePane_Title,
            WinoPage.ReaderActionsPage => Translator.ReaderActions_Title,
            WinoPage.AppPreferencesPage => Translator.SettingsGeneral_Title,
            WinoPage.AiFeaturesPage => Translator.AiFeatures_Title,
            WinoPage.CompanionSettingsPage => Translator.CompanionSettings_Title,
            WinoPage.CommandPaletteSettingsPage => Translator.CommandPaletteSettings_Title,
            WinoPage.VoiceControlSettingsPage => Translator.VoiceControlSettings_Title,
            WinoPage.VoiceBrainPage => Translator.VoiceBrain_Title,
            WinoPage.MailClassificationPage => Translator.WinoIntelligence_MailClassification_Title,
            WinoPage.MailPreferencesPage => Translator.SettingsMailPreferences_Title,
            WinoPage.BackupRestorePage => Translator.SettingsBackupRestore_Title,
            WinoPage.CalendarSettingsPage => Translator.CalendarSettings_Preferences_Title,
            WinoPage.CalendarRenderingSettingsPage => Translator.CalendarSettings_Rendering_Title,
            WinoPage.CalendarPreferenceSettingsPage => Translator.CalendarSettings_Preferences_Title,
            WinoPage.ContactsPreferenceSettingsPage => Translator.PeopleSettings_Title,
            WinoPage.ToDoPreferenceSettingsPage => Translator.ToDoSettings_Title,
            WinoPage.SignatureAndEncryptionPage => Translator.SettingsSignatureAndEncryption_Title,
            WinoPage.KeyboardShortcutsPage => Translator.Settings_KeyboardShortcuts_Title,
            WinoPage.AccessibilityPage => Translator.AccessibilityMode_PageTitle,
            WinoPage.StoragePage => Translator.SettingsStorage_Title,
            WinoPage.EmailTemplatesPage => Translator.SettingsEmailTemplates_Title,
            WinoPage.CreateEmailTemplatePage => Translator.SettingsEmailTemplates_Title,
            _ => GetInfo(pageType).Title
        };

    public static WinoPage GetRootPage(WinoPage pageType)
        => pageType switch
        {
            WinoPage.AccountManagementPage => WinoPage.ManageAccountsPage,
            WinoPage.AccountDetailsPage => WinoPage.ManageAccountsPage,
            WinoPage.AccountMailSettingsPage => WinoPage.ManageAccountsPage,
            WinoPage.AccountCalendarSettingsPage => WinoPage.ManageAccountsPage,
            WinoPage.AddCalendarPage => WinoPage.ManageAccountsPage,
            WinoPage.AccountPeopleSettingsPage => WinoPage.ManageAccountsPage,
            WinoPage.AccountToDoSettingsPage => WinoPage.ManageAccountsPage,
            WinoPage.AccountSignInPage => WinoPage.ManageAccountsPage,
            WinoPage.AccountTroubleshootingPage => WinoPage.ManageAccountsPage,
            WinoPage.MergedAccountDetailsPage => WinoPage.ManageAccountsPage,
            WinoPage.AliasManagementPage => WinoPage.ManageAccountsPage,
            WinoPage.FolderCustomizationPage => WinoPage.ManageAccountsPage,
            WinoPage.MailCategoryManagementPage => WinoPage.ManageAccountsPage,
            WinoPage.MailFiltersPage => WinoPage.ManageAccountsPage,
            WinoPage.MailFilterEditorPage => WinoPage.ManageAccountsPage,
            WinoPage.VirtualFolderEditorPage => WinoPage.VirtualFoldersPage,
            WinoPage.AutomaticRepliesPage => WinoPage.ManageAccountsPage,
            WinoPage.SharedMailboxesPage => WinoPage.ManageAccountsPage,
            WinoPage.SignatureManagementPage => WinoPage.ManageAccountsPage,
            WinoPage.ImapCalDavSettingsPage => WinoPage.ManageAccountsPage,
            WinoPage.AccountUnreadBadgePage => WinoPage.UnreadBadgeSettingsPage,
            WinoPage.ReaderActionsPage => WinoPage.ReadComposePanePage,
            WinoPage.ProviderSelectionPage => WinoPage.ManageAccountsPage,
            WinoPage.AccountSetupPage => WinoPage.ManageAccountsPage,
            WinoPage.ExchangeSettingsPage => WinoPage.ManageAccountsPage,
            WinoPage.SpecialImapCredentialsPage => WinoPage.ManageAccountsPage,
            WinoPage.AccountSetupProgressPage => WinoPage.ManageAccountsPage,
            WinoPage.CreateEmailTemplatePage => WinoPage.EmailTemplatesPage,
            WinoPage.ApplicationThemeGalleryPage => WinoPage.PersonalizationPage,
            WinoPage.ApplicationThemeEditorPage => WinoPage.PersonalizationPage,
            WinoPage.RemoteContentRulesPage => WinoPage.PrivacySecurityPage,
            WinoPage.CustomNotificationSoundsPage => WinoPage.NotificationSettingsPage,
            WinoPage.VoiceControlSettingsPage => WinoPage.WinoIntelligencePage,
            WinoPage.VoiceBrainPage => WinoPage.WinoIntelligencePage,
            WinoPage.MailClassificationPage => WinoPage.WinoIntelligencePage,
            WinoPage.CalendarSettingsPage => WinoPage.CalendarPreferenceSettingsPage,
            WinoPage.CalendarAccountSettingsPage => WinoPage.CalendarPreferenceSettingsPage,
            _ => pageType
        };

    private static int CalculateSearchScore(SettingsSearchEntry item, string normalizedQuery, IReadOnlyList<string> queryTerms)
    {
        var title = NormalizeSearchText(item.Title);
        var description = NormalizeSearchText(item.Description);
        var keywords = NormalizeSearchText(item.SearchKeywords);
        var combinedText = string.Join(' ', new[] { title, description, keywords }.Where(text => !string.IsNullOrWhiteSpace(text)));

        if (!combinedText.Contains(normalizedQuery, StringComparison.Ordinal) &&
            !queryTerms.All(term => combinedText.Contains(term, StringComparison.Ordinal)))
        {
            return 0;
        }

        var score = 0;

        if (title.StartsWith(normalizedQuery, StringComparison.Ordinal))
            score += 500;
        else if (title.Contains(normalizedQuery, StringComparison.Ordinal))
            score += 360;

        if (keywords.Contains(normalizedQuery, StringComparison.Ordinal))
            score += 280;

        if (description.Contains(normalizedQuery, StringComparison.Ordinal))
            score += 180;

        foreach (var term in queryTerms)
        {
            if (title.Contains(term, StringComparison.Ordinal))
                score += 70;

            if (keywords.Contains(term, StringComparison.Ordinal))
                score += 50;

            if (description.Contains(term, StringComparison.Ordinal))
                score += 30;
        }

        return score;
    }

    private static string NormalizeSearchText(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var sanitized = value
            .ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) ? character : ' ')
            .ToArray();

        return string.Join(' ', new string(sanitized).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }
}
