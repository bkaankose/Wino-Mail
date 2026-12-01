using Android.Views;
using Android.Widget;
using Google.Android.Material.Button;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// Storage: the local MIME cache summary with a scan button, then one expander per account (account icon, name, usage)
/// with "delete all" and "delete older than" actions (Windows StoragePage, iOS StoragePageViewController).
/// </summary>
public sealed class StoragePageFragment : SettingsPageFragment<StoragePageViewModel>
{
    private WinoSettingsGroup? _accounts;
    private BindingScope? _rowScope;

    protected override void BuildPage()
    {
        var vm = VM;
        var summary = Card(string.Empty, null, WinoIconGlyph.Storage, null);
        Bind.Bind(vm, nameof(vm.SummaryText), s => s.SummaryText, text => summary.Header = text);
        var scan = ActionCard(Translator.Mobile_Storage_ScanAgain, vm.RefreshStorageCommand);
        Bind.Enabled(scan, vm, nameof(vm.IsBusy), s => !s.IsBusy);
        var overview = AddGroup(null, summary, scan);
        overview.Footer = Translator.Mobile_Storage_Footer;

        _accounts = Add(new WinoSettingsGroup(Ctx, Translator.Mobile_Storage_Accounts));
        Bindings.Own(new Wino.Mail.Android.Infrastructure.ActionDisposable(() => _rowScope?.Dispose()));
        Bind.Collection(vm.AccountStorageItems, RebuildAccounts);
    }

    private void RebuildAccounts()
    {
        if (_accounts is not { } accounts) return;
        _rowScope?.Dispose();
        _rowScope = new BindingScope();
        var rows = Bind.Child(_rowScope);
        accounts.Clear();
        var pictures = MainApplication.Services?.GetService<IPictureStorageService>();

        foreach (var item in VM.AccountStorageItems.ToList())
        {
            var expander = new WinoSettingsExpander(Ctx, item.AccountName, item.SizeDescription);
            var icon = new WinoAccountIconView(Ctx) { Size = WinoTokens.Dp(Ctx, Resource.Dimension.wino_mail_account_icon), DisplayName = item.AccountName };
            if (pictures is not null) icon.Account = MailAccountIconInfoFactory.Create(item.Account, pictures);
            expander.HeaderCard.LeadingView = icon;
            rows.Bind(item, nameof(item.SizeDescription), i => i.SizeDescription, text => expander.HeaderCard.Description = text);
            expander.OpensPage = true;
            expander.Footer = Translator.Mobile_Storage_AccountFooter;

            expander.Add(rows.Enabled(ActionCard(Translator.Mobile_Storage_DeleteAll, item.DeleteAllCommand, () => item, destructive: true), item, nameof(item.IsBusy), i => !i.IsBusy));

            var olderAnchor = new MaterialButton(Ctx);
            var commands = new System.Windows.Input.ICommand?[] { null, item.DeleteOneMonthCommand, item.DeleteThreeMonthsCommand, item.DeleteSixMonthsCommand, item.DeleteYearCommand };
            WinoSettingsControls.Register(olderAnchor, WinoSettingsControlKind.Choice, () => Translator.Mobile_Storage_Choose,
                new WinoSettingsChoice(() => new[] { Translator.Mobile_Storage_Month1, Translator.Mobile_Storage_Months3, Translator.Mobile_Storage_Months6, Translator.Mobile_Storage_Year1 },
                    () => -1, index => commands[index + 1]?.Execute(null)));
            expander.Add(rows.Enabled(Card(Translator.Mobile_Storage_DeleteOlder, null, WinoIconGlyph.None, olderAnchor), item, nameof(item.IsBusy), i => !i.IsBusy));
            accounts.Add(expander);
        }
        accounts.Visibility = accounts.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
    }
}
