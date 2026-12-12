#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Settings;

namespace Wino.Services;

public sealed class SettingsCatalogService : ISettingsCatalog, IRecipient<OrganizationStateChangedMessage>
{
    private readonly IWinoAccountIntelligenceSnapshotService _entitlement;
    private readonly IOrganizationPolicyProvider _organization;

    public SettingsCatalogService(
        IPlatformCapabilities capabilities,
        IWinoAccountIntelligenceSnapshotService entitlement,
        IOrganizationPolicyProvider organization,
        IMessenger messenger)
    {
        Capabilities = capabilities;
        _entitlement = entitlement;
        _organization = organization;

        if (capabilities.OrganizationSettings)
            messenger.Register<OrganizationStateChangedMessage>(this);
    }

    public IPlatformCapabilities Capabilities { get; }

    public event EventHandler? Changed;

    public bool CanAccessIntelligence => _entitlement.CurrentEntitlement.CanAccessSurfaces;

    // "Team and Business" on heads without the Business page, so a cached plan name never shows there.
    private string BusinessTitle => Capabilities.OrganizationSettings ? _organization.Current.SettingsTitle : Translator.Business_SettingsTitle;

    public bool IsVisible(WinoPage page)
        => page is not (WinoPage.SettingOptionsPage or WinoPage.SettingsPage)
            && SettingsPageAvailability.IsAvailable(page, Capabilities);

    public List<SettingsCatalogEntry> GetEntries()
    {
        var entries = new List<SettingsCatalogEntry>();
        foreach (var section in GetSections())
        {
            if (section.Title is { } title) entries.Add(new SettingsCatalogEntry(title, null, WinoIconGlyph.None));
            entries.AddRange(section.Entries);
        }
        return entries;
    }

    public List<SettingsCatalogSection> GetSections()
    {
        var sections = new List<SettingsCatalogSection> { new(null, []) };
        foreach (var item in SettingsNavigationInfoProvider.GetNavigationItems(businessTitle: BusinessTitle))
        {
            if (item.IsSeparator)
            {
                sections.Add(new SettingsCatalogSection(item.Title, []));
                continue;
            }
            if (item.PageType is not { } page || !IsVisible(page)) continue;
            sections[^1].Entries.Add(Entry(item, page));
        }
        return sections.Where(section => section.Entries.Count > 0).ToList();
    }

    public List<SettingsCatalogEntry> Search(string query)
        => SettingsNavigationInfoProvider.Search(query ?? string.Empty, string.Empty, Array.Empty<SettingsNavigationItemInfo>(), BusinessTitle)
            .Where(item => item.PageType is { } page && IsVisible(page))
            .Select(item => Entry(item, item.PageType ?? SettingsCatalog.DefaultPage))
            .ToList();

    public string Title(WinoPage page)
        => page == WinoPage.BusinessPage
            ? SettingsNavigationInfoProvider.GetPageTitle(page, BusinessTitle)
            : SettingsCatalog.Title(page);

    public void Receive(OrganizationStateChangedMessage message) => Changed?.Invoke(this, EventArgs.Empty);

    public string RootDescription(WinoPage rootPage)
    {
        if (PlatformDescription(rootPage) is { } platform) return platform;
        try { return SettingsNavigationInfoProvider.GetInfo(rootPage).Description ?? string.Empty; }
        catch (InvalidOperationException) { return string.Empty; }
    }

    public string Description(WinoPage page)
    {
        if (page == WinoPage.WinoIntelligenceManagementPage) return Translator.SemanticIndex_PageDescription;
        if (page == WinoPage.IntelligenceCoveragePage) return Translator.SemanticIndex_CoverageEditorPageDescription;
        if (page == WinoPage.RemoteContentRulesPage) return Translator.RemoteContentRules_Description;
        if (page == WinoPage.VoiceBrainPage) return Translator.VoiceBrain_Description;
        if (page == WinoPage.VoiceControlSettingsPage) return Translator.VoiceControlSettings_Description;
        return SettingsCatalog.RootPage(page) == page ? RootDescription(page) : string.Empty;
    }

    public string BreadcrumbDescription(WinoPage page)
        => Description(page) is { Length: > 0 } own ? own : RootDescription(SettingsCatalog.RootPage(page));

    private SettingsCatalogEntry Entry(SettingsNavigationItemInfo item, WinoPage page)
        => new(item.Title, page, item.Icon, PlatformDescription(page) ?? item.Description ?? string.Empty, item.SearchKeywords ?? string.Empty);

    /// <summary>
    /// Without startup integration or a tray, the General page holds only the display language, so its row uses the
    /// language card's description (iOS and Android).
    /// </summary>
    private string? PlatformDescription(WinoPage page) => page switch
    {
        WinoPage.AppPreferencesPage when !Capabilities.StartupIntegration && !Capabilities.Tray => Translator.SettingsLanguage_Description,
        WinoPage.AppLockPage when !Capabilities.AppLockSystemUnlock => Translator.Linux_AppLock_Description,
        _ => null
    };
}
