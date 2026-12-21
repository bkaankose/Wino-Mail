using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// About (design/pages.js "about"): the app identity, What's New, the links, and Diagnostics as a detail page. Links
/// open outside the app, so each carries the open-outside glyph instead of a chevron.
/// </summary>
public sealed class AboutPageViewController(AboutPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AboutPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var appIcon = new UIImageView
        {
            Image = AppIconImage(),
            ContentMode = UIViewContentMode.ScaleAspectFit,
            ClipsToBounds = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        appIcon.Layer.CornerRadius = 12;
        appIcon.Hidden = appIcon.Image is null;
        WinoLayout.Size(appIcon, 56, 56);
        var name = WinoStyle.Label("Wino Mail", WinoStyle.Heading, WinoStyle.PrimaryText);
        var version = WinoStyle.Label(Translator.SettingsAboutVersion + vm.VersionName, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        version.TextAlignment = UITextAlignment.Center;
        var hero = WinoLayout.VStack(WinoStyle.Space2, appIcon, name, version);
        hero.Alignment = UIStackViewAlignment.Center;
        Add(hero);

        AddSection(null, null, NavigationRow(Translator.SettingsWhatsNew_Title, () => vm.OpenWhatsNewCommand.Execute(null)));

        AddSection(null, null,
            LinkRow(Translator.SettingsSupportEmail_Title, () => vm.SupportEmailUrl),
            LinkRow(Translator.SettingsWebsite_Title, () => vm.WebsiteUrl),
            LinkRow(Translator.SettingsAboutGithub_Title, () => vm.GitHubUrl),
            LinkRow(Translator.Mobile_About_Discord, () => vm.DiscordChannelUrl),
            LinkRow(Translator.Mobile_About_Donate, () => vm.PaypalUrl),
            LinkRow(Translator.SettingsPrivacyPolicy_Title, () => vm.PrivacyPolicyUrl));

        AddSection(null, null, SubPageRow(Translator.SettingsDiagnostics_Title, null, BuildDiagnostics));
    }

    /// <summary>The Diagnostics detail page: log sharing, then the diagnostic ID with its copy action.</summary>
    private void BuildDiagnostics()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;

        AddSection(Translator.Mobile_Diagnostics_Logs, Translator.Mobile_Diagnostics_LogsFooter,
            CommandRow(Translator.Mobile_Diagnostics_ShareLogs, vm.ShareWinoLogCommand),
            CommandRow(Translator.Mobile_Diagnostics_UploadLogs, vm.UploadWinoLogsCommand));

        var id = InfoRow(Translator.SettingsDiagnostics_DiagnosticId_Title, p.DiagnosticId);
        Bind.Bind(p, nameof(p.DiagnosticId), s => s.DiagnosticId, value => id.Value = value);
        AddSection(null, Translator.Mobile_Diagnostics_IdFooter, id, CommandRow(Translator.Mobile_Diagnostics_CopyId, vm.CopyDiagnosticIdCommand));
    }

    /// <summary>A link row: the title, the open-outside glyph, and a tap that opens the address.</summary>
    private WinoSettingsRow LinkRow(string title, Func<string> url)
    {
        var row = new WinoSettingsRow(title)
        {
            Accessory = WinoSettingsAccessory.None,
            Trailing = new WinoIconView(WinoIconGlyph.Open, 16, WinoSettingsStyle.Chevron),
            Activates = true,
        };
        row.Activated += (_, _) => ViewModel.NavigateCommand.Execute(url());
        return row;
    }

    /// <summary>The primary app icon named by the bundle's CFBundleIcons, or null.</summary>
    private static UIImage? AppIconImage()
    {
        if (NSBundle.MainBundle.InfoDictionary is not { } info) return null;
        if (info["CFBundleIcons"] is not NSDictionary icons) return null;
        if (icons["CFBundlePrimaryIcon"] is not NSDictionary primary) return null;
        if (primary["CFBundleIconFiles"] is not NSArray { Count: > 0 } files) return null;
        var last = files.GetItem<NSString>(files.Count - 1);
        return last is null ? null : UIImage.FromBundle(last.ToString());
    }
}
