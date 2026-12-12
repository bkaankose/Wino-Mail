using Android.Views;
using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;

using Wino.Mail.Controls.Android.Settings;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// Privacy and security (Windows PrivacySecurityPage, same sections and order). The Windows mode cards become one picker
/// row whose detail page lists the three modes, with the selected mode's tagline and note as its footer. The sender
/// rules expander is flattened into a row that opens the rules page and the two exception switches. The Windows
/// Security card follows the attachment security capability, which is off on Android.
/// </summary>
public sealed class PrivacySecurityPageFragment : SettingsPageFragment<PrivacySecurityPageViewModel>
{
    protected override void BuildPage()
    {
        var vm = VM;
        var p = vm.PreferencesService;

        var intro = new WinoSettingsPageIntro(Ctx, WinoSettingsArt.Shield, vm.HeroTitle, vm.HeroDescription, null);
        Bind.Bind(vm, nameof(vm.HeroTitle), s => s.HeroTitle, _ => intro.Update(vm.HeroTitle, vm.HeroDescription));
        Bind.Bind(vm, nameof(vm.HeroDescription), s => s.HeroDescription, _ => intro.Update(vm.HeroTitle, vm.HeroDescription));
        Add(intro, fullWidth: true);

        // Wino Team and Wino Business: what the organization manages shows above the settings it locks (Windows info bars).
        Add(ManagedBar(nameof(vm.RemoteContentManagedText), s => s.RemoteContentManagedText, nameof(vm.IsRemoteContentManaged), s => s.IsRemoteContentManaged));

        var mode = Card(Translator.PrivacySecurity_RemoteContentHeader, null, WinoIconGlyph.Shield,
            Bind.PopUpDescribed<PrivacySecurityPageViewModel, RemoteContentModeOption>(vm, s => s.ModeOptions, option => option.Title, option => option.Tagline,
                nameof(vm.SelectedMode), s => Array.Find(s.ModeOptions, option => option.Mode == s.SelectedMode), (s, option) => s.SelectedMode = option.Mode));
        Bind.Enabled(mode, vm, nameof(vm.IsRemoteContentManaged), s => s.CanChangeRemoteContent);
        AddGroup(Translator.PrivacySecurity_RemoteContentHeader,
            mode,
            NavigationCard(Translator.PrivacySecurity_SenderRules_Title, null, WinoIconGlyph.People,
                () => vm.OpenSenderRulesCommand.Execute(null),
                Bind.Label(vm, nameof(vm.RuleCountText), s => s.RuleCountText)),
            Card(Translator.PrivacySecurity_Junk_Title, null, WinoIconGlyph.None,
                Caption(Translator.PrivacySecurity_Junk_AlwaysBlocked)));

        AddGroup(Translator.Mobile_Privacy_AlwaysLoadFrom,
            Bind.Enabled(Card(Translator.Mobile_Privacy_MyContacts, null, WinoIconGlyph.None,
                Bind.Switch(p, nameof(p.LoadRemoteContentFromContacts), s => s.LoadRemoteContentFromContacts, (s, v) => s.LoadRemoteContentFromContacts = v, Translator.Mobile_Privacy_MyContacts)),
                vm, nameof(vm.IsRemoteContentManaged), s => s.CanChangeRemoteContent),
            Bind.Enabled(Card(Translator.Mobile_Privacy_PeopleWritten, null, WinoIconGlyph.None,
                Bind.Switch(p, nameof(p.LoadRemoteContentFromRecipients), s => s.LoadRemoteContentFromRecipients, (s, v) => s.LoadRemoteContentFromRecipients = v, Translator.Mobile_Privacy_PeopleWritten)),
                vm, nameof(vm.IsRemoteContentManaged), s => s.CanChangeRemoteContent));

        Add(ManagedBar(nameof(vm.SecurityBaselineManagedText), s => s.SecurityBaselineManagedText, nameof(vm.IsSecurityBaselineManaged), s => s.IsSecurityBaselineManaged));
        var links = AddGroup(Translator.PrivacySecurity_LinksHeader,
            Bind.Enabled(Card(Translator.Mobile_Privacy_RemoveTracking, null, WinoIconGlyph.Link,
                Bind.Switch(p, nameof(p.StripLinkTrackingParameters), s => s.StripLinkTrackingParameters, (s, v) => s.StripLinkTrackingParameters = v, Translator.Mobile_Privacy_RemoveTracking)),
                vm, nameof(vm.CanChangeStripLinks), s => s.CanChangeStripLinks),
            Bind.Enabled(Card(Translator.Mobile_Privacy_ConfirmLinks, null, WinoIconGlyph.Open,
                Bind.Switch(p, nameof(p.ConfirmBeforeOpeningLinks), s => s.ConfirmBeforeOpeningLinks, (s, v) => s.ConfirmBeforeOpeningLinks = v, Translator.Mobile_Privacy_ConfirmLinks)),
                vm, nameof(vm.CanChangeConfirmLinks), s => s.CanChangeConfirmLinks));
        links.Footer = Translator.Mobile_Privacy_LinksFooter;

        Add(ManagedBar(nameof(vm.ReadReceiptManagedText), s => s.ReadReceiptManagedText, nameof(vm.CanChangeReadReceipts), s => s.IsReadReceiptManaged));
        AddGroup(Translator.PrivacySecurity_SendersHeader,
            Bind.Enabled(Card(Translator.Mobile_Privacy_AlwaysShowAddress, null, WinoIconGlyph.Person,
                Bind.Switch(p, nameof(p.AlwaysShowSenderAddress), s => s.AlwaysShowSenderAddress, (s, v) => s.AlwaysShowSenderAddress = v, Translator.Mobile_Privacy_AlwaysShowAddress)),
                vm, nameof(vm.CanChangeSenderAddress), s => s.CanChangeSenderAddress),
            Bind.Enabled(Card(Translator.PrivacySecurity_ReadReceipts_Title, null, WinoIconGlyph.MailCheckmark,
                Bind.PopUp(vm, vm.ReadReceiptOptions, nameof(vm.SelectedReadReceiptIndex),
                    s => s.SelectedReadReceiptIndex, (s, v) => s.SelectedReadReceiptIndex = v)),
                vm, nameof(vm.CanChangeReadReceipts), s => s.CanChangeReadReceipts));

        AddGroup(Translator.PrivacySecurity_AttachmentsHeader,
            vm.IsAttachmentSecurityCheckAvailable
                ? Bind.Enabled(Card(Translator.PrivacySecurity_PlatformSecurity_Title, null, WinoIconGlyph.Shield,
                    Bind.Switch(p, nameof(p.CheckAttachmentsWithPlatformSecurity), s => s.CheckAttachmentsWithPlatformSecurity, (s, v) => s.CheckAttachmentsWithPlatformSecurity = v, Translator.PrivacySecurity_PlatformSecurity_Title)),
                    vm, nameof(vm.CanChangeAttachmentSafety), s => s.CanChangeAttachmentSafety)
                : null,
            Bind.Enabled(Card(Translator.Mobile_Privacy_ProgramFiles, null, WinoIconGlyph.Attachment,
                Bind.Switch(p, nameof(p.WarnBeforeOpeningExecutableAttachments), s => s.WarnBeforeOpeningExecutableAttachments, (s, v) => s.WarnBeforeOpeningExecutableAttachments = v, Translator.Mobile_Privacy_ProgramFiles)),
                vm, nameof(vm.CanChangeAttachmentSafety), s => s.CanChangeAttachmentSafety));

        var shared = AddGroup(Translator.Mobile_Privacy_Shared,
            Bind.Enabled(Card(Translator.Mobile_Privacy_Gravatar, null, WinoIconGlyph.Person,
                    Bind.Switch(p, nameof(p.IsGravatarEnabled), s => s.IsGravatarEnabled, (s, v) => s.IsGravatarEnabled = v, Translator.Mobile_Privacy_Gravatar)),
                p, nameof(p.IsShowSenderPicturesEnabled), s => s.IsShowSenderPicturesEnabled && !s.AreSenderPictureLookupsBlocked),
            Bind.Enabled(Card(Translator.Mobile_Privacy_BrandIcons, null, WinoIconGlyph.Globe,
                    Bind.Switch(p, nameof(p.IsFaviconEnabled), s => s.IsFaviconEnabled, (s, v) => s.IsFaviconEnabled = v, Translator.Mobile_Privacy_BrandIcons)),
                p, nameof(p.IsShowSenderPicturesEnabled), s => s.IsShowSenderPicturesEnabled && !s.AreSenderPictureLookupsBlocked),
            Card(Translator.PrivacySecurity_Logging_Title, null, WinoIconGlyph.Bug,
                Bind.Switch(p, nameof(p.IsLoggingEnabled), s => s.IsLoggingEnabled, (s, v) => s.IsLoggingEnabled = v, Translator.PrivacySecurity_Logging_Title)));
        // The organization stops sender-picture lookups (Windows MessageListSenderPicturesManagedInfoBar).
        shared.Footer = p.AreSenderPictureLookupsBlocked
            ? Translator.Mobile_Privacy_SharedFooter + "\n" + Translator.Business_Policy_SenderPictures
            : Translator.Mobile_Privacy_SharedFooter;

        AddGroup(Translator.Mobile_Privacy_Related,
            vm.IsNotificationsLinkAvailable
                ? NavigationCard(Translator.PrivacySecurity_RelatedNotifications_Title, null, WinoIconGlyph.Alert,
                    () => vm.OpenNotificationSettingsCommand.Execute(null),
                    Bind.Label(vm, nameof(vm.NotificationContentText), s => s.NotificationContentText))
                : null,
            vm.IsSignaturesLinkAvailable
                ? NavigationCard(Translator.PrivacySecurity_RelatedSignatures_Title, null, WinoIconGlyph.None,
                    () => vm.OpenSignatureAndEncryptionCommand.Execute(null))
                : null,
            vm.IsIntelligenceLinkAvailable
                ? NavigationCard(Translator.Mobile_Privacy_Intelligence, null, WinoIconGlyph.None,
                    () => vm.OpenWinoIntelligenceCommand.Execute(null))
                : null);
    }

    /// <summary>An info bar shown while the organization manages the settings under it.</summary>
    private Wino.Mail.Controls.Android.Common.WinoInfoBar ManagedBar(string messageProperty, Func<PrivacySecurityPageViewModel, string> message,
        string openProperty, Func<PrivacySecurityPageViewModel, bool> isOpen)
    {
        var bar = InfoBar(Wino.Mail.Controls.Android.Common.WinoInfoBarSeverity.Informational, null, message(VM));
        Bind.Bind(VM, messageProperty, message, text => bar.Message = text);
        return Bind.Visible(bar, VM, openProperty, isOpen);
    }
}
