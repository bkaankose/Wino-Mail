using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Privacy and security (design/pages.js "privacy"): the intro names the current mode and shows three status chips; the
/// remote content modes are a detail page with a checkmark list, and the rules, links, senders, attachments and sharing
/// are rows with their switches. The log folder action lives in About › Diagnostics.
/// </summary>
public sealed class PrivacySecurityPageViewController(PrivacySecurityPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<PrivacySecurityPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;

        var intro = Intro(vm.HeroTitle, vm.HeroDescription, WinoSettingsIllustration.Shield);
        void RefreshIntro()
        {
            intro.SetTitle(vm.HeroTitle);
            intro.SetText(vm.HeroDescription);
            intro.SetChips(vm.HeroModeStatus, vm.HeroRuleStatus, vm.HeroLinkStatus);
        }
        Bind.Bind(vm, nameof(vm.HeroTitle), s => s.HeroTitle, _ => RefreshIntro());
        Bind.Bind(vm, nameof(vm.HeroDescription), s => s.HeroDescription, _ => RefreshIntro());
        Bind.Bind(vm, nameof(vm.HeroModeStatus), s => s.HeroModeStatus, _ => RefreshIntro());
        Bind.Bind(vm, nameof(vm.HeroRuleStatus), s => s.HeroRuleStatus, _ => RefreshIntro());
        Bind.Bind(vm, nameof(vm.HeroLinkStatus), s => s.HeroLinkStatus, _ => RefreshIntro());
        RefreshIntro();

        // The settings a Wino Team or Wino Business organization manages are locked; leaving it restores the stored values.
        ManagedBanner(vm, s => new[]
        {
            s.RemoteContentManagedText, s.SecurityBaselineManagedText, s.ReadReceiptManagedText,
            s.PreferencesService.AreSenderPictureLookupsBlocked ? Translator.Business_Policy_SenderPictures : null,
        }, nameof(vm.RemoteContentManagedText), nameof(vm.SecurityBaselineManagedText), nameof(vm.ReadReceiptManagedText), nameof(vm.IsRemoteContentManaged));

        var remoteContent = SubPageRow(Translator.PrivacySecurity_RemoteContentHeader, null, BuildRemoteContent);
        Bind.Bind(vm, nameof(vm.ModeOptions), s => s.ModeOptions, _ => remoteContent.Value = SelectedModeTitle());
        remoteContent.Value = SelectedModeTitle();
        var senderRules = NavigationRow(Translator.PrivacySecurity_SenderRules_Title, () => vm.OpenSenderRulesCommand.Execute(null));
        Bind.Bind(vm, nameof(vm.RuleCountText), s => s.RuleCountText, text => senderRules.Value = text);
        senderRules.Value = vm.RuleCountText;
        AddSection(Translator.PrivacySecurity_RemoteContentHeader, null, remoteContent, senderRules,
            InfoRow(Translator.PrivacySecurity_Junk_Title, Translator.PrivacySecurity_Junk_AlwaysBlocked));

        AddSection(Translator.Mobile_Privacy_AlwaysLoadFrom, null,
            Locked(Bind.SwitchRow(p, Translator.Mobile_Privacy_MyContacts, nameof(p.LoadRemoteContentFromContacts), s => s.LoadRemoteContentFromContacts, (s, v) => s.LoadRemoteContentFromContacts = v),
                nameof(vm.CanChangeRemoteContent), s => s.CanChangeRemoteContent),
            Locked(Bind.SwitchRow(p, Translator.Mobile_Privacy_PeopleWritten, nameof(p.LoadRemoteContentFromRecipients), s => s.LoadRemoteContentFromRecipients, (s, v) => s.LoadRemoteContentFromRecipients = v),
                nameof(vm.CanChangeRemoteContent), s => s.CanChangeRemoteContent));

        AddSection(Translator.PrivacySecurity_LinksHeader, Translator.Mobile_Privacy_LinksFooter,
            Locked(Bind.SwitchRow(p, Translator.Mobile_Privacy_RemoveTracking, nameof(p.StripLinkTrackingParameters), s => s.StripLinkTrackingParameters, (s, v) => s.StripLinkTrackingParameters = v),
                nameof(vm.CanChangeStripLinks), s => s.CanChangeStripLinks),
            Locked(Bind.SwitchRow(p, Translator.Mobile_Privacy_ConfirmLinks, nameof(p.ConfirmBeforeOpeningLinks), s => s.ConfirmBeforeOpeningLinks, (s, v) => s.ConfirmBeforeOpeningLinks = v),
                nameof(vm.CanChangeConfirmLinks), s => s.CanChangeConfirmLinks));

        AddSection(Translator.PrivacySecurity_SendersHeader, null,
            Locked(Bind.SwitchRow(p, Translator.Mobile_Privacy_AlwaysShowAddress, nameof(p.AlwaysShowSenderAddress), s => s.AlwaysShowSenderAddress, (s, v) => s.AlwaysShowSenderAddress = v),
                nameof(vm.CanChangeSenderAddress), s => s.CanChangeSenderAddress),
            Locked(Bind.ChoiceRow(vm, Translator.PrivacySecurity_ReadReceipts_Title, vm.ReadReceiptOptions, nameof(vm.SelectedReadReceiptIndex),
                s => s.SelectedReadReceiptIndex, (s, v) => s.SelectedReadReceiptIndex = v), nameof(vm.CanChangeReadReceipts), s => s.CanChangeReadReceipts));

        var attachments = new List<UIView>();
        if (vm.IsAttachmentSecurityCheckAvailable)
            attachments.Add(Locked(Bind.SwitchRow(p, Translator.PrivacySecurity_PlatformSecurity_Title, nameof(p.CheckAttachmentsWithPlatformSecurity),
                s => s.CheckAttachmentsWithPlatformSecurity, (s, v) => s.CheckAttachmentsWithPlatformSecurity = v), nameof(vm.CanChangeAttachmentSafety), s => s.CanChangeAttachmentSafety));
        attachments.Add(Locked(Bind.SwitchRow(p, Translator.Mobile_Privacy_ProgramFiles, nameof(p.WarnBeforeOpeningExecutableAttachments),
            s => s.WarnBeforeOpeningExecutableAttachments, (s, v) => s.WarnBeforeOpeningExecutableAttachments = v), nameof(vm.CanChangeAttachmentSafety), s => s.CanChangeAttachmentSafety));
        AddSection(Translator.PrivacySecurity_AttachmentsHeader, null, attachments.ToArray());

        AddSection(Translator.Mobile_Privacy_Shared, Translator.Mobile_Privacy_SharedFooter,
            Bind.Enabled(Bind.SwitchRow(p, Translator.Mobile_Privacy_Gravatar, nameof(p.IsGravatarEnabled), s => s.IsGravatarEnabled, (s, v) => s.IsGravatarEnabled = v),
                vm, nameof(vm.IsRemoteContentManaged), s => !s.PreferencesService.AreSenderPictureLookupsBlocked),
            Bind.Enabled(Bind.SwitchRow(p, Translator.Mobile_Privacy_BrandIcons, nameof(p.IsFaviconEnabled), s => s.IsFaviconEnabled, (s, v) => s.IsFaviconEnabled = v),
                vm, nameof(vm.IsRemoteContentManaged), s => !s.PreferencesService.AreSenderPictureLookupsBlocked),
            Bind.SwitchRow(p, Translator.PrivacySecurity_Logging_Title, nameof(p.IsLoggingEnabled), s => s.IsLoggingEnabled, (s, v) => s.IsLoggingEnabled = v));

        var related = new List<WinoSettingsRow>();
        if (vm.IsNotificationsLinkAvailable)
        {
            var notifications = NavigationRow(Translator.PrivacySecurity_RelatedNotifications_Title, () => vm.OpenNotificationSettingsCommand.Execute(null));
            Bind.Bind(vm, nameof(vm.NotificationContentText), s => s.NotificationContentText, text => notifications.Value = text);
            notifications.Value = vm.NotificationContentText;
            related.Add(notifications);
        }
        if (vm.IsIntelligenceLinkAvailable)
            related.Add(NavigationRow(Translator.Mobile_Privacy_Intelligence, () => vm.OpenWinoIntelligenceCommand.Execute(null)));
        if (related.Count > 0) AddSection(Translator.Mobile_Privacy_Related, null, related.ToArray());
    }

    /// <summary>A row the organization can lock; the switch or pop-up inside follows <paramref name="read"/>.</summary>
    private WinoSettingsRow Locked(WinoSettingsRow row, string property, Func<PrivacySecurityPageViewModel, bool> read)
        => Bind.Enabled(row, ViewModel, property, read);

    /// <summary>The three modes as a checkmark list (design/pages.js "remote-content"): the title, the tagline and the recommended tag.</summary>
    private void BuildRemoteContent()
    {
        var vm = ViewModel;
        var rows = new List<WinoSettingsRow>();
        foreach (var option in vm.ModeOptions)
        {
            var row = OptionRow(option.Title, option.Tagline, option.IsSelected, () => { if (vm.CanChangeRemoteContent) option.IsSelected = true; });
            Bind.Bind(vm, nameof(vm.CanChangeRemoteContent), s => s.CanChangeRemoteContent, can => row.IsRowEnabled = can);
            if (option.IsRecommended) row.Value = option.RecommendedText;
            Bind.Bind(option, nameof(option.IsSelected), o => o.IsSelected, selected => row.IsChecked = selected);
            rows.Add(row);
        }
        AddSection(null, Translator.Mobile_Privacy_RemoteFooter, rows.ToArray());
    }

    private string SelectedModeTitle()
        => ViewModel.ModeOptions.FirstOrDefault(option => option.IsSelected)?.Title ?? string.Empty;
}
