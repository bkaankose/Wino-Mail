using System.ComponentModel;
using System.Windows.Input;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.UIKit;
using Wino.Mail.UIKit.Infrastructure;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Settings > Team and Business (Windows BusinessPage, the shared <see cref="BusinessPageViewModel"/>), titled after the
/// organization's plan. The page is read-only: admins change everything on the website. It shows one of three states:
/// signed out (sign in, or sign in with a work email), signed in without an organization (the plans, a join offer or
/// invitations), or the organization with its cards, what it manages on this device, and Refresh in the bar.
/// The ViewModel sets many properties in one pass, so the page redraws once after each pass instead of binding every
/// row; the cards of a member are in BusinessPageViewController.Cards.cs.
/// </summary>
public sealed partial class BusinessPageViewController : SettingsPageViewController<BusinessPageViewModel>, ISettingsPageTitleSource
{
    private readonly ISettingsCatalog _catalog;
    private UIBarButtonItem? _refresh;
    private bool _isRenderQueued;

    public BusinessPageViewController(BusinessPageViewModel viewModel, ISettingsCatalog catalog, IDispatcher dispatcher, IWinoLogger logger)
        : base(viewModel, dispatcher, logger)
    {
        _catalog = catalog;
    }

    public string? PageTitle => _catalog.Title(WinoPage.BusinessPage);

    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        _refresh = BarButton(WinoIconGlyph.Sync, Translator.Business_Refresh, ViewModel.RefreshCommand);
        _refresh.AccessibilityIdentifier = "BusinessRefresh";

        PropertyChangedEventHandler changed = (_, _) => QueueRender();
        ViewModel.PropertyChanged += changed;
        Bindings.Own(new ActionDisposable(() => ViewModel.PropertyChanged -= changed));

        EventHandler catalogChanged = (_, _) => _ = Dispatcher.ExecuteOnUIThread(() => PageTitleChanged?.Invoke(this, EventArgs.Empty));
        _catalog.Changed += catalogChanged;
        Bindings.Own(new ActionDisposable(() => _catalog.Changed -= catalogChanged));

