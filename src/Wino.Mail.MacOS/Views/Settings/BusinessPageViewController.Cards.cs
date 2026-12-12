using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// The Business page cards that show only in some states: leaving an organization, the join offer, the overdue
/// invoice, the announcement, Get started, IT support, reports and practice, and this device's report.
/// </summary>
public sealed partial class BusinessPageViewController
{
    /// <summary>After leaving an organization: remove the mail accounts on its domains, or keep them.</summary>
    private void BuildOffboarding()
    {
        var vm = ViewModel;
        var remove = Visible(Bind.Button(Translator.Business_Offboarding_Remove, vm.RemoveCompanyAccountsCommand), nameof(vm.HasOffboardingAccounts), static s => s.HasOffboardingAccounts);
        remove.HasDestructiveAction = true;
        var card = Card(string.Empty, null, WinoIconGlyph.ManageAccounts, Row(remove, Bind.Button(Translator.Business_Offboarding_Keep, vm.KeepCompanyAccountsCommand)));
        Bind.Bind(vm, nameof(vm.OffboardingTitle), static s => s.OffboardingTitle, text => card.Header = text);
        Bind.Bind(vm, nameof(vm.OffboardingAccountsText), static s => s.OffboardingAccountsText, text => card.Description = string.IsNullOrWhiteSpace(text) ? null : text);
        var manual = Visible(Bind.Label(vm, nameof(vm.OffboardingManualText), static s => s.OffboardingManualText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0),
            nameof(vm.HasOffboardingManualAccounts), static s => s.HasOffboardingManualAccounts);
        Add(Visible(Group(null, card, manual), nameof(vm.HasOffboarding), static s => s.HasOffboarding));
    }

    /// <summary>The Wino Account's address is on an organization's verified domain.</summary>
    private void BuildJoinOffer()
    {
        var vm = ViewModel;
        var join = Bind.Button(Translator.Business_Join_Open, vm.OpenJoinCommand, primary: true);
        Bind.Bind(vm, nameof(vm.JoinOfferButtonText), static s => s.JoinOfferButtonText, text => join.Title = text);
        var card = Card(string.Empty, null, WinoIconGlyph.People, Row(join));
        Bind.Bind(vm, nameof(vm.JoinOfferTitle), static s => s.JoinOfferTitle, text => card.Header = text);
        Bind.Bind(vm, nameof(vm.JoinOfferText), static s => s.JoinOfferText, text => card.Description = string.IsNullOrWhiteSpace(text) ? null : text);
        Add(Visible(card, nameof(vm.HasJoinOffer), static s => s.HasJoinOffer));
    }

    /// <summary>
    /// Owner and admins only. "Pay the invoice" and "Open billing" lead to a payment on the website, so an App Store
    /// build keeps the warning and leaves the button out.
    /// </summary>
    private NSView BuildOverdueInvoice()
    {
        var vm = ViewModel;
        var bar = vm.ShowsWebPurchaseLinks
            ? CommandBar(WinoInfoBarSeverity.Warning, Translator.Business_Billing_OverdueTitle, string.Empty, string.Empty, vm.OpenOverdueInvoiceCommand)
            : StaticBar(WinoInfoBarSeverity.Warning, Translator.Business_Billing_OverdueTitle, string.Empty);
        Bind.Bind(vm, nameof(vm.OverdueInvoiceText), static s => s.OverdueInvoiceText, text => bar.Message = text);
        if (vm.ShowsWebPurchaseLinks)
            Bind.Bind(vm, nameof(vm.OverdueInvoiceActionText), static s => s.OverdueInvoiceActionText, text => bar.ActionTitle = text);
        return bar;
    }

    private NSView BuildAnnouncement()
    {
        var vm = ViewModel;
        var bar = CommandBar(WinoInfoBarSeverity.Informational, string.Empty, string.Empty, Translator.Business_Announcement_Open, vm.OpenAnnouncementCommand);
        Bind.Bind(vm, nameof(vm.OrganizationName), static s => s.OrganizationName, text => bar.Title = text);
        Bind.Bind(vm, nameof(vm.AnnouncementText), static s => s.AnnouncementText, text => bar.Message = text);
        Bind.Bind(vm, nameof(vm.HasAnnouncementLink), static s => s.HasAnnouncementLink, hasLink => bar.ActionTitle = hasLink ? Translator.Business_Announcement_Open : null);
        return Visible(bar, nameof(vm.HasAnnouncement), static s => s.HasAnnouncement);
    }

