using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Manage accounts (design/pages.js "accounts"): one row per account with its address, or "Account needs attention" on the
/// second line; the account groups with their count; Create account group and Reorder; and the unlimited accounts meter
/// with the upgrade action. Add account is the navigation bar's "+".
/// </summary>
public sealed class ManageAccountsPageViewController(AccountManagementViewModel viewModel, IPictureStorageService pictures, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AccountManagementViewModel>(viewModel, dispatcher, logger)
{
    private readonly WinoSettingsGroup _accounts = new();
    private readonly WinoSettingsGroup _merged = new(Translator.Mobile_Accounts_Groups, Translator.Mobile_Accounts_GroupsFooter);
    private readonly UILabel _empty = WinoStyle.Label(Translator.SettingsNoAccountSetupMessage, WinoSettingsStyle.Subhead, WinoSettingsStyle.SecondaryLabel, 0);
    private BindingScope? _rowScope;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        BarButton(WinoIconGlyph.Add, Translator.Buttons_AddAccount, vm.AddNewAccountCommand);

        Add(_accounts);
        Add(_empty);

        AddSection(null, null,
            CommandRow(Translator.Mobile_Accounts_CreateGroup, vm.CreateAccountGroupCommand),
            CommandRow(Translator.Mobile_Accounts_Reorder, vm.ReorderAccountsCommand));
        Add(_merged);

        var unlimited = AddSection(Translator.WinoAddOn_UNLIMITED_ACCOUNTS_Name, Translator.Mobile_Accounts_UnlimitedFooter,
            new WinoSettingsRow(string.Empty) { Detail = UsageMeter() },
            CommandRow(Translator.Mobile_Accounts_Upgrade, vm.PurchaseUnlimitedAccountCommand));
        Bind.Visible(unlimited, vm, nameof(vm.IsPurchasePanelVisible), s => s.IsPurchasePanelVisible);

        Bind.Collection(vm.Accounts, RebuildAccounts);
    }

    /// <summary>The used and free count and its meter: amber one below the limit, red at the limit.</summary>
    private UIView UsageMeter()
    {
        var vm = ViewModel;
        var usage = WinoStyle.Label(vm.UsedAccountsString, WinoSettingsStyle.Footnote, WinoSettingsStyle.SecondaryLabel);
        var meter = new UIProgressView(UIProgressViewStyle.Default) { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoAccessibility.Label(meter, Translator.WinoAddOn_UNLIMITED_ACCOUNTS_Name);
        void UpdateUsage()
        {
            usage.Text = vm.UsedAccountsString;
            var value = vm.FREE_ACCOUNT_COUNT <= 0 ? 0 : Math.Min(1, (double)vm.UsedAccountCount / vm.FREE_ACCOUNT_COUNT);
            meter.Progress = (float)value;
            meter.ProgressTintColor = vm.IsAccountCreationBlocked ? WinoStyle.Critical : vm.IsAccountCreationAlmostOnLimit ? WinoStyle.Caution : WinoStyle.Accent;
            meter.AccessibilityValue = vm.UsedAccountsString;
        }
        Bind.Bind(vm, nameof(vm.UsedAccountsString), s => s.UsedAccountsString, _ => UpdateUsage());
        Bind.Bind(vm, nameof(vm.IsAccountCreationBlocked), s => s.IsAccountCreationBlocked, _ => UpdateUsage());
        Bind.Bind(vm, nameof(vm.HasUnlimitedAccountProduct), s => s.HasUnlimitedAccountProduct, _ => UpdateUsage());
        Bind.Collection(vm.Accounts, UpdateUsage);
        UpdateUsage();

        var stack = WinoLayout.VStack(6, usage, meter);
        stack.Alignment = UIStackViewAlignment.Fill;
        return stack;
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeAsync(mode, parameter);

    private void RebuildAccounts()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_rowScope);
        _accounts.Clear();
        _merged.Clear();

        foreach (var item in ViewModel.Accounts.ToList())
        {
            switch (item)
            {
                case AccountProviderDetailViewModel account:
                    _accounts.Add(AccountRow(account, rows));
                    break;
                case MergedAccountProviderDetailViewModel merged:
                    _merged.Add(MergedRow(merged));
                    break;
            }
        }

        _accounts.Hidden = _accounts.RowCount == 0;
        _merged.Hidden = _merged.RowCount == 0;
        _empty.Hidden = ViewModel.Accounts.Count > 0;
    }

    /// <summary>An account: its name, the address (or the attention line), and the account's icon.</summary>
    private WinoSettingsRow AccountRow(AccountProviderDetailViewModel account, SettingsBinder rows)
    {
        var row = new WinoSettingsRow(account.Account?.Name ?? string.Empty, AccountIcon(account.Account))
        {
            Accessory = WinoSettingsAccessory.Chevron,
            Activates = true,
            Subtitle = SecondLine(account),
        };
        row.Activated += (_, _) =>
        {
            var command = ViewModel.NavigateAccountDetailsCommand;
            if (command.CanExecute(account)) command.Execute(account);
        };
        rows.Bind(account, nameof(account.Account), a => a.Account, value =>
        {
            row.Title = value?.Name ?? string.Empty;
            row.Subtitle = SecondLine(account);
        });
        return row;
    }

    /// <summary>The address, or the attention line for an account that needs a sign-in.</summary>
    private static string? SecondLine(AccountProviderDetailViewModel account)
        => account.Account?.AttentionReason is { } reason && reason != AccountAttentionReason.None
            ? Translator.Mobile_Accounts_NeedsAttention
            : account.DescriptionText;

    /// <summary>An account group: its name, the count of its accounts, and a tap that opens the group's page.</summary>
    private WinoSettingsRow MergedRow(MergedAccountProviderDetailViewModel merged)
    {
        var row = NavigationRow(merged.MergedInbox?.Name ?? string.Empty, () =>
        {
            var command = ViewModel.EditMergedAccountsCommand;
            if (command.CanExecute(merged)) command.Execute(merged);
        }, string.Format(Translator.Mobile_Accounts_Count, merged.HoldingAccounts.Count));
        return row;
    }

    private WinoAccountIconView AccountIcon(MailAccount? account)
    {
        var icon = new WinoAccountIconView(32);
        icon.Account = account is null ? null : MailAccountIconInfoFactory.Create(account, pictures);
        return icon;
    }
}
