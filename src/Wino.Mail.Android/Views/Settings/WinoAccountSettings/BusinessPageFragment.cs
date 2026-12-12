using System.Windows.Input;
using Android.Views;
using Android.Widget;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.WinoAccountSettings;

/// <summary>
/// Settings > Team and Business (Windows BusinessPage, same sections and order) over the shared
/// <see cref="BusinessPageViewModel"/>, in the mobile settings rules: the states without an organization and the
/// offboarding offer are panels with their buttons, the organization's facts are rows with a summary line, buttons are
/// action rows and descriptions are group footers. Admin settings live on the website; the page only shows the state,
/// joins and opens the website. Android has no App lock and no file backup, so those managed rows open no page and the
/// get started list leaves out the app lock step (<see cref="BusinessPageViewModel.CanOpenAppLockPage"/>).
/// </summary>
public sealed class BusinessPageFragment : SettingsPageFragment<BusinessPageViewModel>, ISettingsPageTitleSource
{
    public string? PageTitle => MainApplication.Services?.GetService<ISettingsCatalog>()?.Title(WinoPage.BusinessPage);

    protected override void BuildPage()
    {
        var vm = VM;

        Add(Bar(WinoInfoBarSeverity.Warning, Translator.Business_SessionExpired_Title, _ => Translator.Business_SessionExpired_Message, null,
            nameof(vm.IsSessionExpired), s => s.IsSessionExpired, Translator.WinoAccount_LoginButton_Title, vm.SignInCommand));

        // After leaving an organization: offer to remove the mail accounts on its domains.
        var offboardingText = Text(string.Empty, WinoTextStyle.Description);
        Bind.Bind(vm, nameof(vm.OffboardingAccountsText), s => s.OffboardingAccountsText, text => offboardingText.Text = text);
        var offboardingManual = Visible(Bind.Label(vm, nameof(vm.OffboardingManualText), s => s.OffboardingManualText, maximumLines: 6),
            nameof(vm.HasOffboardingManualAccounts), s => s.HasOffboardingManualAccounts);
        var offboardingTitle = Text(string.Empty, WinoTextStyle.BodyStrong);
        Bind.Bind(vm, nameof(vm.OffboardingTitle), s => s.OffboardingTitle, text => offboardingTitle.Text = text);
        Add(Visible(PanelWithNote(offboardingTitle, offboardingText, offboardingManual,
                Visible(Bind.Button(Translator.Business_Offboarding_Remove, vm.RemoveCompanyAccountsCommand, primary: true), nameof(vm.HasOffboardingAccounts), s => s.HasOffboardingAccounts),
                Bind.Button(Translator.Business_Offboarding_Keep, vm.KeepCompanyAccountsCommand)),
            nameof(vm.HasOffboarding), s => s.HasOffboarding));

        Add(Bar(WinoInfoBarSeverity.Warning, null, _ => Translator.Business_RefreshFailed, null, nameof(vm.IsRefreshFailed), s => s.IsRefreshFailed));
        Add(Bar(WinoInfoBarSeverity.Warning, null, _ => Translator.Business_Inactive, null, nameof(vm.IsInactive), s => s.IsInactive));
        Add(Bar(WinoInfoBarSeverity.Warning, Translator.Business_AccessDisabled_Title, s => s.AccessDisabledText, nameof(vm.AccessDisabledText),
            nameof(vm.HasAccessDisabled), s => s.HasAccessDisabled));
        var overdue = Bar(WinoInfoBarSeverity.Warning, Translator.Business_Billing_OverdueTitle, s => s.OverdueInvoiceText, nameof(vm.OverdueInvoiceText),
            nameof(vm.HasOverdueInvoice), s => s.HasOverdueInvoice, string.Empty, vm.OpenOverdueInvoiceCommand);
        Bind.Bind(vm, nameof(vm.OverdueInvoiceActionText), s => s.OverdueInvoiceActionText, text => overdue.ActionTitle = vm.ShowsWebPurchaseLinks ? text : null);
        Add(overdue);
        Add(Bar(WinoInfoBarSeverity.Informational, null, s => s.PendingInvitesText, nameof(vm.PendingInvitesText),
            nameof(vm.HasPendingInvites), s => s.HasPendingInvites, Translator.Business_PendingInvites_View, vm.OpenJoinCommand));

        // Signed out.
        Add(Visible(Panel(Text(Translator.Business_NoOrganizationTitle, WinoTextStyle.BodyStrong), Text(Translator.Business_SignInHint, WinoTextStyle.Description),
                Bind.Button(Translator.WinoAccount_LoginButton_Title, vm.SignInCommand, primary: true),
                Bind.Button(Translator.WinoAccount_SignInWithWorkEmail, vm.SignInWithWorkEmailCommand)),
            nameof(vm.IsSignedOut), s => s.IsSignedOut));

        // Signed in and offered an organization by the verified domain of the Wino Account address.
        var joinTitle = Text(string.Empty, WinoTextStyle.BodyStrong);
        var joinText = Text(string.Empty, WinoTextStyle.Description);
        var joinButton = Bind.Button(Translator.Business_Join_Open, vm.OpenJoinCommand, primary: true);
        Bind.Bind(vm, nameof(vm.JoinOfferTitle), s => s.JoinOfferTitle, text => joinTitle.Text = text);
        Bind.Bind(vm, nameof(vm.JoinOfferText), s => s.JoinOfferText, text => joinText.Text = text);
        Bind.Bind(vm, nameof(vm.JoinOfferButtonText), s => s.JoinOfferButtonText, text => joinButton.Text = text);
        Add(Visible(Panel(joinTitle, joinText, joinButton), nameof(vm.HasJoinOffer), s => s.HasJoinOffer));

        // Signed in, in no organization.
        var noOrganizationText = Text(string.Empty, WinoTextStyle.Description);
        Bind.Bind(vm, nameof(vm.NoOrganizationDescription), s => s.NoOrganizationDescription, text => noOrganizationText.Text = text);
        Add(Visible(Panel(Text(Translator.Business_NoOrganizationTitle, WinoTextStyle.BodyStrong), noOrganizationText,
                Visible(Bind.Button(Translator.WinoAccount_SignInWithWorkEmail, vm.SignInWithWorkEmailCommand), nameof(vm.ShowsWorkEmailSwitch), s => s.ShowsWorkEmailSwitch),
                Visible(Bind.Button(Translator.Business_LearnMore, vm.LearnMoreCommand), nameof(vm.ShowsPlanOffers), s => s.ShowsPlanOffers)),
            nameof(vm.IsWithoutOrganization), s => s.IsWithoutOrganization));

        BuildOrganization(vm);

        var refresh = AddGroup(null, ActionCard(Translator.Business_Refresh, vm.RefreshCommand));
        Bind.Bind(vm, nameof(vm.LastCheckedText), s => s.LastCheckedText, _ => refresh.Footer = vm.HasLastChecked ? vm.LastCheckedText : null);
        Bind.Bind(vm, nameof(vm.HasLastChecked), s => s.HasLastChecked, _ => refresh.Footer = vm.HasLastChecked ? vm.LastCheckedText : null);
        Visible(refresh, nameof(vm.IsSignedIn), s => s.IsSignedIn);

        Bind.Bind(vm, nameof(vm.HasOrganization), s => s.HasOrganization, _ => UpdateTitle());
    }

