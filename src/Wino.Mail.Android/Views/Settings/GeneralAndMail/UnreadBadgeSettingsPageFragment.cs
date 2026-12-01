using System.Globalization;
using Android.Views;
using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// Unread badges: per-account contribution to the combined badge and launch behaviour (Windows UnreadBadgeSettingsPage,
/// iOS UnreadBadgeSettingsPageViewController, same strings). Each account card keeps its switch trailing; the unread
/// count and Configure sit under the text on phone width.
/// </summary>
public sealed class UnreadBadgeSettingsPageFragment : SettingsPageFragment<UnreadBadgeSettingsPageViewModel>
{
    private WinoSettingsGroup? _accounts;
    private BindingScope? _rowScope;

    protected override void BuildPage()
    {
        var vm = VM;
        Intro(WinoSettingsArt.Badge, Translator.UnreadBadges_Title, Translator.Mobile_UnreadBadges_Text);
        _switches = Add(new WinoSettingsGroup(Ctx, Translator.Mobile_UnreadBadges_CountOnIcon, Translator.Mobile_UnreadBadges_CountFooter));
        _accounts = Add(new WinoSettingsGroup(Ctx, Translator.Mobile_UnreadBadges_PerAccount));
        Bindings.Own(new ActionDisposable(() => _rowScope?.Dispose()));
        Bind.Collection(vm.Accounts, RebuildAccounts);

        // Opening the counted folder at launch needs a taskbar or Dock badge (not mobile).
        if (!vm.IsLaunchNavigationAvailable) return;

        AddGroup(Translator.UnreadBadges_LaunchBehaviour_Title,
            Card(Translator.UnreadBadges_Launch_Title, Translator.UnreadBadges_Launch_Description, WinoIconGlyph.Open,
                Bind.Switch(vm, nameof(vm.IsLaunchNavigationEnabled), s => s.IsLaunchNavigationEnabled, (s, v) => s.IsLaunchNavigationEnabled = v, Translator.UnreadBadges_Launch_Title)));
    }

    private WinoSettingsGroup? _switches;

    private void RebuildAccounts()
    {
        if (_accounts is not { } accounts || _switches is not { } switches) return;
        _rowScope?.Dispose();
        _rowScope = new BindingScope();
        var rows = Bind.Child(_rowScope);
        accounts.Clear();
        switches.Clear();
        foreach (var account in VM.Accounts.ToList())
        {
            switches.Add(Card(account.AccountName ?? string.Empty, null, WinoIconGlyph.Person,
                rows.Switch(account, nameof(account.ContributesToTaskbar), a => a.ContributesToTaskbar, (a, v) => a.ContributesToTaskbar = v, account.AccountName)));

            var count = Text(string.Format(CultureInfo.CurrentCulture, Translator.UnreadBadges_Account_UnreadFormat, account.UnreadCount), WinoTextStyle.Description);
            var row = NavigationCard(account.AccountName ?? string.Empty, null, WinoIconGlyph.Person,
                () => VM.ConfigureAccountCommand.Execute(account), count);
            accounts.Add(row);
        }
        switches.Visibility = switches.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
        accounts.Visibility = accounts.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
    }
}
