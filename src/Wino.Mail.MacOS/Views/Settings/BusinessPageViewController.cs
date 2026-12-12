using System.ComponentModel;
using System.Windows.Input;
using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings > Team and Business (Windows BusinessPage), titled after the organization's plan ("Wino Team", "Wino
/// Business"). Signed out it offers the work email sign-in and Sign In; signed in without an organization it explains
/// the plans; in an organization it shows the organization, role and seats, what the organization manages (each area
/// opens its settings page), the company signature and what admins can see. Admin settings live on the website only;
/// the page reads <see cref="BusinessPageViewModel"/> and never changes a policy. The remaining cards are in
/// BusinessPageViewController.Cards.cs.
/// </summary>
public sealed partial class BusinessPageViewController(BusinessPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger, ISettingsCatalog catalog)
    : SettingsPageViewController<BusinessPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    public string? PageTitle => catalog.Title(WinoPage.BusinessPage);

    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        EventHandler changed = (_, _) => Dispatcher.ExecuteOnUIThread(() => PageTitleChanged?.Invoke(this, EventArgs.Empty));
        catalog.Changed += changed;
        Bindings.Own(new ActionDisposable(() => catalog.Changed -= changed));

        AddStatusBars();
        BuildOffboarding();
        BuildAccountState();
        BuildJoinOffer();

        var organization = WinoLayout.VStack(WinoSettingsStyle.CardSpacing);
        organization.Alignment = NSLayoutAttribute.Leading;
        void Append(NSView? view)
        {
            if (view is null) return;
            organization.AddArrangedSubview(view);
            view.WidthAnchor.ConstraintEqualTo(organization.WidthAnchor).Active = true;
        }

        Append(BuildAnnouncement());
        Append(BuildGetStarted());
        Append(Visible(WarningBar(null, nameof(vm.DisallowedAccountsText), static s => s.DisallowedAccountsText), nameof(vm.HasDisallowedAccounts), static s => s.HasDisallowedAccounts));
        Append(BuildOrganizationGroup());
        Append(BuildReports());
        Append(BuildManagedGroup());
        Append(BuildDevice());
        Append(BuildSignatureGroup());
        Append(Bind.Label(vm, nameof(vm.AdminVisibilityText), static s => s.AdminVisibilityText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0));
        Add(Visible(organization, nameof(vm.HasOrganization), static s => s.HasOrganization));

        var refresh = Bind.Button(Translator.Business_Refresh, vm.RefreshCommand);
        var lastChecked = Visible(Bind.Label(vm, nameof(vm.LastCheckedText), static s => s.LastCheckedText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText),
            nameof(vm.HasLastChecked), static s => s.HasLastChecked);
        var footer = Row(refresh, lastChecked);
        footer.Alignment = NSLayoutAttribute.CenterY;
        Add(Visible(footer, nameof(vm.IsSignedIn), static s => s.IsSignedIn));
    }

    /// <summary>The session, refresh, status, billing and invitation bars at the top of the page.</summary>
    private void AddStatusBars()
    {
        var vm = ViewModel;
        var session = CommandBar(WinoInfoBarSeverity.Warning, Translator.Business_SessionExpired_Title, Translator.Business_SessionExpired_Message,
            Translator.WinoAccount_LoginButton_Title, vm.SignInCommand);
        Add(Visible(session, nameof(vm.IsSessionExpired), static s => s.IsSessionExpired));
        Add(Visible(StaticBar(WinoInfoBarSeverity.Warning, null, Translator.Business_RefreshFailed), nameof(vm.IsRefreshFailed), static s => s.IsRefreshFailed));
        Add(Visible(StaticBar(WinoInfoBarSeverity.Warning, null, Translator.Business_Inactive), nameof(vm.IsInactive), static s => s.IsInactive));
        Add(Visible(WarningBar(Translator.Business_AccessDisabled_Title, nameof(vm.AccessDisabledText), static s => s.AccessDisabledText),
            nameof(vm.HasAccessDisabled), static s => s.HasAccessDisabled));
        Add(Visible(BuildOverdueInvoice(), nameof(vm.HasOverdueInvoice), static s => s.HasOverdueInvoice));
        var invites = CommandBar(WinoInfoBarSeverity.Informational, null, string.Empty, Translator.Business_PendingInvites_View, vm.OpenJoinCommand);
        Bind.Bind(vm, nameof(vm.PendingInvitesText), static s => s.PendingInvitesText, text => invites.Message = text);
        Add(Visible(invites, nameof(vm.HasPendingInvites), static s => s.HasPendingInvites));
    }

    /// <summary>Signed out, or signed in without an organization.</summary>
    private void BuildAccountState()
    {
        var vm = ViewModel;
        var signedOut = Card(Translator.Business_NoOrganizationTitle, Translator.Business_SignInHint, WinoIconGlyph.Briefcase,
            Row(Bind.Button(Translator.WinoAccount_SignInWithWorkEmail, vm.SignInWithWorkEmailCommand),
                Bind.Button(Translator.WinoAccount_LoginButton_Title, vm.SignInCommand, primary: true)));
        Add(Visible(signedOut, nameof(vm.IsSignedOut), static s => s.IsSignedOut));

        var workEmail = Visible(Bind.Button(Translator.WinoAccount_SignInWithWorkEmail, vm.SignInWithWorkEmailCommand), nameof(vm.ShowsWorkEmailSwitch), static s => s.ShowsWorkEmailSwitch);
        // The website sells the plans; an App Store build links to no purchase outside the store.
        var learnMore = Visible(Bind.Button(Translator.Business_LearnMore, vm.LearnMoreCommand), nameof(vm.ShowsPlanOffers), static s => s.ShowsPlanOffers && s.ShowsWebPurchaseLinks);
        var withoutOrganization = Card(Translator.Business_NoOrganizationTitle, null, WinoIconGlyph.Briefcase, Row(workEmail, learnMore));
        Bind.Bind(vm, nameof(vm.NoOrganizationDescription), static s => s.NoOrganizationDescription, text => withoutOrganization.Description = text);
        Add(Visible(withoutOrganization, nameof(vm.IsWithoutOrganization), static s => s.IsWithoutOrganization));
    }

    /// <summary>The organization, the role, the seats or active accounts and the IT support contact.</summary>
    private NSView BuildOrganizationGroup()
    {
        var vm = ViewModel;
        var manage = Visible(Bind.Button(Translator.Business_ManageOnWebsite, vm.OpenManagementCommand), nameof(vm.IsAdmin), static s => s.IsAdmin);
        manage.ToolTip = Translator.Business_ManageOnWebsiteDescription;
        // A card's trailing control is pinned only while visible at construction; a row keeps the place for a hidden button.
        var organization = Card(string.Empty, null, WinoIconGlyph.Briefcase, Row(manage));
        Bind.Bind(vm, nameof(vm.OrganizationName), static s => s.OrganizationName, text => organization.Header = text);
        Bind.Bind(vm, nameof(vm.ManagedByText), static s => s.ManagedByText, text => organization.Description = string.IsNullOrWhiteSpace(text) ? null : text);

        var role = Card(Translator.Business_RoleHeader, null, WinoIconGlyph.Person,
            Bind.Label(vm, nameof(vm.RoleText), static s => s.RoleText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText));
        var seats = Card(Translator.Business_SeatsHeader, null, WinoIconGlyph.People,
            Bind.Label(vm, nameof(vm.SeatText), static s => s.SeatText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText));
        Bind.Bind(vm, nameof(vm.SeatHeaderText), static s => s.SeatHeaderText, text => seats.Header = text);

        return Group(Translator.Business_OrganizationHeader, organization, role, seats, BuildSupport());
    }

    /// <summary>What the organization manages, by area. A card with a settings page opens it.</summary>
    private NSView BuildManagedGroup()
    {
        var vm = ViewModel;
        var groups = Visible(Bind.Label(vm, nameof(vm.PolicyGroupsText), static s => s.PolicyGroupsText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0),
            nameof(vm.HasPolicyGroups), static s => s.HasPolicyGroups);
        var lastChange = Visible(Bind.Label(vm, nameof(vm.LastPolicyChangeText), static s => s.LastPolicyChangeText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0),
            nameof(vm.HasLastPolicyChange), static s => s.HasLastPolicyChange);
        var nothing = Visible(Caption(vm.NothingManagedText), nameof(vm.HasNothingManaged), static s => s.HasNothingManaged);

        var group = Group(Translator.Business_Section_Managed,
            groups,
            lastChange,
            Managed(Translator.Business_Managed_Area_Intelligence, WinoIconGlyph.WinoIntelligence, "Intelligence", nameof(vm.IntelligenceManagedText), static s => s.IntelligenceManagedText),
            Managed(Translator.Business_Policy_AppLock, WinoIconGlyph.LockClosed, vm.CanOpenAppLockPage ? "AppLock" : null, nameof(vm.AppLockManagedText), static s => s.AppLockManagedText),
            Managed(Translator.Business_Managed_Area_Privacy, WinoIconGlyph.Shield, "Privacy", nameof(vm.PrivacyManagedText), static s => s.PrivacyManagedText),
            Managed(Translator.Business_Managed_Area_Notifications, WinoIconGlyph.Alert, "Notifications", nameof(vm.NotificationsManagedText), static s => s.NotificationsManagedText),
            Managed(Translator.Business_Managed_Area_Accounts, WinoIconGlyph.ManageAccounts, "Accounts", nameof(vm.AccountsManagedText), static s => s.AccountsManagedText),
            Managed(Translator.Business_Policy_Backup, WinoIconGlyph.Storage, "Backup", nameof(vm.BackupManagedText), static s => s.BackupManagedText),
            Managed(Translator.Business_CompanySignatureHeader, WinoIconGlyph.Signature, "Signature", nameof(vm.SignatureManagedText), static s => s.SignatureManagedText),
            Managed(Translator.Business_Managed_Area_MessageList, WinoIconGlyph.List, "MessageList", nameof(vm.MessageListManagedText), static s => s.MessageListManagedText),
            Managed(Translator.Business_Managed_Area_Outgoing, WinoIconGlyph.Mail, null, nameof(vm.OutgoingManagedText), static s => s.OutgoingManagedText),
            Managed(Translator.Business_Footer_Header, WinoIconGlyph.Edit, null, nameof(vm.FooterText), static s => s.FooterText),
            Managed(Translator.Business_Managed_Area_Incoming, WinoIconGlyph.Mail, null, nameof(vm.IncomingManagedText), static s => s.IncomingManagedText),
            Managed(Translator.Business_Policy_Directory, WinoIconGlyph.People, null, nameof(vm.DirectoryManagedText), static s => s.DirectoryManagedText),
            nothing);
        return group;
    }

    /// <summary>One managed area: hidden while its text is empty; clickable when it has a settings page on the Mac.</summary>
    private WinoSettingsCard Managed(string header, WinoIconGlyph icon, string? area, string property, Func<BusinessPageViewModel, string> read)
    {
        var card = area is null ? Card(header, null, icon) : CommandCard(header, null, icon, ViewModel.OpenManagedPageCommand, () => area);
        Bind.Bind(ViewModel, property, read, text =>
        {
            card.Description = string.IsNullOrWhiteSpace(text) ? null : text;
            card.Hidden = string.IsNullOrWhiteSpace(text);
        });
        return card;
    }

    /// <summary>The company signature and which group it comes from.</summary>
    private NSView BuildSignatureGroup()
    {
        var vm = ViewModel;
        var signature = Visible(Card(Translator.Business_CompanySignatureName, Translator.Business_CompanySignatureDescription, WinoIconGlyph.Signature,
            Bind.Button(Translator.Business_UseCompanySignature, vm.ApplyCompanySignatureCommand)), nameof(vm.HasCompanySignature), static s => s.HasCompanySignature);
        var source = Visible(Bind.Label(vm, nameof(vm.SignatureGroupText), static s => s.SignatureGroupText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0),
            nameof(vm.HasSignatureGroup), static s => s.HasSignatureGroup);
        var none = Visible(Caption(Translator.Business_CompanySignatureNone), nameof(vm.HasNoCompanySignature), static s => s.HasNoCompanySignature);
        return Group(Translator.Business_CompanySignatureHeader, signature, source, none);
    }

    private TView Visible<TView>(TView view, string property, Func<BusinessPageViewModel, bool> read) where TView : NSView
        => Bind.Visible(view, ViewModel, property, read);

    private WinoInfoBar StaticBar(WinoInfoBarSeverity severity, string? title, string? message)
    {
        var bar = InfoBar(severity, title, message);
        bar.IsClosable = false;
        return bar;
    }

    private WinoInfoBar WarningBar(string? title, string property, Func<BusinessPageViewModel, string> read)
    {
        var bar = StaticBar(WinoInfoBarSeverity.Warning, title, string.Empty);
        Bind.Bind(ViewModel, property, read, text => bar.Message = text);
        return bar;
    }

    /// <summary>A bar whose action runs a ViewModel command.</summary>
    private WinoInfoBar CommandBar(WinoInfoBarSeverity severity, string? title, string? message, string action, ICommand command, Func<object?>? parameter = null)
    {
        var bar = StaticBar(severity, title, message);
        bar.ActionTitle = action;
        EventHandler invoked = (_, _) =>
        {
            var argument = parameter?.Invoke();
            if (command.CanExecute(argument)) command.Execute(argument);
        };
        bar.ActionInvoked += invoked;
        Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= invoked));
        return bar;
    }

    private sealed class ActionDisposable(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
