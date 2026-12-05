using Android.Views;
using AndroidX.AppCompat.App;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.Accounts;

/// <summary>
/// Shared mailboxes of one Outlook account (Account › Mail › Shared mailboxes; Windows SharedMailboxesPage, iOS
/// SharedMailboxesPageViewController): the closable explanation bar, then one row per mailbox (its name, the address
/// under it when they differ) with Rename and Remove in the row's 48 dp actions menu (as on the aliases page), or the
/// empty state. Add is the top bar's "+": a form dialog with the address and the optional name that stays open while the
/// server is asked and shows why an add failed. Navigation parameter: the account id.
/// </summary>
public sealed class SharedMailboxesPageFragment : SettingsPageFragment<SharedMailboxesPageViewModel>, ISettingsPageTitleSource, ISettingsPageBarSource
{
    private WinoSettingsGroup? _mailboxes;
    private BindingScope? _rowScope;
    private AndroidFormDialog<bool>? _addDialog;
    private bool _isSupported;

    public string? PageTitle => Translator.SharedMailboxes_Title;

    public string? BarActionTitle => _isSupported ? Translator.SharedMailboxes_AddHeader : null;

    public WinoIconGlyph BarActionGlyph => WinoIconGlyph.Add;

    public void InvokeBarAction() => ShowAddDialog();

    protected override void BuildPage()
    {
        var vm = VM;
        Bindings.Own(new ActionDisposable(() => _rowScope?.Dispose()));
        Bind.Bind(vm, nameof(vm.IsSupported), s => s.IsSupported, supported =>
        {
            _isSupported = supported;
            UpdateTitle();
        });

        var info = InfoBar(WinoInfoBarSeverity.Informational, Translator.SharedMailboxes_Info_Title, Translator.SharedMailboxes_Info_Message);
        info.IsClosable = true;
        Add(info);

        var loading = Caption(Translator.SharedMailboxes_Loading);
        Bind.Visible(Add(loading), vm, nameof(vm.IsLoading), s => s.IsLoading);

        var empty = new WinoSettingsCard(Ctx, Translator.SharedMailboxes_Empty_Title, Translator.SharedMailboxes_Empty_Description, WinoIconGlyph.None)
        {
            LeadingView = AccountSettingsParts.Glyph(Ctx, WinoIconGlyph.People, Resource.Dimension.wino_glyph_m)
        };
        Bind.Visible(Add(empty), vm, nameof(vm.IsEmptyStateVisible), s => s.IsEmptyStateVisible);

        _mailboxes = Add(Group(Translator.SharedMailboxes_ListHeader));
        Bind.Collection(vm.Mailboxes, Rebuild);
        Rebuild();
    }

    private void Rebuild()
    {
        if (_mailboxes is null) return;
        _rowScope?.Dispose();
        _rowScope = new BindingScope();
        var rows = Bind.Child(_rowScope);
        _mailboxes.Clear();

        foreach (var item in VM.Mailboxes.ToList())
        {
            var card = new WinoSettingsCard(Ctx, item.DisplayName, item.HasSeparateName ? item.Address : null, WinoIconGlyph.None, ActionsButton(rows, item))
            {
                LeadingView = AccountSettingsParts.Glyph(Ctx, WinoIconGlyph.People, Resource.Dimension.wino_glyph_m)
            };
            card.ContentDescription = item.RowAutomationName;
            _mailboxes.Add(card);
        }
        _mailboxes.Visibility = _mailboxes.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
    }

    private View ActionsButton(SettingsBinder rows, SharedMailboxItem item)
    {
        var entries = new List<SettingsMenuEntry>
        {
            new($"{Translator.FolderOperation_Rename}…", () => AccountSettingsParts.Execute(VM.RenameCommand, item, ReportError)),
            new(Translator.Buttons_Remove, () => AccountSettingsParts.Execute(VM.RemoveCommand, item, ReportError), IsDestructive: true)
        };
        return AccountSettingsParts.MoreButton(Ctx, rows, $"{Translator.More}, {item.DisplayName}", entries);
    }

    /// <summary>
    /// The Windows add form as a dialog: the address and the optional name, Add disabled until there is an address. Add
    /// runs the ViewModel's check with the dialog busy; a failed add keeps the dialog open with the reason under the
    /// fields, and the typed values stay in the ViewModel for the next try.
    /// </summary>
    private void ShowAddDialog()
    {
        if (_addDialog is not null || !VM.IsSupported || Activity is not AppCompatActivity activity) return;
        try
        {
            var vm = VM;
            var form = new AndroidFormDialog<bool>(activity, Translator.SharedMailboxes_AddHeader, Translator.SharedMailboxes_Description, Translator.Buttons_Add);
            var address = form.AddTextField(Translator.SharedMailboxes_AddressHeader, vm.Address, email: true, helper: Translator.SharedMailboxes_AddressPlaceholder);
            var name = form.AddTextField(Translator.SharedMailboxes_NameHeader, vm.DisplayName, helper: Translator.SharedMailboxes_NamePlaceholder);
            var checking = form.AddText(Translator.SharedMailboxes_Checking);
            checking.Visibility = ViewStates.Gone;
            checking.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
            form.CanConfirm = () => !string.IsNullOrWhiteSpace(address.Text);
            form.Primary = async () =>
            {
                vm.Address = address.Text ?? string.Empty;
                vm.DisplayName = name.Text ?? string.Empty;
                if (!vm.AddCommand.CanExecute(null))
                {
                    form.ShowError(vm.HasAddError ? vm.AddError : Translator.SharedMailbox_AddError_Failed);
                    return;
                }
                form.SetBusy(true);
                checking.Visibility = ViewStates.Visible;
                try { await vm.AddCommand.ExecuteAsync(null); }
                finally
                {
                    checking.Visibility = ViewStates.Gone;
                    form.SetBusy(false);
                }
                if (vm.HasAddError) form.ShowError(vm.AddError);
                else form.Finish(true);
            };
            form.Closed = () => _addDialog = null;
            _addDialog = form;
            var dialog = form.Build(new TaskCompletionSource<bool>());
            dialog.Show();
            address.RequestFocus();
        }
        catch (Exception exception)
        {
            _addDialog = null;
            ReportError(exception);
        }
    }
}
