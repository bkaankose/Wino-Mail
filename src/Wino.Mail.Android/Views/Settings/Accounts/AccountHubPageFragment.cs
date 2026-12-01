using Android.Views;
using Android.Widget;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.Accounts;

/// <summary>
/// The page of one account (iOS and macOS AccountHubPageViewController, Android design): the identity, the apps the
/// account provides (each row opens that app's page with its switch), the notification and badge pages, the server and
/// troubleshooting pages of IMAP and Exchange accounts, and removal. Every change applies at once.
/// </summary>
public sealed class AccountHubPageFragment : SettingsPageFragment<AccountHubPageViewModel>, ISettingsPageTitleSource
{
    private WinoSettingsGroup? _apps;
    private BindingScope? _appsScope;
    private IPictureStorageService? _pictures;

    public string? PageTitle => ViewModel?.Account?.Name;

    protected override void BuildPage()
    {
        var vm = VM;
        _pictures = MainApplication.Services?.GetService<IPictureStorageService>();
        Bindings.Own(new ActionDisposable(() => _appsScope?.Dispose()));
        Bind.Bind(vm, nameof(vm.Account), s => s.Account, _ => UpdateTitle());

        var attention = new WinoSettingsBanner(Ctx, Translator.AccountHub_SignInNeeded, warning: true, Translator.AccountApps_SignIn,
            () => AccountSettingsParts.Execute(vm.OpenSignInCommand, null, ReportError));
        Bind.Visible(attention, vm, nameof(vm.NeedsAttention), s => s.NeedsAttention);
        Add(attention);

        var picture = new WinoAccountIconView(Ctx) { Size = WinoTokens.Dp(Ctx, Resource.Dimension.wino_size_control) };
        Bind.Bind(vm, nameof(vm.Account), s => s.Account, account =>
        {
            picture.DisplayName = account?.Name;
            picture.Account = account is null || _pictures is null ? null : MailAccountIconInfoFactory.Create(account, _pictures);
        });
        var identity = Card(vm.AccountName, vm.HeaderDescription, WinoIconGlyph.Person);
        identity.LeadingView = picture;
        Bind.Bind(vm, nameof(vm.AccountName), s => s.AccountName, name => identity.Header = name);
        Bind.Bind(vm, nameof(vm.HeaderDescription), s => s.HeaderDescription, text => identity.Description = text);

        var name = StackedCard(Translator.AccountHub_NameHeader, null, WinoIconGlyph.Person,
            Bind.TextField(vm, nameof(vm.AccountName), s => s.AccountName, (s, v) => s.AccountName = v, Translator.AccountSettingsDialog_AccountNamePlaceholder));

        var swatches = new AccountColorSwatches(Ctx, Translator.Mobile_Account_Color);
        Bind.Bind(vm, nameof(vm.AvailableColors), s => s.AvailableColors, colors => swatches.Colors = colors.Select(color => color.Hex).ToList());
        Bind.Bind(vm, nameof(vm.SelectedColor), s => s.SelectedColor, color => swatches.SelectedHex = color?.Hex);
        EventHandler<string> picked = (_, hex) =>
        {
            var match = vm.AvailableColors.FirstOrDefault(color => string.Equals(color.Hex, hex, StringComparison.OrdinalIgnoreCase));
            if (match is not null) vm.SelectedColor = match;
        };
        swatches.SelectionChanged += picked;
        Bindings.Own(new ActionDisposable(() => swatches.SelectionChanged -= picked));
        var colorRow = Stack(Resource.Dimension.wino_space_s, Text(Translator.Mobile_Account_Color, WinoTextStyle.SettingsRowTitle), swatches.View,
            Row(Bind.Button(Translator.Buttons_Reset, vm.ResetColorCommand)));
        WinoTokens.Pad(colorRow, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_m, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_m);

        var pictureCard = Card(Translator.AccountDetailsPage_ProfilePictureTitle, vm.ProfilePictureDescription, WinoIconGlyph.Person);
        Bind.Bind(vm, nameof(vm.ProfilePictureDescription), s => s.ProfilePictureDescription, description => pictureCard.Description = description);
        pictureCard.BottomContent = AccountSettingsParts.Wrap(Ctx,
            Bind.Button(Translator.AccountDetailsPage_ProfilePictureChange, vm.ChangeProfilePictureCommand),
            Bind.Button(Translator.AccountDetailsPage_ProfilePictureRemove, vm.RemoveProfilePictureCommand),
            Bind.Button(Translator.AccountDetailsPage_ProfilePictureRefresh, vm.RefreshProfilePictureCommand));

        var identityGroup = Group(null, identity, name);
        identityGroup.AddFlush(colorRow);
        identityGroup.Add(pictureCard);
        Add(identityGroup);

        _apps = Group(Translator.AccountHub_AppsHeader);
        _apps.Footer = Translator.Mobile_Account_AppsFooter;
        Add(_apps);
        Bind.Collection(vm.Apps, RebuildApps);

        var alerts = Group(Translator.Mobile_Account_AlertsHeader,
            NavigationCard(Translator.SettingsNotifications_Title, null, WinoIconGlyph.Alert, () => Navigate(WinoPage.NotificationSettingsPage)),
            NavigationCard(Translator.UnreadBadges_Title, null, WinoIconGlyph.AlertBadge, () => OpenAccountPage(WinoPage.AccountUnreadBadgePage)));
        Add(alerts);

        var server = Group(Translator.ImapSetup_ServerHeader,
            NavigationCard(Translator.Mobile_Account_ServerSettings, null, WinoIconGlyph.Key, EditServerSettings),
            CommandCard(Translator.AccountHub_TroubleshootingTitle, Translator.AccountHub_TroubleshootingDescription, WinoIconGlyph.Wrench, vm.OpenTroubleshootingCommand));
        server.Footer = Translator.Mobile_Account_ServerFooter;
        Bind.Visible(server, vm, nameof(vm.IsTroubleshootingVisible), s => s.IsTroubleshootingVisible);
        Add(server);

        AddGroup(null, ActionCard(Translator.Mobile_Account_Delete, vm.RemoveAccountCommand, destructive: true));
    }

    private void RebuildApps()
    {
        if (_apps is null) return;
        _appsScope?.Dispose();
        var scope = new BindingScope();
        _appsScope = scope;
        var rows = Bind.Child(scope);
        _apps.Clear();
        foreach (var item in VM.Apps.ToList())
        {
            var card = NavigationCard(item.Title, null, item.Icon, () => { if (VM.OpenAppCommand.CanExecute(item.App)) VM.OpenAppCommand.Execute(item.App); });
            rows.Bind(item, nameof(item.IsOn), s => s.IsOn,
                on => card.Value = on ? Translator.Android_Settings_On : Translator.Android_Settings_Off);
            rows.Visible(card, item, nameof(item.IsOffered), s => s.IsOffered);
            _apps.Add(card);
        }
    }

    /// <summary>The IMAP and CalDAV server settings of the account, in the edit mode of the account setup page.</summary>
    private void EditServerSettings()
    {
        if (VM.Account is not { } account) return;
        WeakReferenceMessenger.Default.Send(new BreadcrumbNavigationRequested(Translator.ImapCalDavSettingsPage_TitleEdit, WinoPage.ImapCalDavSettingsPage,
            ImapCalDavSettingsNavigationContext.CreateForEditMode(account.Id)));
    }

    /// <summary>Opens a page that is about this account (the account's notifications, unread badges).</summary>
    private void OpenAccountPage(WinoPage page)
    {
        if (VM.Account is { } account) Navigate(page, account.Id);
    }
}
