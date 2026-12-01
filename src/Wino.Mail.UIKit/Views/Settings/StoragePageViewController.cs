using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Storage (design/pages.js "storage"): the downloaded mail on this device with a scan action, then one row per account
/// that shows its size and opens the account's page (design/pages.js "storage-account"), where the old mail is deleted.
/// </summary>
public sealed class StoragePageViewController(StoragePageViewModel viewModel, IPictureStorageService pictures, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<StoragePageViewModel>(viewModel, dispatcher, logger)
{
    private readonly WinoSettingsGroup _accounts = new(Translator.Mobile_Storage_Accounts);
    private BindingScope? _rowScope;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var summary = new WinoSettingsRow(vm.SummaryText);
        Bind.Bind(vm, nameof(vm.SummaryText), s => s.SummaryText, text => summary.Title = text);
        AddSection(null, Translator.Mobile_Storage_Footer, summary, CommandRow(Translator.Mobile_Storage_ScanAgain, vm.RefreshStorageCommand));

        Add(_accounts);
        Bind.Collection(vm.AccountStorageItems, RebuildAccounts);
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeNavigationAsync(mode, parameter);

    private void RebuildAccounts()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        _accounts.Clear();

        foreach (var item in ViewModel.AccountStorageItems.ToList())
        {
            var row = SubPageRow(item.AccountName, item.SizeText, () => BuildAccount(item));
            Bindings.Own(new PropertyBinding<AccountStorageItemViewModel, string>(item, nameof(item.SizeText), i => i.SizeText, text => row.Value = text, Dispatcher, ReportError));
            _accounts.Add(row);
        }
        _accounts.Hidden = _accounts.RowCount == 0;
    }

    /// <summary>One account's downloaded mail: its size, the age-based deletes and the delete-all action.</summary>
    private void BuildAccount(AccountStorageItemViewModel item)
    {
        AddSection(null, Translator.Mobile_Storage_AccountFooter, InfoRow(Translator.Mobile_Storage_Downloaded, item.SizeText));

        AddSection(Translator.Mobile_Storage_DeleteOlder, null,
            CommandRow(Translator.Mobile_Storage_Month1, item.DeleteOneMonthCommand),
            CommandRow(Translator.Mobile_Storage_Months3, item.DeleteThreeMonthsCommand),
            CommandRow(Translator.Mobile_Storage_Months6, item.DeleteSixMonthsCommand),
            CommandRow(Translator.Mobile_Storage_Year1, item.DeleteYearCommand));

        AddSection(null, null, CommandRow(Translator.Mobile_Storage_DeleteAll, item.DeleteAllCommand, destructive: true));
    }
}
