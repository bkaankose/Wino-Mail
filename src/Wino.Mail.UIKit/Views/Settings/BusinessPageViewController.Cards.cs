using UIKit;
using Wino.Core.Domain;
using Wino.Mail.Controls.UIKit.Settings;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// The Business page's state cards (Windows BusinessPage InfoBars and cards): the offboarding offer, the join offer and
/// invitations, the organization's banners (turned off, inactive, overdue invoice, announcement, accounts outside the
/// allowed domains), Get started, IT support, Your reports and This device.
/// </summary>
public sealed partial class BusinessPageViewController
{
    /// <summary>After leaving an organization: the mail accounts on its domains, with Remove and Keep.</summary>
    partial void AddLeadingCards()
    {
        var vm = ViewModel;
        if (!vm.HasOffboarding) return;
        var notes = new List<string> { vm.OffboardingAccountsText };
        if (vm.HasOffboardingManualAccounts) notes.Add(vm.OffboardingManualText);
        var rows = new List<UIView?>();
        if (vm.HasOffboardingAccounts) rows.Add(ActionRowFor(Translator.Business_Offboarding_Remove, () => Run(vm.RemoveCompanyAccountsCommand), destructive: true));
        rows.Add(ActionRowFor(Translator.Business_Offboarding_Keep, () => Run(vm.KeepCompanyAccountsCommand)));
        AddSection(vm.OffboardingTitle, string.Join("\n\n", notes.Where(note => !string.IsNullOrWhiteSpace(note))), rows.ToArray());
    }

    /// <summary>Signed in without an organization: the invitations and the organization of the address's verified domain.</summary>
    partial void AddJoinOffer()
    {
        var vm = ViewModel;
        if (vm.HasPendingInvites)
            Banner(WinoSettingsBannerTone.Info, vm.PendingInvitesText, Translator.Business_PendingInvites_View, () => Run(vm.OpenJoinCommand));
        if (vm.HasJoinOffer)
            AddSection(vm.JoinOfferTitle, vm.JoinOfferText, ActionRowFor(vm.JoinOfferButtonText, () => Run(vm.OpenJoinCommand)));
    }

    partial void AddOrganizationBanners()
    {
        var vm = ViewModel;
        if (vm.HasAccessDisabled)
            Banner(WinoSettingsBannerTone.Warning, $"{Translator.Business_AccessDisabled_Title}. {vm.AccessDisabledText}");
        else if (vm.IsInactive)
            Banner(WinoSettingsBannerTone.Warning, Translator.Business_Inactive);
        if (vm.HasOverdueInvoice)
        {
            var message = $"{Translator.Business_Billing_OverdueTitle}. {vm.OverdueInvoiceText}";
            // "Pay the invoice" and "Open billing" pay on the website, which App Store builds leave out.
            if (vm.ShowsWebPurchaseLinks)
                Banner(WinoSettingsBannerTone.Warning, message, vm.OverdueInvoiceActionText, () => Run(vm.OpenOverdueInvoiceCommand));
            else
                Banner(WinoSettingsBannerTone.Warning, message);
        }
        if (vm.HasPendingInvites)
            Banner(WinoSettingsBannerTone.Info, vm.PendingInvitesText, Translator.Business_PendingInvites_View, () => Run(vm.OpenJoinCommand));
        if (vm.HasAnnouncement)
        {
            var text = string.IsNullOrWhiteSpace(vm.OrganizationName) ? vm.AnnouncementText : $"{vm.OrganizationName}: {vm.AnnouncementText}";
            if (vm.HasAnnouncementLink)
                Banner(WinoSettingsBannerTone.Info, text, Translator.Business_Announcement_Open, () => Run(vm.OpenAnnouncementCommand));
            else
                Banner(WinoSettingsBannerTone.Info, text);
        }
        if (vm.HasDisallowedAccounts)
            Banner(WinoSettingsBannerTone.Warning, vm.DisallowedAccountsText);
        if (vm.IsDeviceAttention)
            Banner(WinoSettingsBannerTone.Warning, vm.DeviceStatusText);
    }

