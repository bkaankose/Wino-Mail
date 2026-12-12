using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Settings;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;

namespace Wino.Mail.ViewModels.Common;

/// <summary>
/// Owns the settings navigation pane. Settings keeps its own breadcrumb frame inside
/// <c>SettingsPage</c>, so this provider only tracks which root section is highlighted.
/// </summary>
public partial class SettingsMenuProvider(IMessenger messenger, 
    INavigationService navigationService,
    IWinoAccountIntelligenceSnapshotService entitlementService,
    IPlatformCapabilities platformCapabilities,
    IOrganizationPolicyProvider organizationPolicy = null) :
    CoreBaseViewModel(messenger),
    IShellMenuProvider,
    IRecipient<ActiveSettingsPageChanged>,
    IRecipient<LanguageChanged>,
    IRecipient<WinoIntelligenceEntitlementChanged>,
    IRecipient<OrganizationStateChangedMessage>
{
    private bool _hasRegisteredPersistentRecipients;
    private ShellMenu _shellMenu;
    private object _selectedMenuItem;
    private bool _isPreparedForShellShutdown;

    public WinoApplicationMode Mode => WinoApplicationMode.Settings;

    /// <summary>The title of Settings > Business: "Wino Team", "Wino Business", or "Team and Business" without an organization.</summary>
    public string BusinessTitle => organizationPolicy?.Current.SettingsTitle ?? Translator.Business_SettingsTitle;

    public ShellMenu ShellMenu => _shellMenu;

    public object SelectedMenuItem
    {
        get => _selectedMenuItem;
        set => SetProperty(ref _selectedMenuItem, value);
    }

    protected override void OnDispatcherAssigned()
    {
        base.OnDispatcherAssigned();

        _isPreparedForShellShutdown = false;
        _shellMenu = new ShellMenu
        {
            Items = new MenuItemCollection(),
            HandlesSelection = true
        };

        RebuildMenuItems();
        _ = RefreshEntitlementAsync();
    }

    /// <summary>
    /// Every settings entry renders through the navigation item icon slot, so the collapsed
    /// pane shows them all correctly and nothing has to be dropped.
    /// </summary>
    public void SetPaneCompact(bool isCompact) { }

    public void ActivateShellMenu(ShellModeActivationContext activationContext)
    {
        if (!_hasRegisteredPersistentRecipients)
        {
            RegisterRecipients();
            _hasRegisteredPersistentRecipients = true;
        }

        RebuildMenuItems();

        var settingsActivationContext = activationContext?.Parameter as SettingsPageActivationContext;
        var targetPage = settingsActivationContext?.TargetPage
                         ?? activationContext?.Parameter as WinoPage?
                         ?? WinoPage.SettingOptionsPage;

        if (targetPage == WinoPage.SignatureAndEncryptionPage && !platformCapabilities.Smime)
        {
            targetPage = WinoPage.SettingOptionsPage;
            settingsActivationContext = null;
        }

        SetSelectedRootPage(SettingsNavigationInfoProvider.GetRootPage(targetPage));

        object navigationParameter = settingsActivationContext is not null
            ? settingsActivationContext
            : targetPage;

        navigationService.Navigate(WinoPage.SettingsPage, navigationParameter);
    }

    /// <summary>
    /// Mode switch. The sections are rebuilt on the next activation anyway, so nothing is
    /// torn down here beyond letting the shell drop its item containers.
    /// </summary>
    public void ReleaseShellMenu() { }

    public void PrepareForShellShutdown()
    {
        if (_isPreparedForShellShutdown)
            return;

        _isPreparedForShellShutdown = true;

        if (_hasRegisteredPersistentRecipients)
        {
            UnregisterRecipients();
            _hasRegisteredPersistentRecipients = false;
        }

        SelectedMenuItem = null;
        _shellMenu?.Items.Clear();
        _shellMenu = null;
    }

    public Task OnMenuItemInvokedAsync(IMenuItem menuItem)
    {
        if (menuItem is not SettingsShellPageMenuItem settingsMenuItem)
            return Task.CompletedTask;

        if (settingsMenuItem.PageType == WinoPage.SignatureAndEncryptionPage && !platformCapabilities.Smime)
            return Task.CompletedTask;

        var currentPage = (SelectedMenuItem as SettingsShellPageMenuItem)?.PageType;

        // Re-invoking the section already open is only meaningful for the home page, which
        // acts as "go back to the top" for the breadcrumb frame.
        if (currentPage == settingsMenuItem.PageType && settingsMenuItem.PageType != WinoPage.SettingOptionsPage)
            return Task.CompletedTask;

        SetSelectedRootPage(settingsMenuItem.PageType);
        Messenger.Send(new SettingsRootNavigationRequested(settingsMenuItem.PageType));
        return Task.CompletedTask;
    }

    public Task OnMenuSelectionChangedAsync(IMenuItem menuItem)
    {
        if (menuItem is not SettingsShellPageMenuItem settingsMenuItem)
            return Task.CompletedTask;

        if (settingsMenuItem.PageType == WinoPage.SignatureAndEncryptionPage && !platformCapabilities.Smime)
            return Task.CompletedTask;

        if ((SelectedMenuItem as SettingsShellPageMenuItem)?.PageType == settingsMenuItem.PageType)
            return Task.CompletedTask;

        SetSelectedRootPage(settingsMenuItem.PageType);
        Messenger.Send(new SettingsRootNavigationRequested(settingsMenuItem.PageType));
        return Task.CompletedTask;
    }

    public override Task KeyboardShortcutHook(KeyboardShortcutTriggerDetails args) => Task.CompletedTask;

    public void Receive(ActiveSettingsPageChanged message) => SetSelectedRootPage(message.RootPage);

    public void Receive(LanguageChanged message)
    {
        var selectedPage = (SelectedMenuItem as SettingsShellPageMenuItem)?.PageType ?? WinoPage.SettingOptionsPage;

        RebuildMenuItems();
        SetSelectedRootPage(selectedPage);
    }

    public void Receive(WinoIntelligenceEntitlementChanged message)
        => _ = ExecuteUIThread(RebuildMenuItems);

    public void Receive(OrganizationStateChangedMessage message)
        => _ = ExecuteUIThread(() =>
        {
            if (_shellMenu is null)
                return;

            var title = message.State.SettingsTitle;
            foreach (var item in EnumerateAllPageMenuItems().Where(item => item.PageType == WinoPage.BusinessPage))
                item.Title = title;
        });

    private async Task RefreshEntitlementAsync()
    {
        await entitlementService.GetEntitlementAsync().ConfigureAwait(false);
        await entitlementService.RefreshEntitlementAsync().ConfigureAwait(false);
    }

    private void RebuildMenuItems()
    {
        if (_shellMenu is null)
            return;

        var selectedPage = (SelectedMenuItem as SettingsShellPageMenuItem)?.PageType ?? WinoPage.SettingOptionsPage;

        // Expansion is pane state and survives a rebuild, which happens on every activation and
        // on language change. Capture it before the items are replaced.
        var expandedGroups = _shellMenu.Items
            .OfType<SettingsShellGroupMenuItem>()
            .Where(group => group.IsExpanded)
            .Select(group => group.Title)
            .ToHashSet(StringComparer.Ordinal);

        // Release the selection before the items go away. The navigation view still points
        // at the selected entry, and clearing its source underneath a live selection is what
        // surfaces as "invalid vector subscript" when the pane re-indexes. The previous page
        // is selected again once the new items exist.
        SelectedMenuItem = null;
        _shellMenu.Items.Clear();

        foreach (var node in SettingsNavigationInfoProvider.GetPaneNodes(businessTitle: BusinessTitle))
        {
            if (node.Item?.PageType is WinoPage page && !IsPageAvailable(page))
                continue;

            if (!node.IsGroup)
            {

                _shellMenu.Items.Add(CreatePageMenuItem(node.Item));
                continue;
            }

            var group = new SettingsShellGroupMenuItem(node.Title, node.Icon)
            {
                IsExpanded = expandedGroups.Contains(node.Title)
            };

            foreach (var child in node.Children)
            {
                if (child.PageType is WinoPage childPage && !IsPageAvailable(childPage))
                    continue;

                group.SubMenuItems.Add(CreatePageMenuItem(child, group));
            }

            if (group.SubMenuItems.Count > 0)
                _shellMenu.Items.Add(group);
        }

        SetSelectedRootPage(selectedPage);
    }

    /// <summary>The shared page rule (platform capabilities).</summary>
    public bool IsPageAvailable(WinoPage page)
        => SettingsPageAvailability.IsAvailable(page, platformCapabilities);

    private static SettingsShellPageMenuItem CreatePageMenuItem(SettingsNavigationItemInfo item, IMenuItem parentMenuItem = null)
        => new(item.PageType.Value, item.Title, item.Description, item.Icon, parentMenuItem);

    private void SetSelectedRootPage(WinoPage pageType)
    {
        if (_shellMenu is null)
            return;

        var rootPage = SettingsNavigationInfoProvider.GetRootPage(pageType);
        var selectedItem = EnumerateAllPageMenuItems().FirstOrDefault(item => item.PageType == rootPage);

        // Deep links and settings search can land inside a collapsed group, which would otherwise
        // leave the pane showing no selection at all.
        ExpandGroupContaining(selectedItem);

        if (ReferenceEquals(SelectedMenuItem, selectedItem))
            return;

        SelectedMenuItem = selectedItem;
    }

    private IEnumerable<SettingsShellPageMenuItem> EnumerateAllPageMenuItems()
    {
        foreach (var item in _shellMenu.Items)
        {
            if (item is SettingsShellPageMenuItem pageMenuItem)
            {
                yield return pageMenuItem;
                continue;
            }

            if (item is not SettingsShellGroupMenuItem group)
                continue;

            foreach (var child in group.SubMenuItems)
            {
                yield return child;
            }
        }
    }

    private void ExpandGroupContaining(SettingsShellPageMenuItem menuItem)
    {
        if (menuItem is null)
            return;

        var owningGroup = _shellMenu.Items
            .OfType<SettingsShellGroupMenuItem>()
            .FirstOrDefault(group => group.SubMenuItems.Contains(menuItem));

        if (owningGroup is { IsExpanded: false })
        {
            owningGroup.IsExpanded = true;
        }
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        Messenger.Register<ActiveSettingsPageChanged>(this);
        Messenger.Register<LanguageChanged>(this);
        Messenger.Register<WinoIntelligenceEntitlementChanged>(this);
        Messenger.Register<OrganizationStateChangedMessage>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();
        Messenger.Unregister<ActiveSettingsPageChanged>(this);
        Messenger.Unregister<LanguageChanged>(this);
        Messenger.Unregister<WinoIntelligenceEntitlementChanged>(this);
        Messenger.Unregister<OrganizationStateChangedMessage>(this);
    }
}
