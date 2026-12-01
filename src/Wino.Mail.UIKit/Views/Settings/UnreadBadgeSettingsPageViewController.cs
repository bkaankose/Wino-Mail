using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Unread badges (design/pages.js "unread-badges"): an intro, one switch per account that counts toward the app icon
/// badge, and one row per account that opens its badge page (Windows UnreadBadgeSettingsPage).
/// </summary>
public sealed class UnreadBadgeSettingsPageViewController(UnreadBadgeSettingsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<UnreadBadgeSettingsPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly WinoSettingsGroup _countOnIcon = new(Translator.Mobile_UnreadBadges_CountOnIcon, Translator.Mobile_UnreadBadges_CountFooter);
    private readonly WinoSettingsGroup _perAccount = new(Translator.Mobile_UnreadBadges_PerAccount);
    private BindingScope? _rowScope;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        Intro(Translator.UnreadBadges_Title, Translator.Mobile_UnreadBadges_Text, WinoSettingsIllustration.Badge);
        Add(_countOnIcon);
        Add(_perAccount);
        Bind.Collection(vm.Accounts, RebuildAccounts);
    }

    private void RebuildAccounts()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_rowScope);
        _countOnIcon.Clear();
        _perAccount.Clear();

        foreach (var account in ViewModel.Accounts.ToList())
        {
            _countOnIcon.Add(rows.SwitchRow(account, account.AccountName ?? string.Empty, nameof(account.ContributesToTaskbar),
                a => a.ContributesToTaskbar, (a, v) => a.ContributesToTaskbar = v));

            var row = NavigationRow(account.AccountName ?? string.Empty, () => ViewModel.ConfigureAccountCommand.Execute(account),
                string.Format(Translator.UnreadBadges_Account_UnreadFormat, account.UnreadCount));
            _perAccount.Add(row);
        }
        _countOnIcon.Hidden = _countOnIcon.RowCount == 0;
        _perAccount.Hidden = _perAccount.RowCount == 0;
    }
}