    /// <summary>For 30 days after joining: the welcome message and the first steps.</summary>
    private NSView BuildGetStarted()
    {
        var vm = ViewModel;
        var openLink = Visible(Bind.Button(Translator.Business_GetStarted_OpenLink, vm.OpenWelcomeLinkCommand), nameof(vm.HasWelcomeLink), static s => s.HasWelcomeLink);
        var header = Card(string.Empty, null, WinoIconGlyph.CheckmarkCircle, Row(openLink, Bind.Button(Translator.Business_GetStarted_Hide, vm.HideGetStartedCommand)));
        Bind.Bind(vm, nameof(vm.WelcomeTitle), static s => s.WelcomeTitle, text => header.Header = text);
        Bind.Bind(vm, nameof(vm.WelcomeText), static s => s.WelcomeText, text => header.Description = string.IsNullOrWhiteSpace(text) ? null : text);

        var account = Step(nameof(vm.AccountStepText), static s => s.AccountStepText, nameof(vm.IsAccountStepDone), static s => s.IsAccountStepDone,
            Bind.Button(Translator.Business_GetStarted_AccountButton, vm.AddWorkAccountCommand));
        Visible(account, nameof(vm.IsAccountStepVisible), static s => s.IsAccountStepVisible);
        var appLock = Step(nameof(vm.AppLockStepText), static s => s.AppLockStepText, nameof(vm.IsAppLockStepDone), static s => s.IsAppLockStepDone,
            Bind.Button(Translator.Business_Policy_AppLock, vm.OpenAppLockCommand));
        Visible(appLock, nameof(vm.IsAppLockStepVisible), static s => s.IsAppLockStepVisible && s.CanOpenAppLockPage);
        var signature = Card(Translator.Business_GetStarted_Signature, null, WinoIconGlyph.Signature, Row(Bind.Button(Translator.Business_UseCompanySignature, vm.ApplyCompanySignatureCommand)));
        Visible(signature, nameof(vm.IsSignatureStepVisible), static s => s.IsSignatureStepVisible);
        var details = Step(nameof(vm.DetailsStepText), static s => s.DetailsStepText, nameof(vm.IsDetailsStepDone), static s => s.IsDetailsStepDone,
            Bind.Button(Translator.Business_GetStarted_DetailsButton, vm.OpenMyDetailsCommand));

        foreach (var step in new[] { account, appLock, signature, details }) step.IsNested = true;
        return Visible(Group(null, header, account, appLock, signature, details), nameof(vm.HasGetStarted), static s => s.HasGetStarted);
    }

