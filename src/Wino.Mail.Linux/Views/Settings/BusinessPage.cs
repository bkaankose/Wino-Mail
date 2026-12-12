using System.ComponentModel;
using System.Windows.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Settings › Team and Business (Windows BusinessPage over the shared BusinessPageViewModel): the notices, the signed-out,
/// join and no-organization cards, then for a member the organization, its support contact, the member's reports, every
/// setting the organization manages here (each area opens its own page), this device, the company signature and what
/// admins can see. Nothing is edited here; admins open the website. Every part exists for the page's lifetime and is
/// switched by visibility.
/// </summary>
internal sealed class BusinessPage(BusinessPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<BusinessPageViewModel>(viewModel, services)
{
    protected override void BuildPage()
    {
        BuildNotices();
        BuildOffboarding();
        BuildEntryCards();
        BuildOrganization();
        BuildFooter();
#if DEBUG
        Current = this;
#endif
    }

    protected override Task DeactivateAsync()
    {
#if DEBUG
        if (ReferenceEquals(Current, this)) Current = null;
#endif
        return base.DeactivateAsync();
    }

    private void BuildNotices()
    {
        var vm = ViewModel;
        var stack = Gtk.Box.New(Gtk.Orientation.Vertical, 8);

        var expired = Bar(WinoInfoBarSeverity.Warning, Translator.Business_SessionExpired_Title, Translator.Business_SessionExpired_Message,
            Translator.WinoAccount_LoginButton_Title, vm.SignInCommand);
        Open(expired, nameof(vm.IsSessionExpired), static s => s.IsSessionExpired);
        stack.Append(expired.Root);

        var refreshFailed = Bar(WinoInfoBarSeverity.Warning, null, Translator.Business_RefreshFailed);
        Open(refreshFailed, nameof(vm.IsRefreshFailed), static s => s.IsRefreshFailed);
        stack.Append(refreshFailed.Root);

        var inactive = Bar(WinoInfoBarSeverity.Warning, null, Translator.Business_Inactive);
        Open(inactive, nameof(vm.IsInactive), static s => s.IsInactive);
        stack.Append(inactive.Root);

        var disabled = Bar(WinoInfoBarSeverity.Warning, Translator.Business_AccessDisabled_Title, null);
        Message(disabled, nameof(vm.AccessDisabledText), static s => s.AccessDisabledText);
        Open(disabled, nameof(vm.HasAccessDisabled), static s => s.HasAccessDisabled);
        stack.Append(disabled.Root);

        var overdue = Bar(WinoInfoBarSeverity.Warning, Translator.Business_Billing_OverdueTitle, null, null, vm.OpenOverdueInvoiceCommand);
        Message(overdue, nameof(vm.OverdueInvoiceText), static s => s.OverdueInvoiceText);
        Settings.Bind(vm, nameof(vm.OverdueInvoiceActionText), static s => s.OverdueInvoiceActionText,
            text => overdue.ActionTitle = vm.ShowsWebPurchaseLinks ? text : null);
        Open(overdue, nameof(vm.HasOverdueInvoice), static s => s.HasOverdueInvoice);
        stack.Append(overdue.Root);

        var invites = Bar(WinoInfoBarSeverity.Informational, null, null, Translator.Business_PendingInvites_View, vm.OpenJoinCommand);
        Message(invites, nameof(vm.PendingInvitesText), static s => s.PendingInvitesText);
        Open(invites, nameof(vm.HasPendingInvites), static s => s.HasPendingInvites);
        stack.Append(invites.Root);

        var group = Page.AddGroup();
        group.HidesWhenEmpty = false;
        group.Root.Add(stack);
    }

    /// <summary>After leaving an organization: the mail accounts on its domains, Remove these accounts… and Keep them.</summary>
    private void BuildOffboarding()
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(string.Empty, null, WinoIconGlyph.Briefcase);
        Title(row, nameof(vm.OffboardingTitle), static s => s.OffboardingTitle);
        Settings.Subtitle(row, vm, nameof(vm.OffboardingAccountsText), static s => s.OffboardingAccountsText);

        var manual = WinoSettingsRows.Caption(string.Empty);
        Settings.Bind(vm, nameof(vm.OffboardingManualText), static s => s.OffboardingManualText, text => manual.SetText(text ?? string.Empty));
        Settings.Visible(manual, vm, nameof(vm.HasOffboardingManualAccounts), static s => s.HasOffboardingManualAccounts);

        var remove = Settings.Button(Translator.Business_Offboarding_Remove, vm.RemoveCompanyAccountsCommand, destructive: true);
        Settings.Visible(remove, vm, nameof(vm.HasOffboardingAccounts), static s => s.HasOffboardingAccounts);
        var keep = Settings.Button(Translator.Business_Offboarding_Keep, vm.KeepCompanyAccountsCommand);
        var content = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        content.Append(manual);
        content.Append(Buttons(remove, keep));

        var group = AddGroup(null, row, WinoSettingsRows.Custom(content, Translator.Business_Offboarding_Keep));
        Settings.Visible(group.Root, vm, nameof(vm.HasOffboarding), static s => s.HasOffboarding);
    }

    /// <summary>Signed out, offered an organization by the Wino Account's domain, or signed in without one.</summary>
    private void BuildEntryCards()
    {
        var vm = ViewModel;

        var signedOut = WinoSettingsRows.Action(Translator.Business_NoOrganizationTitle, Translator.Business_SignInHint, WinoIconGlyph.Briefcase);
        var signInButtons = Buttons(
            Settings.Button(Translator.WinoAccount_SignInWithWorkEmail, vm.SignInWithWorkEmailCommand),
            Settings.Button(Translator.WinoAccount_LoginButton_Title, vm.SignInCommand, suggested: true));
        var signedOutGroup = AddGroup(null, signedOut, WinoSettingsRows.Custom(signInButtons, Translator.Business_NoOrganizationTitle));
        Settings.Visible(signedOutGroup.Root, vm, nameof(vm.IsSignedOut), static s => s.IsSignedOut);

        var join = WinoSettingsRows.Action(string.Empty, null, WinoIconGlyph.PersonAdd);
        Title(join, nameof(vm.JoinOfferTitle), static s => s.JoinOfferTitle);
        Settings.Subtitle(join, vm, nameof(vm.JoinOfferText), static s => s.JoinOfferText);
        var joinButton = WinoSettingsRows.Suffix(join, Settings.Button(Translator.Business_Join_Open, vm.OpenJoinCommand, suggested: true));
        Label(joinButton, nameof(vm.JoinOfferButtonText), static s => s.JoinOfferButtonText);
        var joinGroup = AddGroup(null, join);
        Settings.Visible(joinGroup.Root, vm, nameof(vm.HasJoinOffer), static s => s.HasJoinOffer);

        var none = WinoSettingsRows.Action(Translator.Business_NoOrganizationTitle, null, WinoIconGlyph.Briefcase);
        Settings.Subtitle(none, vm, nameof(vm.NoOrganizationDescription), static s => s.NoOrganizationDescription);
        var workEmail = Settings.Button(Translator.WinoAccount_SignInWithWorkEmail, vm.SignInWithWorkEmailCommand);
        Settings.Visible(workEmail, vm, nameof(vm.ShowsWorkEmailSwitch), static s => s.ShowsWorkEmailSwitch);
        var learnMore = Settings.Button(Translator.Business_LearnMore, vm.LearnMoreCommand);
        Settings.Visible(learnMore, vm, nameof(vm.ShowsPlanOffers), static s => s.ShowsPlanOffers);
        var noneButtons = Buttons(workEmail, learnMore);
        var noneButtonsRow = WinoSettingsRows.Custom(noneButtons, Translator.Business_NoOrganizationTitle);
        Settings.Bind(vm, nameof(vm.ShowsWorkEmailSwitch), static s => s.ShowsWorkEmailSwitch || s.ShowsPlanOffers, noneButtonsRow.SetVisible);
        Settings.Bind(vm, nameof(vm.ShowsPlanOffers), static s => s.ShowsWorkEmailSwitch || s.ShowsPlanOffers, noneButtonsRow.SetVisible);
        var noneGroup = AddGroup(null, none, noneButtonsRow);
        Settings.Visible(noneGroup.Root, vm, nameof(vm.IsWithoutOrganization), static s => s.IsWithoutOrganization);
    }

    private void BuildOrganization()
    {
        var vm = ViewModel;

        // The announcement and the accounts warning sit above the Get started card and the organization.
        var top = Page.AddGroup();
        top.HidesWhenEmpty = false;
        var topStack = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        var announcement = Bar(WinoInfoBarSeverity.Informational, null, null, null, vm.OpenAnnouncementCommand);
        Settings.Bind(vm, nameof(vm.OrganizationName), static s => s.OrganizationName, text => announcement.Title = text);
        Message(announcement, nameof(vm.AnnouncementText), static s => s.AnnouncementText);
        Settings.Bind(vm, nameof(vm.HasAnnouncementLink), static s => s.HasAnnouncementLink,
            link => announcement.ActionTitle = link ? Translator.Business_Announcement_Open : null);
        Open(announcement, nameof(vm.HasAnnouncement), static s => s.HasAnnouncement);
        topStack.Append(announcement.Root);
        var disallowed = Bar(WinoInfoBarSeverity.Warning, null, null);
        Message(disallowed, nameof(vm.DisallowedAccountsText), static s => s.DisallowedAccountsText);
        Open(disallowed, nameof(vm.HasDisallowedAccounts), static s => s.HasDisallowedAccounts);
        topStack.Append(disallowed.Root);
        top.Root.Add(topStack);
        ShowForMember(top);

        BuildGetStarted();

        var organization = WinoSettingsRows.Action(string.Empty, null, WinoIconGlyph.Briefcase);
        Title(organization, nameof(vm.OrganizationName), static s => s.OrganizationName);
        Settings.Subtitle(organization, vm, nameof(vm.ManagedByText), static s => s.ManagedByText);
        var manage = WinoSettingsRows.Suffix(organization, Settings.Button(Translator.Business_ManageOnWebsite, vm.OpenManagementCommand, suggested: true));
        manage.SetTooltipText(Translator.Business_ManageOnWebsiteDescription);
        Settings.Visible(manage, vm, nameof(vm.IsAdmin), static s => s.IsAdmin);

        var role = WinoSettingsRows.Action(Translator.Business_RoleHeader, null, WinoIconGlyph.Person);
        WinoSettingsRows.Suffix(role, Settings.LabelSuffix(vm, nameof(vm.RoleText), static s => s.RoleText));

        var seats = WinoSettingsRows.Action(Translator.Business_SeatsHeader, null, WinoIconGlyph.People);
        Title(seats, nameof(vm.SeatHeaderText), static s => s.SeatHeaderText);
        WinoSettingsRows.Suffix(seats, Settings.LabelSuffix(vm, nameof(vm.SeatText), static s => s.SeatText));

        var support = WinoSettingsRows.Action(Translator.Business_Support_Header, null, WinoIconGlyph.QuestionCircle);
        Settings.Subtitle(support, vm, nameof(vm.SupportDescription), static s => s.SupportDescription);
        var phone = Gtk.Label.New(string.Empty);
        phone.SetSelectable(true);
        phone.AddCssClass("dim-label");
        Settings.Bind(vm, nameof(vm.SupportPhone), static s => s.SupportPhone, text => phone.SetText(text ?? string.Empty));
        Settings.Visible(phone, vm, nameof(vm.HasSupportPhone), static s => s.HasSupportPhone);
        var email = Settings.Button(Translator.Business_Support_Email, vm.ContactSupportCommand);
        Settings.Bind(vm, nameof(vm.SupportEmail), static s => s.SupportEmail, text => email.SetTooltipText(text));
        Settings.Visible(email, vm, nameof(vm.HasSupportEmail), static s => s.HasSupportEmail);
        var link = Settings.Button(Translator.Business_Support_Link, vm.OpenSupportLinkCommand);
        Settings.Visible(link, vm, nameof(vm.HasSupportLink), static s => s.HasSupportLink);
        var supportRow = WinoSettingsRows.Custom(Buttons(phone, email, link), Translator.Business_Support_Header);
        Settings.Visible(support, vm, nameof(vm.HasSupportContact), static s => s.HasSupportContact);
        Settings.Visible(supportRow, vm, nameof(vm.HasSupportContact), static s => s.HasSupportContact);

        var organizationGroup = AddGroup(Translator.Business_OrganizationHeader, organization, role, seats, support, supportRow);
        var reportAddress = Caption(nameof(vm.ReportAddressText), static s => s.ReportAddressText, nameof(vm.HasReportAddress), static s => s.HasReportAddress);
        reportAddress.SetSelectable(true);
        var practice = Caption(nameof(vm.PracticeNoticeText), static s => s.PracticeNoticeText, nameof(vm.HasPracticeNotice), static s => s.HasPracticeNotice);
        var notes = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        notes.SetMarginTop(8);
        notes.Append(reportAddress);
        notes.Append(practice);
        organizationGroup.Root.Add(notes);
        ShowForMember(organizationGroup);

        var reports = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        var reportsList = Caption(nameof(vm.ReportsText), static s => s.ReportsText, nameof(vm.HasReports), static s => s.HasReports);
        reportsList.SetSelectable(true);
        reportsList.RemoveCssClass("dim-label");
        var reportsEmpty = Caption(nameof(vm.ReportsEmptyText), static s => s.ReportsEmptyText, nameof(vm.HasReports), static s => !s.HasReports);
        reports.Append(reportsList);
        reports.Append(reportsEmpty);
        var reportsGroup = AddGroup(Translator.Business_Reports_Title, WinoSettingsRows.Custom(reports, Translator.Business_Reports_Title));
        Settings.Bind(vm, nameof(vm.ReportsDescription), static s => s.ReportsDescription, text => reportsGroup.Description = text);
        ShowForMember(reportsGroup, static s => s.HasReportsCard, nameof(vm.HasReportsCard));

        BuildManaged();
        BuildDevice();
        BuildSignature();
    }

    /// <summary>Shows a group only to a member, and only while <paramref name="also"/> holds; every named property re-checks it.</summary>
    private void ShowForMember(WinoSettingsGroup group, Func<BusinessPageViewModel, bool>? also = null, params string[] properties)
    {
        Func<BusinessPageViewModel, bool> read = also is null ? static s => s.HasOrganization : s => s.HasOrganization && also(s);
        foreach (var property in properties.Append(nameof(BusinessPageViewModel.HasOrganization)).Distinct())
            Settings.Bind(ViewModel, property, read, group.Root.SetVisible);
    }

    /// <summary>For 30 days after joining: the welcome message and the first steps.</summary>
    private void BuildGetStarted()
    {
        var vm = ViewModel;
        var account = Step(nameof(vm.AccountStepText), static s => s.AccountStepText, nameof(vm.IsAccountStepVisible), static s => s.IsAccountStepVisible,
            Translator.Business_GetStarted_AccountButton, vm.AddWorkAccountCommand, nameof(vm.IsAccountStepDone), static s => s.IsAccountStepDone);
        var appLock = Step(nameof(vm.AppLockStepText), static s => s.AppLockStepText, nameof(vm.IsAppLockStepVisible), static s => s.IsAppLockStepVisible,
            Translator.Business_Policy_AppLock, vm.OpenAppLockCommand, nameof(vm.IsAppLockStepDone), static s => s.IsAppLockStepDone || !s.CanOpenAppLockPage);
        var signature = WinoSettingsRows.Action(Translator.Business_GetStarted_Signature, null, WinoIconGlyph.Signature);
        WinoSettingsRows.Suffix(signature, Settings.Button(Translator.Business_UseCompanySignature, vm.ApplyCompanySignatureCommand));
        Settings.Visible(signature, vm, nameof(vm.IsSignatureStepVisible), static s => s.IsSignatureStepVisible);
        var details = Step(nameof(vm.DetailsStepText), static s => s.DetailsStepText, null, null,
            Translator.Business_GetStarted_DetailsButton, vm.OpenMyDetailsCommand, nameof(vm.IsDetailsStepDone), static s => s.IsDetailsStepDone);

        var group = AddGroup(null, account, appLock, signature, details);
        Settings.Bind(vm, nameof(vm.WelcomeTitle), static s => s.WelcomeTitle, text => group.Title = text);
        Settings.Bind(vm, nameof(vm.WelcomeText), static s => s.WelcomeText, text => group.Description = text);
        var welcomeLink = Settings.Button(Translator.Business_GetStarted_OpenLink, vm.OpenWelcomeLinkCommand);
        Settings.Visible(welcomeLink, vm, nameof(vm.HasWelcomeLink), static s => s.HasWelcomeLink);
        var hide = Settings.Button(Translator.Business_GetStarted_Hide, vm.HideGetStartedCommand);
        group.HeaderSuffix = Buttons(welcomeLink, hide);
        ShowForMember(group, static s => s.HasGetStarted, nameof(vm.HasGetStarted));
    }

    private Adw.ActionRow Step(string textProperty, Func<BusinessPageViewModel, string?> text, string? visibleProperty, Func<BusinessPageViewModel, bool>? visible,
        string action, ICommand command, string doneProperty, Func<BusinessPageViewModel, bool> done)
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(string.Empty);
        Title(row, textProperty, text);
        var button = WinoSettingsRows.Suffix(row, Settings.Button(action, command));
        WinoA11y.Rename(button, action);
        Settings.Bind(vm, doneProperty, done, isDone => button.SetVisible(!isDone));
        if (visibleProperty is not null && visible is not null) Settings.Visible(row, vm, visibleProperty, visible);
        return row;
    }

    /// <summary>Every setting the organization manages here, grouped by the settings area that applies it.</summary>
    private void BuildManaged()
    {
        var vm = ViewModel;
        var group = new WinoSettingsGroup(Translator.Business_Section_Managed);
        Page.Add(group);
        group.AddRange(
            Area("Intelligence", Translator.Business_Managed_Area_Intelligence, WinoIconGlyph.WinoIntelligence,
                nameof(vm.IntelligenceManagedText), static s => s.IntelligenceManagedText, nameof(vm.HasIntelligenceManaged), static s => s.HasIntelligenceManaged),
            vm.CanOpenAppLockPage
                ? Area("AppLock", Translator.Business_Policy_AppLock, WinoIconGlyph.LockClosed,
                    nameof(vm.AppLockManagedText), static s => s.AppLockManagedText, nameof(vm.HasAppLockManaged), static s => s.HasAppLockManaged)
                : Info(Translator.Business_Policy_AppLock, WinoIconGlyph.LockClosed,
                    nameof(vm.AppLockManagedText), static s => s.AppLockManagedText, nameof(vm.HasAppLockManaged), static s => s.HasAppLockManaged),
            Area("Privacy", Translator.Business_Managed_Area_Privacy, WinoIconGlyph.Shield,
                nameof(vm.PrivacyManagedText), static s => s.PrivacyManagedText, nameof(vm.HasPrivacyManaged), static s => s.HasPrivacyManaged),
            Area("Notifications", Translator.Business_Managed_Area_Notifications, WinoIconGlyph.Alert,
                nameof(vm.NotificationsManagedText), static s => s.NotificationsManagedText, nameof(vm.HasNotificationsManaged), static s => s.HasNotificationsManaged),
            Area("Accounts", Translator.Business_Managed_Area_Accounts, WinoIconGlyph.Mail,
                nameof(vm.AccountsManagedText), static s => s.AccountsManagedText, nameof(vm.HasAccountsManaged), static s => s.HasAccountsManaged),
            Area("Backup", Translator.Business_Policy_Backup, WinoIconGlyph.Cloud,
                nameof(vm.BackupManagedText), static s => s.BackupManagedText, nameof(vm.HasBackupManaged), static s => s.HasBackupManaged),
            Area("Signature", Translator.Business_CompanySignatureHeader, WinoIconGlyph.Signature,
                nameof(vm.SignatureManagedText), static s => s.SignatureManagedText, nameof(vm.HasSignatureManaged), static s => s.HasSignatureManaged),
            Area("MessageList", Translator.Business_Managed_Area_MessageList, WinoIconGlyph.Inbox,
                nameof(vm.MessageListManagedText), static s => s.MessageListManagedText, nameof(vm.HasMessageListManaged), static s => s.HasMessageListManaged),
            Info(Translator.Business_Managed_Area_Outgoing, WinoIconGlyph.Send,
                nameof(vm.OutgoingManagedText), static s => s.OutgoingManagedText, nameof(vm.HasOutgoingManaged), static s => s.HasOutgoingManaged),
            Info(Translator.Business_Footer_Header, WinoIconGlyph.Mail,
                nameof(vm.FooterText), static s => s.FooterText, nameof(vm.HasFooter), static s => s.HasFooter, selectable: true),
            Info(Translator.Business_Managed_Area_Incoming, WinoIconGlyph.Inbox,
                nameof(vm.IncomingManagedText), static s => s.IncomingManagedText, nameof(vm.HasIncomingManaged), static s => s.HasIncomingManaged),
            Info(Translator.Business_Policy_Directory, WinoIconGlyph.PeopleTeam,
                nameof(vm.DirectoryManagedText), static s => s.DirectoryManagedText, nameof(vm.HasDirectoryManaged), static s => s.HasDirectoryManaged));

        Description(group, static s => Lines(s.HasPolicyGroups ? s.PolicyGroupsText : null, s.HasLastPolicyChange ? s.LastPolicyChangeText : null),
            nameof(vm.PolicyGroupsText), nameof(vm.HasPolicyGroups), nameof(vm.LastPolicyChangeText), nameof(vm.HasLastPolicyChange));
        ShowForMember(group, static s => !s.HasNothingManaged, nameof(vm.HasNothingManaged));

        // A list whose rows are all hidden still draws its frame, so "nothing managed" is a group of its own.
        var nothing = Page.AddGroup(Translator.Business_Section_Managed);
        nothing.HidesWhenEmpty = false;
        Description(nothing, static s => s.NothingManagedText, nameof(vm.NothingManagedText));
        ShowForMember(nothing, static s => s.HasNothingManaged, nameof(vm.HasNothingManaged));
    }

    /// <summary>A managed area that opens the settings page applying it.</summary>
    private Adw.ActionRow Area(string area, string title, WinoIconGlyph glyph, string textProperty, Func<BusinessPageViewModel, string?> text,
        string visibleProperty, Func<BusinessPageViewModel, bool> visible)
    {
        var row = Settings.Command(title, null, glyph, ViewModel.OpenManagedPageCommand, () => area);
        Settings.Subtitle(row, ViewModel, textProperty, text);
        Settings.Visible(row, ViewModel, visibleProperty, visible);
        return row;
    }

    private Adw.ActionRow Info(string title, WinoIconGlyph glyph, string textProperty, Func<BusinessPageViewModel, string?> text,
        string visibleProperty, Func<BusinessPageViewModel, bool> visible, bool selectable = false)
    {
        var row = WinoSettingsRows.Action(title, null, glyph);
        Settings.Subtitle(row, ViewModel, textProperty, text);
        if (selectable) row.SetSubtitleSelectable(true);
        Settings.Visible(row, ViewModel, visibleProperty, visible);
        return row;
    }

    /// <summary>This device (Business only): what the last device report sent and whether anything needs attention.</summary>
    private void BuildDevice()
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(string.Empty, null, WinoIconGlyph.Desktop);
        Title(row, nameof(vm.DeviceStatusText), static s => s.DeviceStatusText);
        Settings.Bind(vm, nameof(vm.DeviceSummaryText), static s => DeviceText(s), text => row.SetSubtitle(text));
        Settings.Bind(vm, nameof(vm.DeviceReportedText), static s => DeviceText(s), text => row.SetSubtitle(text));

        var attention = Bar(WinoInfoBarSeverity.Warning, null, null);
        Message(attention, nameof(vm.DeviceStatusText), static s => s.DeviceStatusText);
        Open(attention, nameof(vm.IsDeviceAttention), static s => s.IsDeviceAttention);
        attention.Root.SetMarginTop(8);

        var group = AddGroup(Translator.Business_Section_Device, row);
        group.Root.Add(attention.Root);
        ShowForMember(group, static s => s.HasDeviceCompliance, nameof(vm.HasDeviceCompliance));
    }

    private static string DeviceText(BusinessPageViewModel s) => Lines(s.DeviceSummaryText, s.DeviceReportedText);

    private void BuildSignature()
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(Translator.Business_CompanySignatureName, Translator.Business_CompanySignatureDescription, WinoIconGlyph.Signature);
        WinoSettingsRows.Suffix(row, Settings.Button(Translator.Business_UseCompanySignature, vm.ApplyCompanySignatureCommand));
        var group = AddGroup(Translator.Business_CompanySignatureHeader, row);
        Description(group, static s => s.HasSignatureGroup ? s.SignatureGroupText : null, nameof(vm.SignatureGroupText), nameof(vm.HasSignatureGroup));
        ShowForMember(group, static s => s.HasCompanySignature, nameof(vm.HasCompanySignature));

        // Without a signature the list would be an empty frame (see BuildManaged).
        var none = Page.AddGroup(Translator.Business_CompanySignatureHeader, Translator.Business_CompanySignatureNone);
        none.HidesWhenEmpty = false;
        ShowForMember(none, static s => s.HasNoCompanySignature, nameof(vm.HasNoCompanySignature));

        var visibility = WinoSettingsRows.Caption(string.Empty);
        visibility.AddCssClass("caption");
        Settings.Bind(vm, nameof(vm.AdminVisibilityText), static s => s.AdminVisibilityText, text => visibility.SetText(text ?? string.Empty));
        var visibilityGroup = Page.AddGroup();
        visibilityGroup.HidesWhenEmpty = false;
        visibilityGroup.Root.Add(visibility);
        ShowForMember(visibilityGroup);
    }

    private void Description(WinoSettingsGroup group, Func<BusinessPageViewModel, string?> read, params string[] properties)
    {
        foreach (var property in properties)
            Settings.Bind(ViewModel, property, read, text => group.Description = string.IsNullOrWhiteSpace(text) ? null : text);
    }

    private static string Lines(params string?[] lines)
        => string.Join(Environment.NewLine, lines.Where(static line => !string.IsNullOrWhiteSpace(line)));

    /// <summary>Refresh and when the page last checked, while a Wino Account is signed in.</summary>
    private void BuildFooter()
    {
        var vm = ViewModel;
        var refresh = Settings.Button(Translator.Business_Refresh, vm.RefreshCommand);
        var lastChecked = Caption(nameof(vm.LastCheckedText), static s => s.LastCheckedText, nameof(vm.HasLastChecked), static s => s.HasLastChecked);
        lastChecked.AddCssClass("caption");
        lastChecked.SetValign(Gtk.Align.Center);
        lastChecked.SetHexpand(true);
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        box.Append(refresh);
        box.Append(lastChecked);
        var group = Page.AddGroup();
        group.HidesWhenEmpty = false;
        group.Root.Add(box);
        Settings.Visible(group.Root, vm, nameof(vm.IsSignedIn), static s => s.IsSignedIn);
    }

    private WinoInfoBar Bar(WinoInfoBarSeverity severity, string? title, string? message, string? action = null, ICommand? command = null)
    {
        var bar = new WinoInfoBar(severity, title, message) { IsClosable = false, ActionTitle = action, IsOpen = false };
        Settings.Own(bar);
        if (command is not null)
        {
            bar.ActionInvoked += _ =>
            {
                if (command.CanExecute(null)) command.Execute(null);
            };
        }
        return bar;
    }

    private void Open(WinoInfoBar bar, string property, Func<BusinessPageViewModel, bool> read)
        => Settings.Bind(ViewModel, property, read, open => bar.IsOpen = open);

    private void Message(WinoInfoBar bar, string property, Func<BusinessPageViewModel, string?> read)
        => Settings.Bind(ViewModel, property, read, text => bar.Message = text);

    private void Title(Adw.ActionRow row, string property, Func<BusinessPageViewModel, string?> read)
        => Settings.Bind(ViewModel, property, read, text => row.SetTitle(text ?? string.Empty));

    private void Label(Gtk.Button button, string property, Func<BusinessPageViewModel, string?> read)
        => Settings.Bind(ViewModel, property, read, text =>
        {
            button.SetLabel(text ?? string.Empty);
            WinoA11y.Rename(button, text ?? string.Empty);
        });

    private Gtk.Label Caption(string? textProperty, Func<BusinessPageViewModel, string?>? text, string visibleProperty, Func<BusinessPageViewModel, bool> visible)
    {
        var label = WinoSettingsRows.Caption(string.Empty);
        if (textProperty is not null && text is not null) Settings.Bind(ViewModel, textProperty, text, value => label.SetText(value ?? string.Empty));
        Settings.Visible(label, ViewModel, visibleProperty, visible);
        return label;
    }

    /// <summary>A row of buttons that wraps in a narrow window instead of widening the page.</summary>
    private static Adw.WrapBox Buttons(params Gtk.Widget[] widgets)
    {
        var box = Adw.WrapBox.New();
        box.SetChildSpacing(8);
        box.SetLineSpacing(8);
        foreach (var widget in widgets)
        {
            widget.SetValign(Gtk.Align.Center);
            box.Append(widget);
        }
        return box;
    }

#if DEBUG
    internal static BusinessPage? Current { get; private set; }

    internal string Describe()
    {
        var vm = ViewModel;
        return $"signedIn={vm.IsSignedIn} signedOut={vm.IsSignedOut} expired={vm.IsSessionExpired} member={vm.HasOrganization} admin={vm.IsAdmin} "
            + $"name='{vm.OrganizationName}' role='{vm.RoleText}' seats='{vm.SeatText}' join={vm.HasJoinOffer} invites={vm.HasPendingInvites} "
            + $"businessIdentity={vm.IsBusinessIdentity} device={vm.HasDeviceCompliance} reports={vm.HasReportsCard} getStarted={vm.HasGetStarted} "
            + $"nothingManaged={vm.HasNothingManaged} lastChecked='{vm.LastCheckedText}' busy={vm.IsBusy}";
    }
#endif
}
