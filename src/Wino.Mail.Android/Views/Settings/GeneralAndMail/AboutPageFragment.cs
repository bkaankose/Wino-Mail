using Android.Views;
using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Settings;
using Wino.Presentation.Android;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// About: app identity, links, diagnostics and version (Windows AboutPage, iOS AboutPageViewController, same card order).
/// The Microsoft Store link follows the ViewModel's store availability, which is false on Android.
/// </summary>
public sealed class AboutPageFragment : SettingsPageFragment<AboutPageViewModel>
{
    protected override void BuildPage()
    {
        var vm = VM;
        var p = vm.PreferencesService;

        var version = Text(Translator.SettingsAboutVersion + vm.VersionName, WinoTextStyle.Description);
        AddGroup(null, Card("Wino Mail", null, WinoIconGlyph.None, version));

        AddGroup(null, CommandCard(Translator.SettingsWhatsNew_Title, null, WinoIconGlyph.Announcement, vm.OpenWhatsNewCommand));

        var links = Group(null,
            Link(Translator.SettingsSupportEmail_Title, Translator.SettingsSupportEmail_Description, WinoIconGlyph.NewMail, () => vm.SupportEmailUrl),
            Link(Translator.SettingsWebsite_Title, Translator.SettingsWebsite_Description, WinoIconGlyph.Globe, () => vm.WebsiteUrl),
            Link(Translator.SettingsAboutGithub_Title, Translator.SettingsAboutGithub_Description, WinoIconGlyph.GitHub, () => vm.GitHubUrl),
            Link(Translator.Mobile_About_Discord, null, WinoIconGlyph.Discord, () => vm.DiscordChannelUrl));
        if (vm.IsMicrosoftStoreAvailable)
            links.Add(Link(Translator.SettingsStore_Title, Translator.SettingsStore_Description, WinoIconGlyph.MicrosoftStore, () => "Store"));
        links.Add(Link(Translator.Mobile_About_Donate, null, WinoIconGlyph.PayPal, () => vm.PaypalUrl));
        links.Add(Link(Translator.SettingsPrivacyPolicy_Title, null, WinoIconGlyph.Eye, () => vm.PrivacyPolicyUrl));
        Add(links);

        // Diagnostics is a page of its own: logs (share, upload) and the diagnostic ID.
        var identifier = Bind.Label(p, nameof(p.DiagnosticId), s => s.DiagnosticId, maximumLines: 0);
        identifier.SetTextIsSelectable(true);
        var diagnosticId = Card(Translator.SettingsDiagnostics_DiagnosticId_Title, Translator.Mobile_Diagnostics_IdFooter, WinoIconGlyph.None, identifier);
        var diagnostics = Expander(Translator.SettingsDiagnostics_Title, null, WinoIconGlyph.Bug, null,
            ActionCard(Translator.Mobile_Diagnostics_ShareLogs, vm.ShareWinoLogCommand),
            ActionCard(Translator.Mobile_Diagnostics_UploadLogs, vm.UploadWinoLogsCommand),
            diagnosticId,
            ActionCard(Translator.Mobile_Diagnostics_CopyId, vm.CopyDiagnosticIdCommand));
        diagnostics.OpensPage = true;
        diagnostics.Footer = Translator.Mobile_Diagnostics_LogsFooter;
        AddGroup(null, diagnostics);
    }

    private WinoSettingsCard Link(string header, string? description, WinoIconGlyph icon, Func<string> url)
    {
        var card = CommandCard(header, null, icon, VM.NavigateCommand, () => url());
        card.SetActionIcon(WinoIconGlyph.Open);
        return card;
    }
}