    private void BuildOrganization(BusinessPageViewModel vm)
    {
        var organization = Stack(0);
        Visible(organization, nameof(vm.HasOrganization), s => s.HasOrganization);
        Add(organization, fullWidth: true);

        var announcement = Bar(WinoInfoBarSeverity.Informational, null, s => s.AnnouncementText, nameof(vm.AnnouncementText),
            nameof(vm.HasAnnouncement), s => s.HasAnnouncement, string.Empty, vm.OpenAnnouncementCommand);
        Bind.Bind(vm, nameof(vm.OrganizationName), s => s.OrganizationName, name => announcement.Title = name);
        Bind.Bind(vm, nameof(vm.HasAnnouncementLink), s => s.HasAnnouncementLink,
            hasLink => announcement.ActionTitle = hasLink ? Translator.Business_Announcement_Open : null);
        AddInset(organization, announcement);

        // For 30 days after joining: the welcome message and the first steps.
        var getStarted = Group(null,
            Step(nameof(vm.AccountStepText), s => s.AccountStepText, nameof(vm.IsAccountStepVisible), s => s.IsAccountStepVisible,
                vm.AddWorkAccountCommand, nameof(vm.IsAccountStepDone), s => s.IsAccountStepDone),
            vm.CanOpenAppLockPage
                ? Step(nameof(vm.AppLockStepText), s => s.AppLockStepText, nameof(vm.IsAppLockStepVisible), s => s.IsAppLockStepVisible,
                    vm.OpenAppLockCommand, nameof(vm.IsAppLockStepDone), s => s.IsAppLockStepDone)
                : null,
            Visible(ActionCard(Translator.Business_GetStarted_Signature, vm.ApplyCompanySignatureCommand), nameof(vm.IsSignatureStepVisible), s => s.IsSignatureStepVisible),
            Step(nameof(vm.DetailsStepText), s => s.DetailsStepText, null, null, vm.OpenMyDetailsCommand, nameof(vm.IsDetailsStepDone), s => s.IsDetailsStepDone),
            Visible(ActionCard(Translator.Business_GetStarted_OpenLink, vm.OpenWelcomeLinkCommand), nameof(vm.HasWelcomeLink), s => s.HasWelcomeLink),
            ActionCard(Translator.Business_GetStarted_Hide, vm.HideGetStartedCommand));
        Bind.Bind(vm, nameof(vm.WelcomeTitle), s => s.WelcomeTitle, title => getStarted.Title = title);
        Bind.Bind(vm, nameof(vm.WelcomeText), s => s.WelcomeText, text => getStarted.Footer = Blank(text));
        Visible(getStarted, nameof(vm.HasGetStarted), s => s.HasGetStarted);
        AddTo(organization, getStarted, 0);

        AddInset(organization, Bar(WinoInfoBarSeverity.Warning, null, s => s.DisallowedAccountsText, nameof(vm.DisallowedAccountsText),
            nameof(vm.HasDisallowedAccounts), s => s.HasDisallowedAccounts));

        // The organization, the member's role, the seats and the support contact.
        var organizationRow = Info(string.Empty, nameof(vm.ManagedByText), s => s.ManagedByText);
        Bind.Bind(vm, nameof(vm.OrganizationName), s => s.OrganizationName, name => organizationRow.Header = name);
        var seats = Info(string.Empty, nameof(vm.SeatText), s => s.SeatText);
        Bind.Bind(vm, nameof(vm.SeatHeaderText), s => s.SeatHeaderText, header => seats.Header = header);
        var phone = Visible(Info(Translator.Business_Support_Header, nameof(vm.SupportPhone), s => s.SupportPhone), nameof(vm.HasSupportPhone), s => s.HasSupportPhone);
        var organizationGroup = Group(Translator.Business_OrganizationHeader,
            organizationRow,
            Visible(ActionCard(Translator.Business_ManageOnWebsite, vm.OpenManagementCommand), nameof(vm.IsAdmin), s => s.IsAdmin),
            Info(Translator.Business_RoleHeader, nameof(vm.RoleText), s => s.RoleText),
            seats,
            phone,
            Visible(ActionCard(Translator.Business_Support_Email, vm.ContactSupportCommand), nameof(vm.HasSupportEmail), s => s.HasSupportEmail),
            Visible(ActionCard(Translator.Business_Support_Link, vm.OpenSupportLinkCommand), nameof(vm.HasSupportLink), s => s.HasSupportLink));
        Bind.Bind(vm, nameof(vm.SupportDescription), s => s.SupportDescription, _ => organizationGroup.Footer = vm.HasSupportContact ? Blank(vm.SupportDescription) : null);
        Bind.Bind(vm, nameof(vm.HasSupportContact), s => s.HasSupportContact, _ => organizationGroup.Footer = vm.HasSupportContact ? Blank(vm.SupportDescription) : null);
        AddTo(organization, organizationGroup, 0);

        // Reports to IT (Wino Business).
        var reportsGroup = Group(null,
            Visible(Info(Translator.Business_Reports_Title, nameof(vm.ReportsText), s => s.ReportsText), nameof(vm.HasReports), s => s.HasReports),
            Visible(Info(Translator.Business_Reports_Title, nameof(vm.ReportsEmptyText), s => s.ReportsEmptyText), nameof(vm.HasReports), s => !s.HasReports));
        Bind.Bind(vm, nameof(vm.ReportsDescription), s => s.ReportsDescription, _ => reportsGroup.Footer = ReportsFooter(vm));
        Bind.Bind(vm, nameof(vm.ReportAddressText), s => s.ReportAddressText, _ => reportsGroup.Footer = ReportsFooter(vm));
        Bind.Bind(vm, nameof(vm.PracticeNoticeText), s => s.PracticeNoticeText, _ => reportsGroup.Footer = ReportsFooter(vm));
        Visible(reportsGroup, nameof(vm.HasReportsCard), s => s.HasReportsCard);
        AddTo(organization, reportsGroup, 0);

        // What the organization manages; each row opens the page that enforces it.
        var managed = Group(Translator.Business_Section_Managed,
            Managed(Translator.Business_Managed_Area_Intelligence, "Intelligence", nameof(vm.IntelligenceManagedText), s => s.IntelligenceManagedText),
            Managed(Translator.Business_Policy_AppLock, vm.CanOpenAppLockPage ? "AppLock" : null, nameof(vm.AppLockManagedText), s => s.AppLockManagedText),
            Managed(Translator.Business_Managed_Area_Privacy, "Privacy", nameof(vm.PrivacyManagedText), s => s.PrivacyManagedText),
            Managed(Translator.Business_Managed_Area_Notifications, "Notifications", nameof(vm.NotificationsManagedText), s => s.NotificationsManagedText),
            Managed(Translator.Business_Managed_Area_Accounts, "Accounts", nameof(vm.AccountsManagedText), s => s.AccountsManagedText),
            // Android has no file backup page; the row only says what is blocked.
            Managed(Translator.Business_Policy_Backup, null, nameof(vm.BackupManagedText), s => s.BackupManagedText),
            Managed(Translator.Business_CompanySignatureHeader, "Signature", nameof(vm.SignatureManagedText), s => s.SignatureManagedText),
            Managed(Translator.Business_Managed_Area_MessageList, "MessageList", nameof(vm.MessageListManagedText), s => s.MessageListManagedText),
            Managed(Translator.Business_Managed_Area_Outgoing, null, nameof(vm.OutgoingManagedText), s => s.OutgoingManagedText),
            Managed(Translator.Business_Footer_Header, null, nameof(vm.FooterText), s => s.HasFooter ? s.FooterText : string.Empty),
            Managed(Translator.Business_Managed_Area_Incoming, null, nameof(vm.IncomingManagedText), s => s.IncomingManagedText),
            Managed(Translator.Business_Policy_Directory, null, nameof(vm.DirectoryManagedText), s => s.DirectoryManagedText),
            Visible(Card(vm.NothingManagedText, null), nameof(vm.HasNothingManaged), s => s.HasNothingManaged));
        Bind.Bind(vm, nameof(vm.PolicyGroupsText), s => s.PolicyGroupsText, _ => managed.Footer = ManagedFooter(vm));
        Bind.Bind(vm, nameof(vm.LastPolicyChangeText), s => s.LastPolicyChangeText, _ => managed.Footer = ManagedFooter(vm));
        AddTo(organization, managed, 0);

        // This device (Wino Business only).
        var device = Info(string.Empty, nameof(vm.DeviceSummaryText), s => s.DeviceSummaryText);
        Bind.Bind(vm, nameof(vm.DeviceStatusText), s => s.DeviceStatusText, text => device.Header = text);
        var deviceGroup = Group(Translator.Business_Section_Device, device);
        Bind.Bind(vm, nameof(vm.DeviceReportedText), s => s.DeviceReportedText, text => deviceGroup.Footer = Blank(text));
        Visible(deviceGroup, nameof(vm.HasDeviceCompliance), s => s.HasDeviceCompliance);
        AddTo(organization, deviceGroup, 0);
        AddInset(organization, Bar(WinoInfoBarSeverity.Warning, null, s => s.DeviceStatusText, nameof(vm.DeviceStatusText),
            nameof(vm.IsDeviceAttention), s => s.IsDeviceAttention));

        // The company signature, then what admins can see.
        var signature = Group(Translator.Business_CompanySignatureHeader,
            Visible(ActionCard(Translator.Business_UseCompanySignature, vm.ApplyCompanySignatureCommand), nameof(vm.HasCompanySignature), s => s.HasCompanySignature),
            Visible(Card(Translator.Business_CompanySignatureNone, null), nameof(vm.HasNoCompanySignature), s => s.HasNoCompanySignature));
        Bind.Bind(vm, nameof(vm.SignatureGroupText), s => s.SignatureGroupText, _ => signature.Footer = SignatureFooter(vm));
        Bind.Bind(vm, nameof(vm.HasCompanySignature), s => s.HasCompanySignature, _ => signature.Footer = SignatureFooter(vm));
        Bind.Bind(vm, nameof(vm.AdminVisibilityText), s => s.AdminVisibilityText, _ => signature.Footer = SignatureFooter(vm));
        AddTo(organization, signature, 0);
    }