    /// <summary>For 30 days after joining: the welcome message and the first steps, each done or with its action.</summary>
    partial void AddGetStarted()
    {
        var vm = ViewModel;
        if (!vm.HasGetStarted) return;
        var rows = new List<UIView?>();
        if (vm.IsAccountStepVisible) rows.Add(StepRow(vm.AccountStepText, vm.IsAccountStepDone, Translator.Business_GetStarted_AccountButton, () => Run(vm.AddWorkAccountCommand)));
        // iOS has no app lock page (CanOpenAppLockPage), so its step is left out.
        if (vm.IsAppLockStepVisible && vm.CanOpenAppLockPage)
            rows.Add(StepRow(vm.AppLockStepText, vm.IsAppLockStepDone, Translator.Business_Policy_AppLock, () => Run(vm.OpenAppLockCommand)));
        if (vm.IsSignatureStepVisible)
            rows.Add(StepRow(Translator.Business_GetStarted_Signature, false, Translator.Business_UseCompanySignature, () => Run(vm.ApplyCompanySignatureCommand)));
        rows.Add(StepRow(vm.DetailsStepText, vm.IsDetailsStepDone, Translator.Business_GetStarted_DetailsButton, () => Run(vm.OpenMyDetailsCommand)));
        if (vm.HasWelcomeLink) rows.Add(ActionRowFor(Translator.Business_GetStarted_OpenLink, () => Run(vm.OpenWelcomeLinkCommand)));
        rows.Add(ActionRowFor(Translator.Business_GetStarted_Hide, () => Run(vm.HideGetStartedCommand)));
        var group = AddSection(vm.WelcomeTitle, vm.WelcomeText, rows.ToArray());
        group.AccessibilityIdentifier = "BusinessGetStarted";
    }

    /// <summary>A Get started step: a checkmark once it is done, otherwise the step on a chevron that runs its action (a step title is too long to share the row with the action's name).</summary>
    private static WinoSettingsRow StepRow(string text, bool done, string actionTitle, Action action)
    {
        if (done) return new WinoSettingsRow(text) { IsChecked = true };
        var row = new WinoSettingsRow(text) { Accessory = WinoSettingsAccessory.Chevron, Activates = true, AccessibilityHint = actionTitle };
        row.Activated += (_, _) => action();
        return row;
    }

    partial void AddSupport()
    {
        var vm = ViewModel;
        if (!vm.HasSupportContact) return;
        var rows = new List<UIView?>();
        if (vm.HasSupportPhone) rows.Add(new WinoSettingsRow(vm.SupportPhone));
        if (vm.HasSupportEmail) rows.Add(ActionRowFor(Translator.Business_Support_Email, () => Run(vm.ContactSupportCommand)));
        if (vm.HasSupportLink) rows.Add(ActionRowFor(Translator.Business_Support_Link, () => Run(vm.OpenSupportLinkCommand)));
        var notes = new List<string> { vm.SupportDescription };
        if (vm.HasReportAddress) notes.Add(vm.ReportAddressText);
        if (vm.HasPracticeNotice) notes.Add(vm.PracticeNoticeText);
        AddSection(Translator.Business_Support_Header, string.Join("\n\n", notes.Where(note => !string.IsNullOrWhiteSpace(note))), rows.ToArray());
    }

    /// <summary>The member's last reports to IT with the verdict, one line each.</summary>
    partial void AddReports()
    {
        var vm = ViewModel;
        if (!vm.HasReportsCard) return;
        var rows = vm.HasReports
            ? vm.ReportsText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line => (UIView?)new WinoSettingsRow(line)).ToArray()
            : [new WinoSettingsRow(vm.ReportsEmptyText)];
        AddSection(Translator.Business_Reports_Title, vm.ReportsDescription, rows);
    }

    /// <summary>Wino Business only: what the last device report sent and whether anything needs attention.</summary>
    partial void AddDevice()
    {
        var vm = ViewModel;
        if (!vm.HasDeviceCompliance) return;
        AddSection(Translator.Business_Section_Device, vm.DeviceReportedText,
            DetailRow(vm.DeviceStatusText, vm.DeviceSummaryText));
    }
}