    /// <summary>A Get started step: its text, and its button until the step is done (then a check mark).</summary>
    private WinoSettingsCard Step(string textProperty, Func<Wino.Mail.ViewModels.BusinessPageViewModel, string> text,
        string doneProperty, Func<Wino.Mail.ViewModels.BusinessPageViewModel, bool> done, NSButton action)
    {
        var check = new NSImageView { Image = WinoIcons.Image(WinoIconGlyph.CheckmarkCircle, 16, WinoStyle.Success), TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(check, 18, 18);
        var card = Card(string.Empty, null, WinoIconGlyph.None, Row(action, check));
        Bind.Bind(ViewModel, textProperty, text, value => card.Header = value);
        Bind.Bind(ViewModel, doneProperty, done, isDone =>
        {
            action.Hidden = isDone;
            check.Hidden = !isDone;
            WinoAccessibility.Label(check, isDone ? card.Header : null);
        });
        return card;
    }

    /// <summary>The IT support contact: phone (selectable), Send email (Wino's composer) and the help link.</summary>
    private NSView BuildSupport()
    {
        var vm = ViewModel;
        var phone = Visible(Bind.Label(vm, nameof(vm.SupportPhone), static s => s.SupportPhone, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText),
            nameof(vm.HasSupportPhone), static s => s.HasSupportPhone);
        phone.Selectable = true;
        var email = Visible(Bind.Button(Translator.Business_Support_Email, vm.ContactSupportCommand), nameof(vm.HasSupportEmail), static s => s.HasSupportEmail);
        Bind.Bind(vm, nameof(vm.SupportEmail), static s => s.SupportEmail, address => email.ToolTip = address);
        var link = Visible(Bind.Button(Translator.Business_Support_Link, vm.OpenSupportLinkCommand), nameof(vm.HasSupportLink), static s => s.HasSupportLink);
        var card = Card(Translator.Business_Support_Header, null, WinoIconGlyph.Info, Row(phone, email, link));
        Bind.Bind(vm, nameof(vm.SupportDescription), static s => s.SupportDescription, text => card.Description = string.IsNullOrWhiteSpace(text) ? null : text);
        return Visible(card, nameof(vm.HasSupportContact), static s => s.HasSupportContact);
    }

    /// <summary>Where to report suspicious mail, practice phishing, and the member's last reports with IT's verdict.</summary>
    private NSView BuildReports()
    {
        var vm = ViewModel;
        var address = Visible(Bind.Label(vm, nameof(vm.ReportAddressText), static s => s.ReportAddressText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0),
            nameof(vm.HasReportAddress), static s => s.HasReportAddress);
        address.Selectable = true;
        var practice = Visible(Bind.Label(vm, nameof(vm.PracticeNoticeText), static s => s.PracticeNoticeText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0),
            nameof(vm.HasPracticeNotice), static s => s.HasPracticeNotice);

        var reports = Card(Translator.Business_Reports_Title, null, WinoIconGlyph.Shield);
        Bind.Bind(vm, nameof(vm.ReportsDescription), static s => s.ReportsDescription, text => reports.Description = string.IsNullOrWhiteSpace(text) ? null : text);
        var list = Visible(Bind.Label(vm, nameof(vm.ReportsText), static s => s.ReportsText, WinoSettingsStyle.CardDescription, WinoStyle.PrimaryText, 0),
            nameof(vm.HasReports), static s => s.HasReports);
        list.Selectable = true;
        var empty = Visible(Bind.Label(vm, nameof(vm.ReportsEmptyText), static s => s.ReportsEmptyText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0),
            nameof(vm.HasReports), static s => !s.HasReports);
        var reportsGroup = Visible(Group(null, reports, list, empty), nameof(vm.HasReportsCard), static s => s.HasReportsCard);

        var column = WinoLayout.VStack(WinoSettingsStyle.CardSpacing, address, practice, reportsGroup);
        column.Alignment = NSLayoutAttribute.Leading;
        reportsGroup.WidthAnchor.ConstraintEqualTo(column.WidthAnchor).Active = true;
        address.WidthAnchor.ConstraintLessThanOrEqualTo(column.WidthAnchor).Active = true;
        practice.WidthAnchor.ConstraintLessThanOrEqualTo(column.WidthAnchor).Active = true;
        return column;
    }

    /// <summary>What the last device report sent and whether anything needs attention (Wino Business only).</summary>
    private NSView BuildDevice()
    {
        var vm = ViewModel;
        var card = Card(string.Empty, null, WinoIconGlyph.Desktop);
        Bind.Bind(vm, nameof(vm.DeviceStatusText), static s => s.DeviceStatusText, text => card.Header = text);
        Bind.Bind(vm, nameof(vm.DeviceSummaryText), static s => s.DeviceSummaryText, _ => card.Description = DeviceDescription());
        Bind.Bind(vm, nameof(vm.DeviceReportedText), static s => s.DeviceReportedText, _ => card.Description = DeviceDescription());
        var attention = Visible(WarningBar(null, nameof(vm.DeviceStatusText), static s => s.DeviceStatusText), nameof(vm.IsDeviceAttention), static s => s.IsDeviceAttention);
        return Visible(Group(Translator.Business_Section_Device, card, attention), nameof(vm.HasDeviceCompliance), static s => s.HasDeviceCompliance);
    }

    private string? DeviceDescription()
    {
        var text = string.Join("\n", new[] { ViewModel.DeviceSummaryText, ViewModel.DeviceReportedText }.Where(static part => !string.IsNullOrWhiteSpace(part)));
        return text.Length == 0 ? null : text;
    }
}