    private static string? ReportsFooter(BusinessPageViewModel vm)
        => Lines(vm.ReportsDescription, vm.HasReportAddress ? vm.ReportAddressText : null, vm.HasPracticeNotice ? vm.PracticeNoticeText : null);

    private static string? ManagedFooter(BusinessPageViewModel vm)
        => Lines(vm.HasPolicyGroups ? vm.PolicyGroupsText : null, vm.HasLastPolicyChange ? vm.LastPolicyChangeText : null);

    // The admin visibility note closes the page, as on Windows; it rides on the last group.
    private static string? SignatureFooter(BusinessPageViewModel vm)
        => Lines(vm.HasCompanySignature ? Translator.Business_CompanySignatureDescription : null, vm.HasSignatureGroup ? vm.SignatureGroupText : null, vm.AdminVisibilityText);

    private static string? Lines(params string?[] lines)
        => Blank(string.Join("\n\n", lines.Where(static line => !string.IsNullOrWhiteSpace(line))));

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private T Visible<T>(T view, string property, Func<BusinessPageViewModel, bool> read) where T : View
        => Bind.Visible(view, VM, property, read);

    /// <summary>A panel with a title, its text and buttons (the Wino Account page's signed-out header).</summary>
    private View Panel(TextView title, TextView text, params View[] buttons)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) title.AccessibilityHeading = true;
        var stack = Stack(Resource.Dimension.wino_space_3xs, title);
        AddTo(stack, text, Resource.Dimension.wino_space_3xs);
        return Panel(stack, buttons);
    }

    private View PanelWithNote(TextView title, TextView text, View extra, params View[] buttons)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) title.AccessibilityHeading = true;
        var stack = Stack(Resource.Dimension.wino_space_3xs, title);
        AddTo(stack, text, Resource.Dimension.wino_space_3xs);
        AddTo(stack, extra, Resource.Dimension.wino_space_xs);
        return Panel(stack, buttons);
    }

    private View Panel(LinearLayout stack, View[] buttons)
    {
        AddTo(stack, IntelligenceViews.Flow(Ctx, buttons, Resource.Dimension.wino_space_s), Resource.Dimension.wino_space_m);
        return IntelligenceViews.Surface(Ctx, stack, Resource.Dimension.wino_space_l, Resource.Dimension.wino_radius_small);
    }

    /// <summary>An info bar (Windows InfoBar) shown while <paramref name="openProperty"/> is true; its action runs <paramref name="command"/>.</summary>
    private WinoInfoBar Bar(WinoInfoBarSeverity severity, string? title, Func<BusinessPageViewModel, string> message, string? messageProperty,
        string openProperty, Func<BusinessPageViewModel, bool> isOpen, string? actionTitle = null, ICommand? command = null)
    {
        var bar = InfoBar(severity, title, message(VM));
        if (messageProperty is not null) Bind.Bind(VM, messageProperty, message, text => bar.Message = text);
        if (command is not null)
        {
            bar.ActionTitle = string.IsNullOrEmpty(actionTitle) ? null : actionTitle;
            EventHandler handler = (_, _) =>
            {
                if (command.CanExecute(null)) command.Execute(null);
            };
            bar.ActionInvoked += handler;
            Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= handler));
        }
        return Visible(bar, openProperty, isOpen);
    }

    /// <summary>A read-only row with the bound value (beside the title, or under it when long).</summary>
    private WinoSettingsCard Info(string header, string property, Func<BusinessPageViewModel, string> read)
        => Card(header, null, WinoIconGlyph.None, Bind.Label(VM, property, read, maximumLines: 8));

    /// <summary>A get started step: tapping runs its command until it is done; the text says which.</summary>
    private WinoSettingsCard Step(string textProperty, Func<BusinessPageViewModel, string> text, string? visibleProperty, Func<BusinessPageViewModel, bool>? visible,
        ICommand command, string doneProperty, Func<BusinessPageViewModel, bool> done)
    {
        var vm = VM;
        var card = Card(string.Empty, null);
        EventHandler handler = (_, _) =>
        {
            if (!done(vm) && command.CanExecute(null)) command.Execute(null);
        };
        card.Activated += handler;
        Bindings.Own(new ActionDisposable(() => card.Activated -= handler));
        Bind.Bind(vm, textProperty, text, header => card.Header = header);
        Bind.Bind(vm, doneProperty, done, isDone =>
        {
            card.IsClickable = !isDone;
            card.ShowsChevron = !isDone;
        });
        if (visibleProperty is not null && visible is not null) Visible(card, visibleProperty, visible);
        return card;
    }

    /// <summary>A managed area with its policies as the summary; <paramref name="area"/> names the page it opens (null: none on Android).</summary>
    private WinoSettingsCard Managed(string header, string? area, string textProperty, Func<BusinessPageViewModel, string> text)
    {
        var vm = VM;
        var card = area is null
            ? Info(header, textProperty, text)
            : NavigationCard(header, null, WinoIconGlyph.None, () => vm.OpenManagedPageCommand.Execute(area));
        Bind.Bind(vm, textProperty, text, value =>
        {
            if (area is not null) card.Value = Blank(value);
            card.Visibility = string.IsNullOrEmpty(value) ? ViewStates.Gone : ViewStates.Visible;
        });
        return card;
    }

    /// <summary>Adds an info bar inside the organization stack with the section text inset; a hidden bar takes no space.</summary>
    private void AddInset(LinearLayout stack, View view)
    {
        var inset = WinoTokens.Px(Ctx, Resource.Dimension.wino_m3_settings_header_start);
        var layout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            MarginStart = inset,
            MarginEnd = inset,
            TopMargin = WinoTokens.Px(Ctx, Resource.Dimension.wino_m3_settings_section_gap)
        };
        stack.AddView(view, layout);
    }
}