        Render();
    }

    /// <summary>Redraws once after the ViewModel's current pass of property changes.</summary>
    private void QueueRender()
    {
        if (_isRenderQueued) return;
        _isRenderQueued = true;
        UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            _isRenderQueued = false;
            if (Bindings.IsDisposed) return;
            try { Render(); }
            catch (Exception exception) { ReportError(exception); }
        });
    }

    private void Render()
    {
        foreach (var view in Page.ArrangedSubviews)
        {
            Page.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
        }

        var vm = ViewModel;
        if (_refresh is not null) SetBarItemVisible(_refresh, vm.IsSignedIn);

        if (vm.IsSessionExpired)
            Banner(WinoSettingsBannerTone.Warning, Translator.Business_SessionExpired_Message, Translator.WinoAccount_LoginButton_Title, () => Run(vm.SignInCommand));
        if (vm.IsRefreshFailed)
            Banner(WinoSettingsBannerTone.Warning, Translator.Business_RefreshFailed);
        AddLeadingCards();

        if (vm.IsSignedOut) AddSignedOut();
        else if (vm.IsWithoutOrganization) AddWithoutOrganization();

        if (vm.HasOrganization) AddOrganization();

        if (vm.IsSignedIn)
        {
            var footer = vm.HasLastChecked ? $"{vm.AdminVisibilityText}\n\n{vm.LastCheckedText}" : vm.AdminVisibilityText;
            if (vm.HasOrganization) AddSection(null, footer);
            else if (vm.HasLastChecked) AddSection(null, vm.LastCheckedText);
        }

        ConvertRows(Page);
    }

    private void AddSignedOut()
    {
        var vm = ViewModel;
        var intro = Intro(Translator.Business_NoOrganizationTitle, Translator.Business_SignInHint, tile: (WinoIconGlyph.Briefcase, "teal"));
        intro.AccessibilityIdentifier = "BusinessSignedOutIntro";
        intro.SetActions(Translator.WinoAccount_SignInWithWorkEmail, () => Run(vm.SignInWithWorkEmailCommand),
            Translator.WinoAccount_LoginButton_Title, () => Run(vm.SignInCommand));
    }

    private void AddWithoutOrganization()
    {
        var vm = ViewModel;
        AddJoinOffer();
        var intro = Intro(Translator.Business_NoOrganizationTitle, vm.NoOrganizationDescription, tile: (WinoIconGlyph.Briefcase, "teal"));
        intro.AccessibilityIdentifier = "BusinessNoOrganizationIntro";
        // The website's plan page sells a team, so App Store builds leave it out (ShowsWebPurchaseLinks).
        var learnMore = vm.ShowsPlanOffers && vm.ShowsWebPurchaseLinks;
        if (vm.ShowsWorkEmailSwitch)
            intro.SetActions(Translator.WinoAccount_SignInWithWorkEmail, () => Run(vm.SignInWithWorkEmailCommand),
                learnMore ? Translator.Business_LearnMore : null, learnMore ? () => Run(vm.LearnMoreCommand) : null);
        else if (learnMore)
            intro.SetActions(Translator.Business_LearnMore, () => Run(vm.LearnMoreCommand));
    }

    private void AddOrganization()
    {
        var vm = ViewModel;
        AddOrganizationBanners();
        AddGetStarted();

        var organization = new List<UIView?> { InfoRow(Translator.Business_OrganizationHeader, vm.OrganizationName) };
        if (!string.IsNullOrWhiteSpace(vm.RoleText)) organization.Add(InfoRow(Translator.Business_RoleHeader, vm.RoleText));
        if (!string.IsNullOrWhiteSpace(vm.SeatText)) organization.Add(InfoRow(vm.SeatHeaderText, vm.SeatText));
        if (vm.IsAdmin) organization.Add(ActionRowFor(Translator.Business_ManageOnWebsite, () => Run(vm.OpenManagementCommand)));
        AddSection(Translator.Business_Section_Organization, vm.ManagedByText, organization.ToArray());

        AddSupport();
        AddReports();
        AddManaged();
        AddDevice();
        AddCompanySignature();
    }

    /// <summary>What the organization manages on this device, one row per area; a row opens the page that enforces it.</summary>
    private void AddManaged()
    {
        var vm = ViewModel;
        var rows = new List<UIView?>
        {
            ManagedRow(Translator.Business_Managed_Area_Intelligence, vm.HasIntelligenceManaged, vm.IntelligenceManagedText, "Intelligence", WinoPage.WinoAccountManagementPage),
            // iOS has no app lock: the policy can't apply here, so its row would promise something this device doesn't do.
            ManagedRow(Translator.Business_Policy_AppLock, vm.HasAppLockManaged && vm.CanOpenAppLockPage, vm.AppLockManagedText, "AppLock", WinoPage.AppLockPage),
            ManagedRow(Translator.Business_Managed_Area_Privacy, vm.HasPrivacyManaged, vm.PrivacyManagedText, "Privacy", WinoPage.PrivacySecurityPage),
            ManagedRow(Translator.Business_Managed_Area_Notifications, vm.HasNotificationsManaged, vm.NotificationsManagedText, "Notifications", WinoPage.NotificationSettingsPage),
            ManagedRow(Translator.Business_Managed_Area_Accounts, vm.HasAccountsManaged, vm.AccountsManagedText, "Accounts", WinoPage.ManageAccountsPage),
            ManagedRow(Translator.Business_Policy_Backup, vm.HasBackupManaged, vm.BackupManagedText, "Backup", WinoPage.BackupRestorePage),
            ManagedRow(Translator.Business_CompanySignatureHeader, vm.HasSignatureManaged, vm.SignatureManagedText, "Signature", WinoPage.SignatureManagementPage),
            ManagedRow(Translator.Business_Managed_Area_MessageList, vm.HasMessageListManaged, vm.MessageListManagedText, "MessageList", WinoPage.MessageListPage),
            ManagedRow(Translator.Business_Managed_Area_Outgoing, vm.HasOutgoingManaged, vm.OutgoingManagedText, null, null),
            ManagedRow(Translator.Business_Footer_Header, vm.HasFooter, vm.FooterText, null, null),
            ManagedRow(Translator.Business_Managed_Area_Incoming, vm.HasIncomingManaged, vm.IncomingManagedText, null, null),
            ManagedRow(Translator.Business_Policy_Directory, vm.HasDirectoryManaged, vm.DirectoryManagedText, null, null),
        };

        var notes = new List<string>();
        if (vm.HasPolicyGroups) notes.Add(vm.PolicyGroupsText);
        if (vm.HasLastPolicyChange) notes.Add(vm.LastPolicyChangeText);
        if (vm.HasNothingManaged) notes.Insert(0, vm.NothingManagedText);
        var group = AddSection(Translator.Business_Section_Managed, notes.Count > 0 ? string.Join("\n\n", notes) : null, rows.ToArray());
        group.AccessibilityIdentifier = "BusinessManaged";
    }

    /// <summary>An area the organization manages: its name and what is managed; a chevron when this device has its page.</summary>
    private WinoSettingsRow? ManagedRow(string title, bool visible, string text, string? area, WinoPage? page)
    {
        if (!visible) return null;
        var row = DetailRow(title, text);
        if (area is not null && page is { } target && _catalog.IsVisible(target))
        {
            row.Accessory = WinoSettingsAccessory.Chevron;
            row.Activates = true;
            row.Activated += (_, _) => Run(ViewModel.OpenManagedPageCommand, area);
            row.AccessibilityValue = text;
        }
        return row;
    }

    /// <summary>A row with wrapped secondary text under its title (a managed area's list, the device report).</summary>
    private static WinoSettingsRow DetailRow(string title, string text)
    {
        var row = new WinoSettingsRow(title)
        {
            Detail = WinoStyle.Label(text, WinoSettingsStyle.Footnote, WinoSettingsStyle.SecondaryLabel, 0),
        };
        row.AccessibilityValue = text;
        return row;
    }

    private void AddCompanySignature()
    {
        var vm = ViewModel;
        if (vm.HasCompanySignature)
        {
            var footer = vm.HasSignatureGroup ? $"{Translator.Business_CompanySignatureDescription}\n\n{vm.SignatureGroupText}" : Translator.Business_CompanySignatureDescription;
            AddSection(Translator.Business_CompanySignatureHeader, footer,
                ActionRowFor(Translator.Business_UseCompanySignature, () => Run(vm.ApplyCompanySignatureCommand)));
        }
        else if (vm.HasNoCompanySignature)
        {
            AddSection(Translator.Business_CompanySignatureHeader, Translator.Business_CompanySignatureNone);
        }
    }

    // The cards of BusinessPageViewController.Cards.cs.
    partial void AddLeadingCards();
    partial void AddJoinOffer();
    partial void AddOrganizationBanners();
    partial void AddGetStarted();
    partial void AddSupport();
    partial void AddReports();
    partial void AddDevice();

    private void Run(ICommand? command, object? parameter = null)
    {
        try
        {
            if (command?.CanExecute(parameter) == true) command.Execute(parameter);
        }
        catch (Exception exception) { ReportError(exception); }
    }
}
